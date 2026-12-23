using System.Collections.Generic;
using WPFWebApp.Models;

namespace WPFWebApp.ScheduleModule;

public sealed record Programme(string Time, string Title, string Category, IReadOnlyList<StreamSource> Sources);

public sealed record ScheduleDay(string Name, IReadOnlyList<Programme> Programmes);

public sealed record Schedule(string LastUpdate, IReadOnlyList<ScheduleDay> Days);
