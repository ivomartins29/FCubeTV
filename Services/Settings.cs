using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

public static class Settings
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTime");
    private static readonly string SourceFile = Path.Combine(Folder, "source.txt");
    private static readonly string ChannelsFile = Path.Combine(Folder, "channels.txt");
    private static readonly string StreamFile = Path.Combine(Folder, "stream.txt");

    // The addresses as the user entered them on the Source screen, switched off ones included.
    public static SourceEntry Schedule
    {
        get => Read(SourceFile).FirstOrDefault() ?? new SourceEntry();
        set => Write(SourceFile, new[] { value });
    }

    public static IReadOnlyList<SourceEntry> ChannelLists
    {
        get => Read(ChannelsFile);
        set => Write(ChannelsFile, value);
    }

    public static SourceEntry Stream
    {
        get => Read(StreamFile).FirstOrDefault() ?? new SourceEntry();
        set => Write(StreamFile, new[] { value });
    }

    // The addresses in use: empty when unset or switched off.
    public static string SourceUrl => Schedule is { Enabled: true } entry ? entry.Url : string.Empty;

    /// <summary>The channel lists in use, one address per line.</summary>
    public static string ChannelsUrl =>
        string.Join('\n', ChannelLists.Where(entry => entry.Enabled).Select(entry => entry.Url));

    public static string StreamUrl => Stream is { Enabled: true } entry ? entry.Url : string.Empty;

    public static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool IsValidUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    // One entry per line: the address, then a tab and the name if it has one. "#" in front switches it off.
    // A line holding only an address, as older versions saved it, is an entry that is on.
    public static SourceEntry Parse(string line)
    {
        var enabled = !line.StartsWith('#');
        var parts = line.TrimStart('#').Split('\t', 2, StringSplitOptions.TrimEntries);
        return new SourceEntry { Enabled = enabled, Url = parts[0], Name = parts.Length > 1 ? parts[1] : "" };
    }

    public static string Format(SourceEntry entry)
    {
        var name = entry.Name.ReplaceLineEndings(" ").Replace('\t', ' ').Trim();
        return (entry.Enabled ? "" : "#") + entry.Url.Trim() + (name.Length > 0 ? "\t" + name : "");
    }

    private static List<SourceEntry> Read(string file) =>
        File.Exists(file)
            ? Lines(File.ReadAllText(file)).Select(Parse).Where(entry => entry.Url.Length > 0).ToList()
            : new List<SourceEntry>();

    private static void Write(string file, IEnumerable<SourceEntry> entries)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(file, string.Join('\n', entries.Where(entry => entry.Url.Trim().Length > 0).Select(Format)));
    }
}
