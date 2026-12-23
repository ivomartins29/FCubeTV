using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <summary>
/// Turns one window's picture, and the PC's sound, into a live HLS stream in a temporary folder, using FFmpeg.
/// </summary>
public sealed class WindowCapture : IDisposable
{
    public const string Playlist = "index.m3u8";

    // The graphics card's encoder if there is one, else the processor's.
    private static readonly string[] Encoders =
    {
        "h264_amf", "h264_nvenc -preset p4", "h264_qsv",
        "libx264 -preset veryfast -tune zerolatency"
    };

    private readonly CancellationTokenSource _stop = new();
    private Process? _encoder;

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "GameTime-cast-" + Guid.NewGuid().ToString("N"));

    /// <summary>Raised if the capture ends by itself, for instance because the window closed.</summary>
    public event Action? Ended;

    public static string? FindFFmpeg()
    {
        // winget's folders are checked too: a program started before the install doesn't have them on PATH.
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WinGet");
        var packages = Path.Combine(winget, "Packages");
        var installed = Directory.Exists(packages)
            ? Directory.GetDirectories(packages, "Gyan.FFmpeg*")
                .SelectMany(package => Directory.GetDirectories(package, "ffmpeg-*"))
                .OrderByDescending(version => version)
                .Select(version => Path.Combine(version, "bin"))
            : Enumerable.Empty<string>();

        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Append(Path.Combine(winget, "Links"))
            .Concat(installed)
            .Where(folder => folder.Length > 0)
            .Select(folder => Path.Combine(folder, "ffmpeg.exe"))
            .FirstOrDefault(File.Exists);
    }

    /// <param name="mustKeepUp">Give up on an encoder that makes video slower than it is watched.</param>
    /// <returns>False if FFmpeg couldn't capture the window.</returns>
    public async Task<bool> StartAsync(string ffmpeg, IntPtr window, int frameRate, bool mustKeepUp)
    {
        Directory.CreateDirectory(Folder);

        foreach (var encoder in Encoders)
        {
            var process = Start(ffmpeg, window, encoder, frameRate);

            // Ready once there is enough for the TV to start on: three whole segments and the one being written.
            for (var waited = 0; waited < 150 && !process.HasExited && !_stop.IsCancellationRequested; waited++)
            {
                if (Directory.GetFiles(Folder, "*.ts").Length >= 4 && File.Exists(Path.Combine(Folder, Playlist)))
                {
                    if (mustKeepUp && !KeptUp())
                    {
                        CastLog.Add($"{encoder} fell behind at {frameRate} fps");
                        break;
                    }

                    _encoder = process;
                    process.EnableRaisingEvents = true;
                    process.Exited += (_, _) =>
                    {
                        if (!_stop.IsCancellationRequested)
                            Ended?.Invoke();
                    };
                    return true;
                }

                await Task.Delay(100);
            }

            Kill(process);
            // What it wrote mustn't count for the next one.
            foreach (var file in Directory.GetFiles(Folder))
                File.Delete(file);
        }

        return false;
    }

    // The second and third segments hold 4 seconds of video, so should take about that long to make.
    private bool KeptUp() =>
        File.GetLastWriteTimeUtc(Path.Combine(Folder, "index2.ts"))
        - File.GetLastWriteTimeUtc(Path.Combine(Folder, "index0.ts")) < TimeSpan.FromSeconds(4.5);

    public void Dispose()
    {
        _stop.Cancel();
        if (_encoder != null)
            Kill(_encoder);
        _encoder = null;

        try
        {
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Windows clears the temporary folder in its own time.
        }
    }

    private Process Start(string ffmpeg, IntPtr window, string encoder, int frameRate)
    {
        // More frames need more bits for the same picture.
        var bitrate = frameRate > 30 ? "12M" : "8M";
        var picture = $"gfxcapture=hwnd={window.ToInt64()}:max_framerate={frameRate}:capture_cursor=0:width=1920:height=1080" +
                      $":resize_mode=scale_aspect,fps={frameRate}" +
                      // Brought back from the graphics card: AMD's encoder refuses the captured frames as they are.
                      ",hwdownload,format=bgra,format=nv12";

        var arguments =
            $"-hide_banner -loglevel error -f f32le -ar {SystemSound.Rate} -ac {SystemSound.Channels} " +
            $"-thread_queue_size 512 -i pipe:0 -filter_complex \"{picture}[v]\" -map \"[v]\" -map 0:a " +
            $"-c:v {encoder} -b:v {bitrate} -maxrate {bitrate} -bufsize {bitrate} -g {frameRate * 2} -force_key_frames \"expr:gte(t,n_forced*2)\" -c:a aac -b:a 160k -af aresample=async=1 -shortest " +
            "-f hls -hls_time 2 -hls_list_size 6 -hls_flags delete_segments+independent_segments+omit_endlist " +
            $"\"{Path.Combine(Folder, Playlist)}\"";

        var process = Process.Start(new ProcessStartInfo(ffmpeg, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true
        })!;
        process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data != null)
                CastLog.Add($"ffmpeg: {line.Data}");
        };
        process.BeginErrorReadLine();
        SystemSound.CopyTo(process.StandardInput.BaseStream, _stop.Token);
        return process;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit(3000);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // It had already finished.
        }
    }
}
