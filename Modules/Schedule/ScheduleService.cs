using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ScheduleModule;

public static partial class ScheduleService
{
    private const string DefaultCategory = "Other";

    private static readonly TimeSpan CacheLifetime = TimeSpan.FromHours(24);
    private static readonly HashSet<string> Weekdays = new(Enum.GetNames<DayOfWeek>(), StringComparer.OrdinalIgnoreCase);


    public static async Task<Schedule> LoadAsync(string url)
    {
        var (content, address) = await Downloader.GetAsync(new Uri(url));

        // A web page rather than the schedule itself: follow the text file it loads.
        if (content.TrimStart().StartsWith('<'))
            (content, _) = await Downloader.GetAsync(FindScheduleFile(content, address));

        var schedule = Parse(content);
        SaveCache(url, content);
        return schedule;
    }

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
                    .Select(url => new StreamSource(HlsLink.Marked(Label(url, languages), url), url))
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

    [GeneratedRegex(@"LAST UPDATE:([^|]*)\|")]
    private static partial Regex UpdateRegex();

    [GeneratedRegex(@"^(?<time>\d\d:\d\d)\s+(?<title>.+?)\s*\|\s*(?<url>https?://\S+)$")]
    private static partial Regex ProgrammeRegex();

    [GeneratedRegex(@"^(?<code>[A-Za-z]+\d+)\s+(?<language>[A-Za-z]+)$")]
    private static partial Regex LanguageRegex();

    [GeneratedRegex(@"^(?<name>[A-Za-z]+)(?<number>\d+)$")]
    private static partial Regex CodeRegex();
}
