using System;

namespace WPFWebApp.Services;

public enum StreamKind { Page, Hls, Dash }

/// <summary>Direct .m3u8 (HLS) and .mpd (DASH) streams play in the app's own page, which offers a quality list.</summary>
public static class HlsLink
{
    public const string Host = "gametime.player";

    // Stands in for an http:// server, so the https player page may ask for it. The app answers these.
    private const string PlainSuffix = ".http.gametime";

    /// <summary>The name to show for a stream, which says so when it is unencrypted.</summary>
    public static string Marked(string name, string url) => IsPlain(url) ? $"{name} · http" : name;

    public static bool Matches(string url) => KindOf(url) != StreamKind.Page;

    public static StreamKind KindOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return StreamKind.Page;
        if (uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            return StreamKind.Hls;
        return uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) ? StreamKind.Dash : StreamKind.Page;
    }

    public static bool IsPlain(string url) => url.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The player page for a stream.</summary>
    public static string PageFor(string url, StreamKind kind) =>
        $"https://{Host}/hls.html?type={(kind == StreamKind.Dash ? "dash" : "hls")}#{Uri.EscapeDataString(Wrap(url))}";

    public static string Wrap(string url) =>
        IsPlain(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? $"https://{uri.Host}.p{uri.Port}{PlainSuffix}{uri.PathAndQuery}"
            : url;

    /// <summary>The http:// address a stand-in stands for, or null if it isn't one.</summary>
    public static string? Unwrap(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.Host.EndsWith(PlainSuffix, StringComparison.Ordinal))
            return null;

        var name = uri.Host[..^PlainSuffix.Length];
        var port = name.LastIndexOf(".p", StringComparison.Ordinal);
        return port > 0 ? $"http://{name[..port]}:{name[(port + 2)..]}{uri.PathAndQuery}" : null;
    }
}
