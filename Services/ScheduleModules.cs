using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Loader;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using WPFWebApp.Models;

namespace WPFWebApp.Services;

/// <summary>The Schedule screen, which is an optional part of the installation.</summary>
public interface IScheduleModule
{
    FrameworkElement View { get; }
    ICommand RefreshCommand { get; }
    Task LoadAsync();
}

public static class ScheduleModules
{
    private const string FileName = "FCubeTV.Schedule.dll";
    private const string TypeName = "WPFWebApp.ScheduleModule.Module";

    /// <summary>The module from the app's own folder, or null when it isn't installed.</summary>
    /// <param name="play">Plays a stream: the title, all of the programme's streams, and the chosen one.</param>
    public static IScheduleModule? Load(Action<string, IReadOnlyList<StreamSource>, StreamSource> play)
    {
        var file = Path.Combine(AppContext.BaseDirectory, FileName);
        if (!File.Exists(file))
            return null;

        try
        {
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
            // One left behind by another version may not fit this one.
            if (assembly.GetName().Version != typeof(ScheduleModules).Assembly.GetName().Version)
                return null;

            return assembly.GetType(TypeName) is { } type ? Activator.CreateInstance(type, play) as IScheduleModule : null;
        }
        catch (Exception)
        {
            // A damaged module mustn't keep the rest of the app from starting.
            return null;
        }
    }
}
