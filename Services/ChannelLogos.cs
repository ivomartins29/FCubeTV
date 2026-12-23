using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WPFWebApp.Services;

/// <summary>
/// The logos that channel lists name. They are downloaded when a channel comes into view, and small copies are kept
/// in %APPDATA%\FCubeTV\logos. Everything public here is for the interface thread.
/// </summary>
public static class ChannelLogos
{
    private const int Size = 160;
    private const int LargestSide = 8000;
    private const int LargestFile = 3 * 1024 * 1024;
    private const int KeptInMemory = 400;
    private const int Attempts = 4;
    private const long KeptOnDisk = 60 * 1024 * 1024;

    // Long enough that channels scrolled past aren't downloaded.
    private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    private static readonly string Folder = AppFolder.File("logos");

    private static readonly HttpClient Client = CreateClient();

    // Sites limit how much they are asked for at once, so each gets a few downloads at a time.
    private static readonly ConcurrentDictionary<string, Site> Sites = new();

    // A logo that doesn't exist or can't be read is kept as null, so it isn't tried again until the next start.
    private static readonly Dictionary<string, BitmapSource?> Loaded = new();
    private static readonly Queue<string> Order = new();
    private static readonly Dictionary<string, Task<BitmapSource?>> Loading = new();

    private static bool? _enabled;
    private static bool _pruned;

    public static bool Enabled
    {
        get => _enabled ??= Settings.ShowLogos;
        set => Settings.ShowLogos = (_enabled = value).Value;
    }

    /// <summary>True when the answer is known already, even if it is that there is no logo.</summary>
    public static bool TryGet(string address, out BitmapSource? logo) => Loaded.TryGetValue(address, out logo);

    public static async Task<BitmapSource?> GetAsync(string address, CancellationToken cancellation)
    {
        await Task.Delay(Patience, cancellation);
        if (TryGet(address, out var known))
            return known;

        // Channels often share a logo, which is then loaded once.
        if (!Loading.TryGetValue(address, out var loading))
            Loading[address] = loading = LoadAsync(address);
        return await loading.WaitAsync(cancellation);
    }

    private static async Task<BitmapSource?> LoadAsync(string address)
    {
        if (!_pruned)
        {
            _pruned = true;
            _ = Task.Run(Prune);
        }

        BitmapSource? logo;
        try
        {
            logo = await Task.Run(() => ReadOrDownloadAsync(address));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            // It may work later: it is tried again when the channel is next shown.
            return null;
        }
        finally
        {
            Loading.Remove(address);
        }

        if (Loaded.TryAdd(address, logo))
            Order.Enqueue(address);
        while (Order.Count > KeptInMemory)
            Loaded.Remove(Order.Dequeue());
        return logo;
    }

