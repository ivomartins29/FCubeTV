using System.Collections.Generic;

namespace WPFWebApp.Models;

/// <param name="Headers">Request headers the stream's server expects, if the playlist names any.</param>
/// <param name="Group">The playlist's group for the channel, usually its country.</param>
/// <param name="Logo">The https address of the channel's logo, if the playlist names one.</param>
public sealed record StreamSource(
    string Label, string Url, IReadOnlyDictionary<string, string>? Headers = null, string? Group = null,
    string? Logo = null);

public sealed record Programme(string Time, string Title, string Category, IReadOnlyList<StreamSource> Sources);

public sealed record ScheduleDay(string Name, IReadOnlyList<Programme> Programmes);

public sealed record Schedule(string LastUpdate, IReadOnlyList<ScheduleDay> Days);
