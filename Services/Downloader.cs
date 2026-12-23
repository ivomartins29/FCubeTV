using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace WPFWebApp.Services;

/// <summary>Downloads text files, trying again when a failure may pass.</summary>
public static class Downloader
{
    private static readonly TimeSpan[] RetryDelays = { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3) };

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        // Picks up DNS changes while the app stays open.
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<(string Content, Uri Address)> GetAsync(Uri url)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await GetOnceAsync(url);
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

    private static async Task<(string Content, Uri Address)> GetOnceAsync(Uri url)
    {
        using var response = await Client.GetAsync(url);
        response.EnsureSuccessStatusCode();

        // The address after redirects, which relative links are resolved against.
        var address = response.RequestMessage?.RequestUri ?? url;
        return (await response.Content.ReadAsStringAsync(), address);
    }
}
