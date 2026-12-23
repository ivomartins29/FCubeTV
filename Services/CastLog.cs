using System;
using System.IO;

namespace WPFWebApp.Services;

/// <summary>What happened during the last cast, in %APPDATA%\GameTime\cast.log, for finding out why one failed.</summary>
public static class CastLog
{
    private const int MaxLines = 400;

    private static readonly object Gate = new();
    private static readonly string File_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTime", "cast.log");
    private static int _lines;

    public static void Start(string line)
    {
        lock (Gate)
            _lines = 0;
        Write(line, true);
    }

    public static void Add(string line) => Write(line, false);

    /// <summary>An address without its query, which may carry an access token.</summary>
    public static string Short(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : "(not an address)";

    private static void Write(string line, bool fresh)
    {
        lock (Gate)
        {
            if (_lines++ >= MaxLines)
                return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
                var text = $"{DateTime.Now:HH:mm:ss.f} {line}{Environment.NewLine}";
                if (fresh)
                    File.WriteAllText(File_, text);
                else
                    File.AppendAllText(File_, text);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The log is only a help; casting carries on without it.
            }
        }
    }
}
