using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

public static partial class ScheduleService
{
    private const string DefaultCategory = "Other";

    private static readonly TimeSpan[] RetryDelays = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3) };
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(24);
    private static readonly HashSet<string> Weekdays = new(Enum.GetNames<DayOfWeek>(), StringComparer.OrdinalIgnoreCase);

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        // Picks up DNS changes while the app stays open.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<Schedule> LoadAsync(string url)
    {
        var (content, address) = await DownloadAsync(new Uri(url));

        // A web page rather than the schedule itself: follow the text file it loads.
        if (content.TrimStart().StartsWith('<'))
            (content, _) = await DownloadAsync(FindScheduleFile(content, address));

        var schedule = Parse(content);
        SaveCache(url, content);
        return schedule;
    }

    public static async Task<IReadOnlyList<StreamSource>> LoadChannelsAsync(string url)
    {
        var (content, _) = await DownloadAsync(new Uri(url));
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
                channels.Add(new StreamSource(Named(string.IsNullOrEmpty(title) ? address.Host : title, line), line,
                    headers.Count > 0 ? headers : null, string.IsNullOrEmpty(group) ? null : group, logo));
                title = null;
                group = null;
                logo = null;
                headers = new Dictionary<string, string>();
            }
            else if (ChannelRegex().Match(line) is { Success: true } channel)
            {
                var url = channel.Groups["url"].Value;
                channels.Add(new StreamSource(Named(channel.Groups["name"].Value, url), url));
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

    private static string Named(string name, string url) => HlsLink.IsPlain(url) ? $"{name} · http" : name;

    /// <summary>The last schedule downloaded from this address, if it is still recent.</summary>
    public static Schedule? LoadCached(string url, string cacheFile)
    {
        try
        {
            if (!File.Exists(cacheFile) || DateTime.UtcNow - File.GetLastWriteTimeUtc(cacheFile) > CacheLifetime)
                return null;

            var parts = File.ReadAllText(cacheFile).Split('\n', 2);
            return parts.Length == 2 && parts[0] == url ? Parse(parts[1]) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    public static string CacheFile { get; } = AppFolder.File("schedule.txt");

    private static void SaveCache(string url, string content)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
            File.WriteAllText(CacheFile, url + "\n" + content);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cache only speeds up the next start.
        }
    }

    private static async Task<(string Content, Uri Address)> DownloadAsync(Uri url)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await DownloadOnceAsync(url);
            }
            catch (Exception exception) when (attempt < RetryDelays.Length && IsTransient(exception))
            {
                await Task.Delay(RetryDelays[attempt]);
            }
        }
    }

    // No answer, a timeout or a server-side error may pass; a 404 or a refusal won't.
    private static bool IsTransient(Exception exception) => exception switch
    {
        TaskCanceledException or IOException => true,
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } =>
            (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests,
        _ => false
    };

    private static async Task<(string Content, Uri Address)> DownloadOnceAsync(Uri url)
    {
        using var response = await Client.GetAsync(url);
        response.EnsureSuccessStatusCode();

        // The address after redirects, which relative links are resolved against.
        var address = response.RequestMessage?.RequestUri ?? url;
        return (await response.Content.ReadAsStringAsync(), address);
    }

    private static Uri FindScheduleFile(string page, Uri address)
    {
        var reference = TextFileRegex().Match(page);

        return reference.Success
               && Uri.TryCreate(address, reference.Groups["file"].Value, out var file)
               && file.Scheme == Uri.UriSchemeHttps
            ? file
            : throw new FormatException("The page doesn't link to a schedule file.");
    }

    /// <summary>
    /// The feed is plain text: a weekday line, then "CODE LANGUAGE" legend lines,
    /// then "HH:mm   Title | url" lines. A programme appears once per stream. The README describes the format.
    /// </summary>
    public static Schedule Parse(string content)
    {
        var lastUpdate = UpdateRegex().Match(content).Groups[1].Value.Trim();
        var days = new List<ScheduleDay>();

        string? dayName = null;
        var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Time, string Title, string Url)>();

        void CloseDay()
        {
            if (dayName != null && entries.Count > 0)
                days.Add(new ScheduleDay(dayName, Group(entries, languages)));

            entries.Clear();
            languages.Clear();
        }

        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();

            if (Weekdays.Contains(line))
            {
                CloseDay();
                dayName = ToTitleCase(line);
            }
            else if (ProgrammeRegex().Match(line) is { Success: true } programme)
            {
                entries.Add((programme.Groups["time"].Value, programme.Groups["title"].Value, programme.Groups["url"].Value));
            }
            else if (LanguageRegex().Match(line) is { Success: true } legend)
            {
                languages[legend.Groups["code"].Value] = ToTitleCase(legend.Groups["language"].Value);
            }
        }

        CloseDay();

        if (days.Count == 0)
            throw new FormatException("No programmes were found in the schedule.");

        return new Schedule(lastUpdate, days);
    }

    private static List<Programme> Group(
        IEnumerable<(string Time, string Title, string Url)> entries,
        IReadOnlyDictionary<string, string> languages)
    {
        return entries
            .GroupBy(e => (e.Time, e.Title))
            .Select(group =>
            {
                var (category, title) = SplitTitle(group.Key.Title);
                var sources = group
                    .Select(e => e.Url)
                    .Distinct()
                    .Select(url => new StreamSource(Named(Label(url, languages), url), url))
                    .ToList();

                return new Programme(group.Key.Time, title, category, sources);
            })
            .ToList();
    }

    private static (string Category, string Title) SplitTitle(string text)
    {
        var separator = text.IndexOf(": ", StringComparison.Ordinal);

        return separator > 0
            ? (text[..separator].Trim(), text[(separator + 2)..].Trim())
            : (DefaultCategory, text);
    }

    private static string Label(string url, IReadOnlyDictionary<string, string> languages)
    {
        var code = Path.GetFileNameWithoutExtension(new Uri(url).AbsolutePath);
        var parts = CodeRegex().Match(code);
        if (!parts.Success)
            return code.ToUpperInvariant();

        var label = $"{parts.Groups["name"].Value.ToUpperInvariant()} {parts.Groups["number"].Value}";

        return languages.TryGetValue(code, out var language) ? $"{label} · {language}" : label;
    }

    private static string ToTitleCase(string value) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(value.ToLowerInvariant());

    [GeneratedRegex(@"[""'](?<file>[^""'<>\s]+\.txt(\?[^""'<>\s]*)?)[""']")]
    private static partial Regex TextFileRegex();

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

    [GeneratedRegex(@"LAST UPDATE:([^|]*)\|")]
    private static partial Regex UpdateRegex();

    [GeneratedRegex(@"^(?<time>\d\d:\d\d)\s+(?<title>.+?)\s*\|\s*(?<url>https?://\S+)$")]
    private static partial Regex ProgrammeRegex();

    [GeneratedRegex(@"^(?<code>[A-Za-z]+\d+)\s+(?<language>[A-Za-z]+)$")]
    private static partial Regex LanguageRegex();

    [GeneratedRegex(@"^(?<name>[A-Za-z]+)(?<number>\d+)$")]
    private static partial Regex CodeRegex();
}
