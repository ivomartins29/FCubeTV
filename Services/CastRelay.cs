using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <summary>
/// A small web server on the local network for streams the TV can't fetch itself: those that need
/// request headers or use http://. It only answers the chosen TV, and only addresses it signed, so it is
/// not an open proxy. The traffic itself is not encrypted: Cast devices only accept public certificates.
/// </summary>
public sealed class CastRelay : IDisposable
{
    private static readonly HttpClient Client = new(NetGuard.Handler())
    { Timeout = TimeSpan.FromSeconds(20) };

    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly TcpListener _listener;
    private readonly IReadOnlyDictionary<string, string>? _headers;
    private readonly CancellationTokenSource _closed = new();
    private readonly string _root;
    private readonly string? _folder;
    private readonly IPAddress _tv;
    private readonly string _chosen;

    /// <param name="tv">The only address that is answered.</param>
    /// <param name="chosen">The stream the viewer picked, whose server may be on the home network.</param>
    /// <param name="folder">A folder of HLS files to serve at <see cref="FolderAddress"/>.</param>
    public CastRelay(IPAddress local, IPAddress tv, IReadOnlyDictionary<string, string>? headers,
        string chosen = "", string? folder = null)
    {
        _tv = tv;
        _chosen = chosen;
        _headers = headers;
        _folder = folder;
        _listener = new TcpListener(local, 0);
        _listener.Start();
        _root = $"http://{local}:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _ = AcceptAsync();
    }

    public string FolderAddress(string playlist) => $"{_root}/{Sign(LocalFiles)}/{LocalFiles}/{playlist}";

    // Not base64 of any address, so it can't be mistaken for one.
    private const string LocalFiles = "~live";

    /// <summary>The address the TV should ask this relay for.</summary>
    public string AddressFor(string url)
    {
        var encoded = Encode(url);
        var extension = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? Path.GetExtension(uri.AbsolutePath) : "";
        return $"{_root}/{Sign(encoded)}/{encoded}{extension}";
    }

    // Like AddressFor, but signs only the folder, so names added to it (DASH segments) still work. For manifests.
    public string AddressInFolder(string url)
    {
        var path = url.Split('?', '#')[0];
        var end = path.LastIndexOf('/') + 1;
        // A bare server name: the folder is its root, never just "https://".
        if (end <= path.IndexOf("://", StringComparison.Ordinal) + 3)
        {
            url = url.Insert(path.Length, "/");
            end = path.Length + 1;
        }

        var encoded = Encode(url[..end]);
        return $"{_root}/{Sign(Folder + encoded)}/{encoded}/{url[end..]}";
    }

    // Signed along with a folder, so the signature of a single address can't be extended.
    private const string Folder = "folder:";

    public void Dispose()
    {
        _closed.Cancel();
        _listener.Stop();
    }

