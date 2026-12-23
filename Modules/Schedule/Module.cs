using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ScheduleModule;

/// <summary>What the app sees of this module. The app finds it by this name.</summary>
public sealed class Module : IScheduleModule
{
    private readonly ScheduleViewModel _schedule;

    public Module(Action<string, IReadOnlyList<StreamSource>, StreamSource> play)
    {
        _schedule = new ScheduleViewModel((programme, source) => play(programme.Title, programme.Sources, source));
        View = new ScheduleView { DataContext = _schedule };
    }

    public FrameworkElement View { get; }

    public ICommand RefreshCommand => _schedule.RefreshCommand;

    public Task LoadAsync() => _schedule.LoadAsync();
}