    private static async Task<BitmapSource?> ReadOrDownloadAsync(string address)
    {
        var file = Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Size} {address}")))[..32] + ".png");
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Lifetime)
                return Decode(await File.ReadAllBytesAsync(file));
        }
        catch (Exception)
        {
            // Unreadable or damaged: download it again.
        }

        var content = await DownloadAsync(new Uri(address));
        if (content == null)
            return null;

        try
        {
            var logo = Readable(Decode(content));
            Save(logo, file);
            return logo;
        }
        catch (Exception)
        {
            // Not an image Windows can read, such as an SVG. The channel keeps its play icon.
            return null;
        }
    }

    /// <summary>The file, or null when the site doesn't have it.</summary>
    private static async Task<byte[]?> DownloadAsync(Uri address)
    {
        var site = Sites.GetOrAdd(address.Host, _ => new Site());
        await site.Slots.WaitAsync();
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                await site.TakeTurnAsync();
                using var response = await Client.GetAsync(address);
                if (response.IsSuccessStatusCode)
                    return await response.Content.ReadAsByteArrayAsync();

                if (response.StatusCode != HttpStatusCode.TooManyRequests)
                    return (int)response.StatusCode >= 500
                        ? throw new HttpRequestException("The site has a problem.")
                        : null;

                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2 * attempt);
                if (attempt == Attempts || wait > LongestWait)
                    throw new HttpRequestException("The site is asked for too much.");
                site.SlowDown(wait);
            }
        }
        finally
        {
            site.Slots.Release();
        }
    }

    private sealed class Site
    {
        private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2.5);
        private readonly object _lock = new();
        private DateTime _next;
        private bool _isSlow;

        public SemaphoreSlim Slots { get; } = new(3);

        /// <summary>Once a site has objected, its downloads start one by one with a pause in between.</summary>
        public Task TakeTurnAsync()
        {
            lock (_lock)
            {
                if (!_isSlow)
                    return Task.CompletedTask;

                var now = DateTime.UtcNow;
                var turn = _next > now ? _next : now;
                _next = turn + Pause;
                return Task.Delay(turn - now);
            }
        }

        public void SlowDown(TimeSpan wait)
        {
            lock (_lock)
            {
                _isSlow = true;
                var until = DateTime.UtcNow + wait;
                if (until > _next)
                    _next = until;
            }
        }
    }

    // Read at the size it is shown, so that a huge picture doesn't take up memory.
    internal static BitmapSource Decode(byte[] content)
    {
        var frame = BitmapDecoder.Create(new MemoryStream(content), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        if (frame.PixelWidth > LargestSide || frame.PixelHeight > LargestSide)
            throw new FormatException("The picture is too large.");

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(content);
        if (frame.PixelWidth >= frame.PixelHeight)
            image.DecodePixelWidth = Math.Min(Size, frame.PixelWidth);
        else
            image.DecodePixelHeight = Math.Min(Size, frame.PixelHeight);
        image.EndInit();
        image.Freeze();
        return image;
    }

    // A dark logo on a transparent background can't be seen on a dark tile, so it gets a light one.
    internal static BitmapSource Readable(BitmapSource logo)
    {
        const int margin = 6;
        const int light = 235;

        var source = new FormatConvertedBitmap(logo, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);

        double brightness = 0, opacity = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            brightness += (0.114 * pixels[i] + 0.587 * pixels[i + 1] + 0.299 * pixels[i + 2]) * pixels[i + 3];
            opacity += pixels[i + 3];
        }

        var isDark = opacity > 0 && brightness / opacity < 70;
        var isTransparent = opacity < 0.9 * 255 * width * height;
        // Made anew either way, as pictures can carry a resolution that would show them tiny.
        if (!isDark || !isTransparent)
            return Picture(width, height, pixels);

        int newWidth = width + 2 * margin, newHeight = height + 2 * margin;
        var result = new byte[newWidth * newHeight * 4];
        Array.Fill(result, (byte)light);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var from = (y * width + x) * 4;
            var to = ((y + margin) * newWidth + x + margin) * 4;
            var alpha = pixels[from + 3];
            for (var channel = 0; channel < 3; channel++)
                result[to + channel] = (byte)((pixels[from + channel] * alpha + light * (255 - alpha)) / 255);
        }

        for (var i = 3; i < result.Length; i += 4)
            result[i] = 255;

        return Picture(newWidth, newHeight, result);
    }

    private static BitmapSource Picture(int width, int height, byte[] pixels)
    {
        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        picture.Freeze();
        return picture;
    }

    private static void Save(BitmapSource logo, string file)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(logo));
            using var stream = File.Create(file);
            encoder.Save(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // It is downloaded again next time.
        }
    }

    // Keeps the newest logos, up to the limit.
    private static void Prune()
    {
        try
        {
            long total = 0;
            foreach (var file in new DirectoryInfo(Folder).GetFiles("*.png").OrderByDescending(file => file.LastWriteTimeUtc))
            {
                total += file.Length;
                if (total > KeptOnDisk || DateTime.UtcNow - file.LastWriteTimeUtc > Lifetime)
                    file.Delete();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // No folder yet, or a file in use.
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = LargestFile };
        // Some picture hosts refuse requests that don't name a client.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ChannelLogos/1.0");
        return client;
    }
}
