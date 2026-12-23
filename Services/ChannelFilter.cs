using System;
using System.Globalization;
using System.Linq;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

/// <summary>
/// Channel search: every word typed has to be in the name or the country, in any order. Case, accents and
/// spaces don't matter, so "rtp1" finds "RTP 1" and "tele" finds "Télé".
/// </summary>
public static class ChannelFilter
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static bool Matches(StreamSource channel, string search)
    {
        var text = $"{channel.Label} {channel.Group}";
        var joined = text.Replace(" ", "");
        var compare = CultureInfo.InvariantCulture.CompareInfo;

        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => compare.IndexOf(text, word, Loose) >= 0 || compare.IndexOf(joined, word, Loose) >= 0);
    }
}
