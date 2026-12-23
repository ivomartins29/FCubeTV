using System;
using System.IO;

namespace WPFWebApp.Services;

public static class Settings
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTime");
    private static readonly string SourceFile = Path.Combine(Folder, "source.txt");

    // Schedule address chosen by the user. Empty until they set one.
    public static string SourceUrl
    {
        get => File.Exists(SourceFile) ? File.ReadAllText(SourceFile).Trim() : string.Empty;
        set
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(SourceFile, value.Trim());
        }
    }

    private static readonly string ChannelsFile = Path.Combine(Folder, "channels.txt");

    // 24/7 channel list addresses, one per line, also chosen by the user.
    public static string ChannelsUrl
    {
        get => File.Exists(ChannelsFile) ? File.ReadAllText(ChannelsFile).Trim() : string.Empty;
        set
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(ChannelsFile, value.Trim());
        }
    }

    public static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool IsValidUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
