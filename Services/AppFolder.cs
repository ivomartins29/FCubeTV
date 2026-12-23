using System;
using System.IO;

namespace WPFWebApp.Services;

/// <summary>The folder with the settings, the saved schedule and the browser's data: %APPDATA%\FCubeTV.</summary>
public static class AppFolder
{
    private const string Name = "FCubeTV";

    // What the app was called before, so that updating it keeps the settings.
    private const string OldName = "GameTime";

    public static string Path { get; } = Locate(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    public static string File(string name) => System.IO.Path.Combine(Path, name);

    internal static string Locate(string root)
    {
        var folder = System.IO.Path.Combine(root, Name);
        var old = System.IO.Path.Combine(root, OldName);
        if (Directory.Exists(folder) || !Directory.Exists(old))
            return folder;

        try
        {
            Directory.Move(old, folder);
            return folder;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Most likely the old version is still running. Its folder is used as it is, and moved on a later start.
            return old;
        }
    }
}
