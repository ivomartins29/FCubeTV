using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <summary>
/// One connection to a Google Cast device, playing through its standard media receiver.
/// The protocol is length-prefixed protobuf messages over TLS, each carrying a line of JSON.
/// </summary>
public sealed class CastSession : IDisposable
{
    private const string MediaReceiver = "CC1AD845";
    private const string ConnectionSpace = "urn:x-cast:com.google.cast.tp.connection";
    private const string HeartbeatSpace = "urn:x-cast:com.google.cast.tp.heartbeat";
    private const string ReceiverSpace = "urn:x-cast:com.google.cast.receiver";
    private const string MediaSpace = "urn:x-cast:com.google.cast.media";

    private readonly TcpClient _tcp = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly List<(Func<JsonElement, bool> Matches, TaskCompletionSource<JsonElement> Reply)> _waiting = new();
    private readonly TaskCompletionSource<byte[]> _proof = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SslStream? _stream;
    private string? _transport;
    private string? _session;
    private int _requests;
    private int _loaded;
    private int _ended;

    /// <summary>The TV stopped playing by itself: switched off, taken over, or the stream failed there.</summary>
    public event Action? Ended;

    public async Task ConnectAsync(CastDevice device)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await _tcp.ConnectAsync(device.Address, device.Port, timeout.Token);
        // Cast devices sign their own certificates; who they are is checked right after, in ProveAsync.
        _stream = new SslStream(_tcp.GetStream(), false, (_, _, _, _) => true);
        await _stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = device.Address.ToString() },
            timeout.Token);

        _ = ReadAsync();
        await ProveAsync();
        _ = HeartbeatAsync();
        await SendAsync("receiver-0", ConnectionSpace, new { type = "CONNECT" });
    }

    // Nothing is told to the device before it has shown that it is a genuine Cast device.
    private async Task ProveAsync()
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        await SendAsync("receiver-0", CastAuth.Space, CastAuth.Challenge(nonce));
        var reply = await _proof.Task.WaitAsync(TimeSpan.FromSeconds(8), _closed.Token);
        var peer = _stream!.RemoteCertificate ?? throw new AuthenticationException("The device sent no certificate.");
        CastAuth.Verify(reply, nonce, peer.GetRawCertData());
    }

    /// <summary>Asks the device what it is running; changes nothing on the TV.</summary>
    public Task<JsonElement> StatusAsync()
    {
        var id = Interlocked.Increment(ref _requests);
        return AskAsync("receiver-0", ReceiverSpace, new { type = "GET_STATUS", requestId = id },
            reply => IsAnswer(reply, id), TimeSpan.FromSeconds(8));
    }

    /// <returns>False if the TV couldn't play the address.</returns>
    public async Task<bool> LoadAsync(string url, string contentType, string title)
    {
        if (_transport == null)
            await LaunchAsync();

        var id = Interlocked.Increment(ref _requests);
        _loaded = 0;
        var media = 0;
        var playing = false;

        // The TV first answers that it is loading, and only later whether that worked.
        bool Settled(JsonElement message)
        {
            var answer = IsAnswer(message, id);
            if (Text(message, "type") != "MEDIA_STATUS")
                return answer;

            foreach (var status in message.GetProperty("status").EnumerateArray())
            {
                var session = status.GetProperty("mediaSessionId").GetInt32();
                if (answer)
                    media = session;
                if (session != media)
                    continue;

                var state = Text(status, "playerState");
                playing = state is "PLAYING" or "PAUSED";
                if (playing || state == "IDLE" && Text(status, "idleReason") != null)
                    return true;
            }

            return false;
        }

        try
        {
            await AskAsync(_transport!, MediaSpace, new
            {
                type = "LOAD",
                requestId = id,
                autoplay = true,
                media = new { contentId = url, contentType, streamType = "LIVE", metadata = new { metadataType = 0, title } }
            }, Settled, TimeSpan.FromSeconds(25));
        }
        catch (TimeoutException)
        {
            CastLog.Add("tv: still not playing after 25 seconds");
            return false;
        }

        if (playing)
            _loaded = id;
        return playing;
    }

    public async Task StopAsync()
    {
        try
        {
            if (_session != null)
                await SendAsync("receiver-0", ReceiverSpace,
                    new { type = "STOP", sessionId = _session, requestId = Interlocked.Increment(ref _requests) });
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Already disconnected.
        }

        Dispose();
    }

    public void Dispose()
    {
        _ended = 1;
        Close();
    }

    private async Task LaunchAsync()
    {
        var id = Interlocked.Increment(ref _requests);
        var status = await AskAsync("receiver-0", ReceiverSpace, new { type = "LAUNCH", appId = MediaReceiver, requestId = id },
            reply => Text(reply, "type") == "LAUNCH_ERROR" || Receiver(reply) != null, TimeSpan.FromSeconds(30));

        var app = Receiver(status) ?? throw new IOException("The TV refused to start its media player.");
        _transport = app.GetProperty("transportId").GetString();
        _session = app.GetProperty("sessionId").GetString();
        await SendAsync(_transport!, ConnectionSpace, new { type = "CONNECT" });
    }

    private static JsonElement? Receiver(JsonElement message)
    {
        if (Text(message, "type") == "RECEIVER_STATUS"
            && message.GetProperty("status").TryGetProperty("applications", out var applications))
        {
            foreach (var app in applications.EnumerateArray())
                if (Text(app, "appId") == MediaReceiver)
                    return app;
        }

        return null;
    }

    private static bool IsAnswer(JsonElement message, int id) =>
        message.TryGetProperty("requestId", out var request) && request.TryGetInt32(out var value) && value == id;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private async Task<JsonElement> AskAsync(
        string destination, string space, object payload, Func<JsonElement, bool> matches, TimeSpan patience)
    {
        var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_waiting)
            _waiting.Add((matches, reply));

        await SendAsync(destination, space, payload);
        return await reply.Task.WaitAsync(patience, _closed.Token);
    }

    private async Task SendAsync(string destination, string space, object payload)
    {
        var message = new MemoryStream();
        WriteNumber(message, 1, 0); // protocol version
        WriteText(message, 2, "sender-0");
        WriteText(message, 3, destination);
        WriteText(message, 4, space);
        if (payload is byte[] binary)
        {
            WriteNumber(message, 5, 1); // the payload is binary
            WriteBytes(message, 7, binary);
        }
        else
        {
            WriteNumber(message, 5, 0); // the payload is text
            WriteText(message, 6, JsonSerializer.Serialize(payload));
        }

        var frame = new byte[4 + message.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, (int)message.Length);
        message.ToArray().CopyTo(frame, 4);

        await _writing.WaitAsync(_closed.Token);
        try
        {
            await _stream!.WriteAsync(frame, _closed.Token);
        }
        finally
        {
            _writing.Release();
        }
    }

    private static void WriteVarint(Stream to, int value)
    {
        for (; value >= 0x80; value >>= 7)
            to.WriteByte((byte)(value | 0x80));
        to.WriteByte((byte)value);
    }

    private static void WriteNumber(Stream to, int field, int value)
    {
        WriteVarint(to, field << 3);
        WriteVarint(to, value);
    }

    private static void WriteText(Stream to, int field, string value) =>
        WriteBytes(to, field, Encoding.UTF8.GetBytes(value));

    private static void WriteBytes(Stream to, int field, byte[] bytes)
    {
        WriteVarint(to, field << 3 | 2);
        WriteVarint(to, bytes.Length);
        to.Write(bytes);
    }

    // The fields that matter: who sent it (2), on which channel (4), the JSON (6) or the bytes (7).
    private static (string Source, string Space, string Payload, byte[] Binary) Decode(byte[] message)
    {
        var position = 0;
        int Varint()
        {
            int value = 0, shift = 0;
            byte next;
            do
            {
                next = message[position++];
                value |= (next & 0x7F) << shift;
                shift += 7;
            } while (next >= 0x80);
            return value;
        }

        string source = "", space = "", payload = "";
        var binary = Array.Empty<byte>();
        while (position < message.Length)
        {
            var tag = Varint();
            if ((tag & 7) != 2)
            {
                Varint();
                continue;
            }

            var length = Varint();
            var text = Encoding.UTF8.GetString(message, position, length);
            position += length;
            if (tag >> 3 == 2) source = text;
            else if (tag >> 3 == 4) space = text;
            else if (tag >> 3 == 6) payload = text;
            else if (tag >> 3 == 7) binary = message.AsSpan(position - length, length).ToArray();
        }

        return (source, space, payload, binary);
    }

    private async Task HeartbeatAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), _closed.Token);
                await SendAsync("receiver-0", HeartbeatSpace, new { type = "PING" });
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException)
        {
            End();
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            var header = new byte[4];
            while (true)
            {
                // The device answers every ping, so a long silence means it is gone.
                using var silence = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
                silence.CancelAfter(TimeSpan.FromSeconds(20));
                await _stream!.ReadExactlyAsync(header, silence.Token);
                var length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 0 or > 1 << 20)
                    throw new IOException("Unexpected data from the TV.");

                var message = new byte[length];
                await _stream.ReadExactlyAsync(message, silence.Token);
                await HandleAsync(Decode(message));
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or OperationCanceledException
                                              or JsonException or IndexOutOfRangeException or ArgumentException
                                              or KeyNotFoundException or InvalidOperationException)
        {
            End();
        }
    }

    private async Task HandleAsync((string Source, string Space, string Payload, byte[] Binary) message)
    {
        if (message.Space == CastAuth.Space)
        {
            _proof.TrySetResult(message.Binary);
            return;
        }

        using var document = JsonDocument.Parse(message.Payload);
        var json = document.RootElement.Clone();
        var type = Text(json, "type");

        if (type == "PING")
        {
            await SendAsync(message.Source, HeartbeatSpace, new { type = "PONG" });
            return;
        }

        var logged = CastLog.WithoutQueries(message.Payload);
        CastLog.Add($"tv: {logged[..Math.Min(logged.Length, 300)]}");

        lock (_waiting)
        {
            for (var i = _waiting.Count - 1; i >= 0; i--)
            {
                if (!_waiting[i].Matches(json))
                    continue;
                _waiting[i].Reply.TrySetResult(json);
                _waiting.RemoveAt(i);
            }
        }

        if (type == "CLOSE" && message.Source == _transport)
            End();
        else if (_loaded != 0 && type == "MEDIA_STATUS" && Failed(json))
            End();
    }

    // Idle is normal while the next item loads; only these reasons mean playback is over.
    private static bool Failed(JsonElement message)
    {
        foreach (var status in message.GetProperty("status").EnumerateArray())
            if (Text(status, "playerState") == "IDLE" && Text(status, "idleReason") is "ERROR" or "CANCELLED" or "FINISHED")
                return true;
        return false;
    }

    private void End()
    {
        var first = Interlocked.Exchange(ref _ended, 1) == 0;
        Close();
        if (first)
            Ended?.Invoke();
    }

    private void Close()
    {
        _closed.Cancel();
        _stream?.Dispose();
        _tcp.Dispose();
    }
}
