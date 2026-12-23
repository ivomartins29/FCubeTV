using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WPFWebApp.Services;

/// <summary>
/// Fetches what the browser can't for the player page: streams whose playlist asks for headers
/// a page may not set, and streams on unencrypted http:// servers.
/// </summary>
public static partial class StreamProxy
{
    private static readonly HttpClient Client = new(NetGuard.Handler())
    { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 64 * 1024 * 1024 };

    /// <summary>What an address without a telling extension serves, and where it ends up after redirects.</summary>
    public static async Task<(StreamKind Kind, string Address)> DetectAsync(
        string url, IReadOnlyDictionary<string, string>? headers)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var message = Request(url, headers, url);
            using var response = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return (StreamKind.Page, url);

            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            var kind = type.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) ? StreamKind.Hls
                : type.Contains("dash+xml", StringComparison.OrdinalIgnoreCase) ? StreamKind.Dash
                : StreamKind.Page;

            // Many servers label playlists as plain text or binary, so look at how the file starts.
            if (kind == StreamKind.Page && !type.StartsWith("video/") && !type.StartsWith("audio/"))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                var buffer = new byte[1024];
                var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, timeout.Token);
                var start = Encoding.UTF8.GetString(buffer, 0, length).TrimStart('\uFEFF', ' ', '\r', '\n');
                kind = start.StartsWith("#EXTM3U", StringComparison.Ordinal) ? StreamKind.Hls
                    : start.Contains("<MPD", StringComparison.Ordinal) ? StreamKind.Dash
                    : StreamKind.Page;
            }

            return (kind, kind == StreamKind.Page ? url : response.RequestMessage?.RequestUri?.AbsoluteUri ?? url);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or IOException
                                              or UriFormatException)
        {
            return (StreamKind.Page, url);
        }
    }

    private static HttpRequestMessage Request(string url, IReadOnlyDictionary<string, string>? headers, string chosen)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, url);
        NetGuard.Allow(message, chosen);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
            message.Headers.TryAddWithoutValidation(name, value);
        return message;
    }

    /// <param name="chosen">The stream the viewer picked, whose server may be on the home network.</param>
    /// <returns>The answer for the player, or null to let the browser make the request itself.</returns>
    public static async Task<CoreWebView2WebResourceResponse?> FetchAsync(
        CoreWebView2Environment environment,
        CoreWebView2WebResourceRequest request,
        IReadOnlyDictionary<string, string>? headers,
        string chosen)
    {
        var plain = HlsLink.Unwrap(request.Uri);
        const string cors = "Access-Control-Allow-Origin: *\r\nAccess-Control-Allow-Headers: *";

        if (request.Method == "OPTIONS")
            return environment.CreateWebResourceResponse(null, 204, "No Content", cors);
        if (request.Method != "GET")
            return environment.CreateWebResourceResponse(null, 405, "Method Not Allowed", cors);

        try
        {
            using var message = Request(plain ?? request.Uri, headers, chosen);
            if (request.Headers.Contains("Range"))
                message.Headers.TryAddWithoutValidation("Range", request.Headers.GetHeader("Range"));

            using var response = await Client.SendAsync(message);
            // Some servers refuse the app but accept the browser.
            if (!response.IsSuccessStatusCode && plain == null)
                return null;

            var content = await response.Content.ReadAsByteArrayAsync();
            if (plain != null)
                content = Redirected(content, response.RequestMessage?.RequestUri ?? new Uri(plain));
            var body = new MemoryStream(content);

            var reply = cors;
            if (response.Content.Headers.ContentType is { } type)
                reply += $"\r\nContent-Type: {type}";
            if (response.Content.Headers.ContentRange is { } range)
                reply += $"\r\nContent-Range: {range}";

            return environment.CreateWebResourceResponse(body, (int)response.StatusCode,
                response.ReasonPhrase is { Length: > 0 } reason ? reason : "OK", reply);
        }
        // UriFormatException: a playlist can name an address that isn't one.
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException
                                              or UriFormatException)
        {
            return environment.CreateWebResourceResponse(null, 502, "Bad Gateway", cors);
        }
    }

    // A playlist from an http server must point the player back through the app, resolved against
    // the address it really came from. Video data is passed on untouched.
    private static byte[] Redirected(byte[] content, Uri address)
    {
        var start = Encoding.UTF8.GetString(content, 0, Math.Min(content.Length, 512)).TrimStart('\uFEFF', ' ', '\r', '\n');
        string Through(string reference) =>
            Uri.TryCreate(address, reference, out var target) ? HlsLink.Wrap(target.AbsoluteUri) : reference;

        if (start.StartsWith("#EXTM3U", StringComparison.Ordinal))
            return RewritePlaylist(content, address, HlsLink.Wrap);

        if (start.Contains("<MPD", StringComparison.Ordinal))
            return Encoding.UTF8.GetBytes(PlainAddressRegex().Replace(
                Encoding.UTF8.GetString(content), match => Through(match.Value)));

        return content;
    }

    /// <summary>Passes every address in an HLS playlist through <paramref name="wrap"/>, made absolute first.</summary>
    public static byte[] RewritePlaylist(byte[] content, Uri address, Func<string, string> wrap)
    {
        string Through(string reference) =>
            Uri.TryCreate(address, reference, out var target) ? wrap(target.AbsoluteUri) : reference;

        var lines = Encoding.UTF8.GetString(content).TrimStart('\uFEFF').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('#'))
                lines[i] = UriAttributeRegex().Replace(line, match => $"URI=\"{Through(match.Groups["uri"].Value)}\"");
            else if (line.Length > 0)
                lines[i] = Through(line);
        }

        return Encoding.UTF8.GetBytes(string.Join('\n', lines));
    }

    [GeneratedRegex("URI=\"(?<uri>[^\"]*)\"")]
    private static partial Regex UriAttributeRegex();

    // XML namespaces are names rather than addresses, so they are left alone.
    [GeneratedRegex("(?<!xmlns(:\\w+)?=\"|schemaLocation=\")http://[^<\"\\s]+")]
    private static partial Regex PlainAddressRegex();
}
