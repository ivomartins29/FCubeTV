using System;
using System.Collections.Generic;
using WPFWebApp.Models;

namespace WPFWebApp.ViewModels;

public sealed class PlayerViewModel : ObservableObject
{
    private StreamSource _selected;

    public PlayerViewModel(MainViewModel shell, string title, IReadOnlyList<StreamSource> sources, StreamSource selected,
        IReadOnlyList<StreamSource>? channels = null)
    {
        Channels = channels ?? Array.Empty<StreamSource>();
        Shell = shell;
        Title = title;
        Sources = sources;
        _selected = selected;
    }

    public MainViewModel Shell { get; }
    public string Title { get; private set; }
    public IReadOnlyList<StreamSource> Sources { get; private set; }

    /// <summary>The other channels that can be switched to from the player; empty for a programme or a link.</summary>
    public IReadOnlyList<StreamSource> Channels { get; }
    public bool HasAlternatives => Sources.Count > 1;

    public StreamSource Selected
    {
        get => _selected;
        set
        {
            // The source chips clear their selection while their list is being replaced.
            if (value != null)
                Set(ref _selected, value);
        }
    }

    /// <summary>Plays another channel in the same player.</summary>
    public void Watch(StreamSource channel)
    {
        if (channel == _selected)
            return;

        _selected = channel;
        Title = channel.Label;
        Sources = new[] { channel };
        Raise(nameof(Title));
        Raise(nameof(Sources));
        Raise(nameof(HasAlternatives));
        Raise(nameof(Selected));
    }
}
