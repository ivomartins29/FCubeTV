using System;
using System.Globalization;
using System.Linq;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

/// <summary>
/// Search for channels and groups: every word typed has to be in the text, in any order. Case, accents and
/// spaces don't matter, so "rtp1" finds "RTP 1" and "tele" finds "Télé".
/// </summary>
public static class ChannelFilter
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Looks in both the channel's name and its group.</summary>
    public static bool Matches(StreamSource channel, string search) => Matches($"{channel.Label} {channel.Group}", search);

    public static bool Matches(string text, string search)
    {
        var joined = text.Replace(" ", "");
        var compare = CultureInfo.InvariantCulture.CompareInfo;

        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => compare.IndexOf(text, word, Loose) >= 0 || compare.IndexOf(joined, word, Loose) >= 0);
    }
}
