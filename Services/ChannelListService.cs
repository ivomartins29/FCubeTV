using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

/// <summary>Reads channel lists: M3U playlists and plain "Name - address" lists.</summary>
public static partial class ChannelListService
{
    public static async Task<IReadOnlyList<StreamSource>> LoadChannelsAsync(string url)
    {
        var (content, _) = await Downloader.GetAsync(new Uri(url));
        // Lists can hold many thousands of channels, so the window isn't kept waiting for them.
        return await Task.Run(() => ParseChannels(content));
    }

    /// <summary>An M3U playlist, or one "Name - https://…" line per channel. Unencrypted entries are marked.</summary>
    public static IReadOnlyList<StreamSource> ParseChannels(string content)
    {
        // "#EXT-X-" tags belong to a single HLS stream, whose entries are not channels.
        if (content.Contains("#EXT-X-", StringComparison.Ordinal))
            throw new FormatException("This is a single stream, not a channel list.");

        var channels = new List<StreamSource>();
        string? title = null;
        string? group = null;
        string? logo = null;
        var headers = new Dictionary<string, string>();

        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                title = TitleRegex().Match(line).Groups["title"].Value.Trim();
                group = GroupRegex().Match(line) is { Success: true } found ? found.Groups["group"].Value.Trim() : null;
                logo = LogoRegex().Match(line) is { Success: true } picture ? picture.Groups["logo"].Value : null;
                headers = new Dictionary<string, string>();
            }
            else if (OptionRegex().Match(line) is { Success: true } option)
            {
                var name = option.Groups["name"].Value.ToLowerInvariant() switch
                {
                    "user-agent" => "User-Agent",
                    "origin" => "Origin",
                    _ => "Referer"
                };
                headers[name] = option.Groups["value"].Value.Trim();
            }
            else if ((line.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || HlsLink.IsPlain(line))
                     && Uri.TryCreate(line, UriKind.Absolute, out var address))
            {
                // An M3U entry: the address follows its #EXTINF line.
                channels.Add(new StreamSource(HlsLink.Marked(string.IsNullOrEmpty(title) ? address.Host : title, line), line,
                    headers.Count > 0 ? headers : null, string.IsNullOrEmpty(group) ? null : group, logo));
                title = null;
                group = null;
                logo = null;
                headers = new Dictionary<string, string>();
            }
            else if (ChannelRegex().Match(line) is { Success: true } channel)
            {
                var url = channel.Groups["url"].Value;
                channels.Add(new StreamSource(HlsLink.Marked(channel.Groups["name"].Value, url), url));
            }
            else if (line.Length > 0 && !line.StartsWith('#'))
            {
                title = null; // an entry that was skipped, such as an rtmp one
                group = null;
                logo = null;
                headers = new Dictionary<string, string>();
            }
        }

        return channels.Count > 0
            ? channels
            : throw new FormatException("No channels were found in the list.");
    }

    [GeneratedRegex(@"^(?<name>.+?)\s+-\s+(?<url>https?://\S+)$")]
    private static partial Regex ChannelRegex();

    [GeneratedRegex("^#EXTINF:(?:\"[^\"]*\"|[^\",])*,(?<title>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex TitleRegex();

    [GeneratedRegex("group-title=\"(?<group>[^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex GroupRegex();

    [GeneratedRegex("tvg-logo=\"(?<logo>https://[^\"\\s]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LogoRegex();

    [GeneratedRegex("^#EXTVLCOPT:http-(?<name>user-agent|referr?er|origin)=(?<value>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex OptionRegex();
}