    private static string Encode(string url) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(url)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private string Sign(string text) =>
        Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(text)), 0, 16);

    private string? Target(string path)
    {
        var query = path.IndexOf('?');
        var parts = (query < 0 ? path : path[..query]).Split('/');
        if (parts.Length < 3)
            return null;

        var folder = parts.Length > 3;
        var encoded = folder ? parts[2] : parts[2].Split('.')[0];
        var expected = Sign(folder ? Folder + encoded : encoded);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[1])))
            return null;

        var base64 = encoded.Replace('-', '+').Replace('_', '/');
        var url = Encoding.UTF8.GetString(Convert.FromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '=')));
        if (!Uri.TryCreate(url, UriKind.Absolute, out var signed) || signed.Scheme is not ("http" or "https"))
            return null;
        if (!folder)
            return url;

        // The rest of the path names a file inside the signed folder, and may not climb out of it.
        url += string.Join('/', parts[3..]) + (query < 0 ? "" : path[query..]);
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && uri.AbsoluteUri.StartsWith(signed.AbsoluteUri, StringComparison.Ordinal)
            ? url
            : null;
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(_closed.Token));
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Casting has stopped.
        }
    }

    // One request per connection: the TV opens another for the next one.
    private async Task ServeAsync(TcpClient connection)
    {
        using var _ = connection;
        var caller = (connection.Client.RemoteEndPoint as IPEndPoint)?.Address;
        if (caller == null || !caller.Equals(_tv))
        {
            CastLog.Add($"relay: refused a connection from {caller}");
            return;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        limit.CancelAfter(TimeSpan.FromMinutes(2));

        try
        {
            var stream = connection.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, true);
            var request = (await reader.ReadLineAsync(limit.Token))?.Split(' ');
            if (request is not { Length: 3 })
                return;

            string? range = null;
            for (var i = 0; i < 100 && await reader.ReadLineAsync(limit.Token) is { Length: > 0 } line; i++)
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    range = line[6..].Trim();

            var method = request[0];
            if (method == "OPTIONS")
                await HeadAsync(stream, "204 No Content", null, 0, null, limit.Token);
            else if (method is not ("GET" or "HEAD"))
                await HeadAsync(stream, "405 Method Not Allowed", null, 0, null, limit.Token);
            else if (LocalFile(request[1]) is { } file)
                await SendFileAsync(stream, file, method == "HEAD", limit.Token);
            else if (Target(request[1]) is not { } url)
                {
                CastLog.Add("relay: refused a request it did not sign");
                await HeadAsync(stream, "404 Not Found", null, 0, null, limit.Token);
            }
            else
                await ForwardAsync(stream, url, range, method == "HEAD", limit.Token);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or OperationCanceledException
                                              or ObjectDisposedException or FormatException)
        {
            // The TV hung up or the server failed; closing the connection tells the TV.
        }
    }

    private string? LocalFile(string path)
    {
        var parts = path.Split('?')[0].Split('/');
        if (_folder == null || parts.Length != 4 || parts[1] != Sign(LocalFiles) || parts[2] != LocalFiles
            || parts[3] != Path.GetFileName(parts[3]))
            return null;

        var file = Path.Combine(_folder, parts[3]);
        return File.Exists(file) ? file : null;
    }

    private static async Task SendFileAsync(Stream to, string file, bool headOnly, CancellationToken token)
    {
        var content = new MemoryStream();
        // The encoder rewrites and deletes these while they are read.
        await using (var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            await source.CopyToAsync(content, token);

        var type = file.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) ? "application/x-mpegURL" : "video/mp2t";
        await HeadAsync(to, "200 OK", type, content.Length, null, token);
        if (!headOnly)
            await to.WriteAsync(content.ToArray(), token);
    }

    private async Task ForwardAsync(Stream to, string url, string? range, bool headOnly, CancellationToken token)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        NetGuard.Allow(message, _chosen);
        foreach (var (name, value) in _headers ?? new Dictionary<string, string>())
            message.Headers.TryAddWithoutValidation(name, value);
        if (range != null)
            message.Headers.TryAddWithoutValidation("Range", range);

        using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token);
        var status = $"{(int)response.StatusCode} {response.ReasonPhrase}";
        var type = response.Content.Headers.ContentType?.ToString();
        var contentRange = response.Content.Headers.ContentRange?.ToString();
        CastLog.Add($"relay: {status} {type} {CastLog.Short(url)}");
        await using var body = await response.Content.ReadAsStreamAsync(token);

        if (response.IsSuccessStatusCode
            && (type?.Contains("dash+xml", StringComparison.OrdinalIgnoreCase) == true
                || HlsLink.KindOf(url) == StreamKind.Dash))
        {
            var manifest = RewriteManifest(await new StreamReader(body).ReadToEndAsync(token),
                new Uri(url), response.RequestMessage?.RequestUri ?? new Uri(url));
            await HeadAsync(to, "200 OK", "application/dash+xml", manifest.Length, null, token);
            if (!headOnly)
                await to.WriteAsync(manifest, token);
            return;
        }

        // Playlists are recognised by how they start, since servers often mislabel them.
        var start = new byte[16];
        var read = await body.ReadAtLeastAsync(start, start.Length, false, token);
        var playlist = response.IsSuccessStatusCode
                       && Encoding.UTF8.GetString(start, 0, read).TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("#EXTM", StringComparison.Ordinal);

        if (playlist)
        {
            var whole = new MemoryStream();
            whole.Write(start, 0, read);
            await body.CopyToAsync(whole, token);
            var content = StreamProxy.RewritePlaylist(whole.ToArray(),
                response.RequestMessage?.RequestUri ?? new Uri(url), AddressFor);
            await HeadAsync(to, "200 OK", "application/x-mpegURL", content.Length, null, token);
            if (!headOnly)
                await to.WriteAsync(content, token);
            return;
        }

        await HeadAsync(to, status, type, response.Content.Headers.ContentLength, contentRange, token);
        if (headOnly)
            return;
        await to.WriteAsync(start.AsMemory(0, read), token);
        await body.CopyToAsync(to, token);
    }

    // Relative names already lead back here. Full addresses, and a redirect, have to be pointed back.
    private byte[] RewriteManifest(string manifest, Uri asked, Uri served)
    {
        var rewritten = Regex.Replace(manifest, "(?<!xmlns(:\\w+)?=\"|schemaLocation=\"[^\"]*)https?://[^<\"\\s]+",
            match => match.Value.StartsWith("http://www.w3.org/", StringComparison.Ordinal) ? match.Value : AddressInFolder(match.Value));

        if (asked != served && !rewritten.Contains("<BaseURL", StringComparison.Ordinal))
            rewritten = new Regex("<MPD\\b[^>]*>").Replace(rewritten,
                match => $"{match.Value}<BaseURL>{AddressInFolder(new Uri(served, ".").AbsoluteUri)}</BaseURL>", 1);

        return Encoding.UTF8.GetBytes(rewritten);
    }

    private static async Task HeadAsync(
        Stream to, string status, string? type, long? length, string? range, CancellationToken token)
    {
        var head = new StringBuilder($"HTTP/1.1 {status}\r\n")
            .Append("Connection: close\r\n")
            .Append("Access-Control-Allow-Origin: *\r\n")
            .Append("Access-Control-Allow-Headers: *\r\n")
            .Append("Access-Control-Expose-Headers: Content-Length, Content-Range\r\n");
        if (type != null)
            head.Append($"Content-Type: {type}\r\n");
        if (length != null)
            head.Append($"Content-Length: {length}\r\n");
        if (range != null)
            head.Append($"Content-Range: {range}\r\n");

        await to.WriteAsync(Encoding.ASCII.GetBytes(head.Append("\r\n").ToString()), token);
    }
}
