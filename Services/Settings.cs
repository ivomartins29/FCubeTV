using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

public static class Settings
{
    private static readonly string Folder = AppFolder.Path;
    private static readonly string SourceFile = Path.Combine(Folder, "source.txt");
    private static readonly string ChannelsFile = Path.Combine(Folder, "channels.txt");
    private static readonly string StreamFile = Path.Combine(Folder, "stream.txt");
    private static readonly string LogosFile = Path.Combine(Folder, "logos.txt");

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

    public static IReadOnlyList<SourceEntry> Streams
    {
        get => Read(StreamFile);
        set => Write(StreamFile, value);
    }

    /// <summary>How large channels are shown, from 0. The view decides what each size looks like.</summary>
    public static int? ChannelSize
    {
        get => int.TryParse(ReadOption("channel-size.txt"), out var size) ? size : null;
        set => WriteOption("channel-size.txt", value?.ToString() ?? "");
    }

    /// <summary>The channel watched last: its address, and its name in case the list gives it another address.</summary>
    public static (string Url, string Label) LastChannel
    {
        get => Lines(ReadOption("last-channel.txt")) is [var url, var label, ..] ? (url, label) : ("", "");
        set => WriteOption("last-channel.txt", $"{value.Url}\n{value.Label}");
    }

    /// <summary>Whether the sidebar shows only its icons.</summary>
    public static bool IsSidebarCollapsed
    {
        get => ReadOption("sidebar.txt") == "collapsed";
        set => WriteOption("sidebar.txt", value ? "collapsed" : "open");
    }

    /// <summary>Whether channels show the logos their lists name. On unless it was switched off.</summary>
    public static bool ShowLogos
    {
        get => !File.Exists(LogosFile) || File.ReadAllText(LogosFile).Trim() != "off";
        set
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(LogosFile, value ? "on" : "off");
        }
    }

    // The addresses in use: empty when unset or switched off.
    public static string SourceUrl => Schedule is { Enabled: true } entry ? entry.Url : string.Empty;

    /// <summary>The channel lists in use, one address per line.</summary>
    public static string ChannelsUrl =>
        string.Join('\n', ChannelLists.Where(entry => entry.Enabled).Select(entry => entry.Url));

    /// <summary>The saved streams in use, each under its name or else its place in the list.</summary>
    public static IReadOnlyList<StreamSource> ActiveStreams =>
        Streams.Where(entry => entry.Enabled)
            .Select((entry, index) => new StreamSource(entry.Name.Length > 0 ? entry.Name : $"Stream {index + 1}", entry.Url))
            .ToList();

    // These aren't worth an error message, so they fall back to the default.
    private static string ReadOption(string name)
    {
        try
        {
            var file = AppFolder.File(name);
            return File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static void WriteOption(string name, string value)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(AppFolder.File(name), value);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It lasts until the app is closed.
        }
    }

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
