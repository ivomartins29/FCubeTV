using System;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

public enum CastResult { Playing, NotAStream, CannotPlay, Unreachable, CaptureFailed, Untrusted }

/// <summary>What the app is playing on a TV. It carries on while the viewer moves around the app.</summary>
public static class Casting
{
    private static readonly SemaphoreSlim Busy = new(1, 1);
    private static CastSession? _session;
    private static CastRelay? _relay;
    private static WindowCapture? _capture;

    /// <summary>True while the TV is being sent the app's window rather than a stream.</summary>
    public static bool Mirroring => _capture != null;

    /// <summary>The frame rate the viewer chose for mirroring: 30, 60, or 0 to pick by what works.</summary>
    public static int ChosenFrameRate
    {
        get => _chosenFrameRate ??= ReadFrameRate();
        set
        {
            _chosenFrameRate = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FrameRateFile)!);
                File.WriteAllText(FrameRateFile, value.ToString());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // It still applies until the app closes.
            }
        }
    }

    /// <summary>The frame rate being mirrored.</summary>
    public static int FrameRate { get; private set; }

    private static int? _chosenFrameRate;

    private static readonly string FrameRateFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTime", "mirror-fps.txt");

    private static int ReadFrameRate()
    {
        try
        {
            return int.TryParse(File.ReadAllText(FrameRateFile), out var rate) && rate is 30 or 60 ? rate : 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>True while this PC passes the video to the TV, unencrypted, over the local network.</summary>
    public static bool ThroughThisPc => _relay != null;

    /// <summary>The TV being played to, or null.</summary>
    public static CastDevice? Device { get; private set; }

    /// <summary>Raised, possibly off the UI thread, when the TV stops by itself.</summary>
    public static event Action? Ended;

    public static async Task<CastResult> PlayAsync(CastDevice device, StreamSource source, string title)
    {
        await Busy.WaitAsync();
        try
        {
            var address = source.Url;
            CastLog.Start($"cast to {device.Name}: {CastLog.Short(address)}, headers: {source.Headers != null}");
            var kind = HlsLink.KindOf(address);
            if (kind == StreamKind.Page)
                (kind, address) = await StreamProxy.DetectAsync(address, source.Headers);
            CastLog.Add($"kind: {kind}");
            if (kind == StreamKind.Page)
                return CastResult.NotAStream;

            if (_session != null && (Mirroring || !device.Address.Equals(Device?.Address)))
                await CloseAsync();

            await ConnectAsync(device);
            var type = kind == StreamKind.Dash ? "application/dash+xml" : "application/x-mpegURL";
            // The TV is tried on its own first, even when headers are named: many servers don't insist on them.
            // It can't fetch http:// streams that lack CORS, so those go straight through this PC.
            var playing = !HlsLink.IsPlain(address) && await _session!.LoadAsync(address, type, title);

            if (playing)
            {
                _relay?.Dispose();
                _relay = null;
            }
            else if (_session != null)
            {
                _relay?.Dispose();
                _relay = new CastRelay(device.LocalAddress, device.Address, source.Headers, source.Url);
                CastLog.Add("trying through this PC");
                var relayed = kind == StreamKind.Dash ? _relay.AddressInFolder(address) : _relay.AddressFor(address);
                playing = await _session.LoadAsync(relayed, type, title);
            }

            if (playing)
                return CastResult.Playing;

            await CloseAsync();
            return CastResult.CannotPlay;
        }
        catch (AuthenticationException exception)
        {
            return await RefuseAsync(exception);
        }
        catch (Exception exception) when (exception is IOException or SocketException
                                              or TimeoutException or OperationCanceledException or JsonException
                                              or ObjectDisposedException)
        {
            CastLog.Add($"failed: {exception.GetType().Name}: {exception.Message}");
            await CloseAsync();
            return CastResult.Unreachable;
        }
        finally
        {
            Busy.Release();
        }
    }

    /// <summary>Sends the TV what a window shows, as live video. Works for whatever the window can play.</summary>
    public static async Task<CastResult> MirrorAsync(CastDevice device, IntPtr window, string ffmpeg, string title)
    {
        await Busy.WaitAsync();
        try
        {
            await CloseAsync();
            var chosen = ChosenFrameRate;
            CastLog.Start($"mirror to {device.Name}, frame rate: {(chosen == 0 ? "auto" : chosen)}");

            // Auto tries 60 first, and settles for 30 if this PC or the TV can't manage it.
            var result = CastResult.CaptureFailed;
            foreach (var rate in chosen == 0 ? new[] { 60, 30 } : new[] { chosen })
            {
                result = await MirrorAtAsync(device, window, ffmpeg, title, rate, chosen == 0 && rate == 60);
                if (result == CastResult.Playing)
                    break;

                await CloseAsync();
            }

            return result;
        }
        catch (AuthenticationException exception)
        {
            return await RefuseAsync(exception);
        }
        catch (Exception exception) when (exception is IOException or SocketException
                                              or TimeoutException or OperationCanceledException or JsonException
                                              or ObjectDisposedException or System.ComponentModel.Win32Exception
                                              or UnauthorizedAccessException)
        {
            CastLog.Add($"failed: {exception.GetType().Name}: {exception.Message}");
            await CloseAsync();
            return CastResult.Unreachable;
        }
        finally
        {
            Busy.Release();
        }
    }

    private static async Task<CastResult> MirrorAtAsync(
        CastDevice device, IntPtr window, string ffmpeg, string title, int frameRate, bool mustKeepUp)
    {
        CastLog.Add($"capturing at {frameRate} fps");
        var capture = new WindowCapture();
        _capture = capture;
        if (!await capture.StartAsync(ffmpeg, window, frameRate, mustKeepUp))
            return CastResult.CaptureFailed;

        capture.Ended += () => _ = EndMirrorAsync(capture);
        await ConnectAsync(device);
        _relay = new CastRelay(device.LocalAddress, device.Address, null, folder: capture.Folder);
        if (!await _session!.LoadAsync(_relay.FolderAddress(WindowCapture.Playlist), "application/x-mpegURL", title))
            return CastResult.CannotPlay;

        FrameRate = frameRate;
        return CastResult.Playing;
    }

    private static async Task<CastResult> RefuseAsync(AuthenticationException exception)
    {
        CastLog.Add($"not trusted: {exception.Message}");
        await CloseAsync();
        return CastResult.Untrusted;
    }

    /// <summary>For when the app closes: the encoder is a separate program and has to be stopped.</summary>
    public static void Shutdown()
    {
        _capture?.Dispose();
        _relay?.Dispose();
    }

    private static async Task EndMirrorAsync(WindowCapture capture)
    {
        if (!ReferenceEquals(capture, _capture))
            return;

        await StopAsync();
        Ended?.Invoke();
    }

    private static async Task ConnectAsync(CastDevice device)
    {
        if (_session == null)
        {
            var session = new CastSession();
            session.Ended += () => OnEnded(session);
            _session = session;
            await session.ConnectAsync(device);
        }

        Device = device;
    }

    public static async Task StopAsync()
    {
        await Busy.WaitAsync();
        try
        {
            await CloseAsync();
        }
        finally
        {
            Busy.Release();
        }
    }

    private static async Task CloseAsync()
    {
        var session = _session;
        _session = null;
        Device = null;
        if (session != null)
            await session.StopAsync();
        _relay?.Dispose();
        _relay = null;
        _capture?.Dispose();
        _capture = null;
    }

    private static void OnEnded(CastSession session)
    {
        if (!ReferenceEquals(session, _session))
            return;

        _session = null;
        Device = null;
        _relay?.Dispose();
        _relay = null;
        _capture?.Dispose();
        _capture = null;
        Ended?.Invoke();
    }
}
