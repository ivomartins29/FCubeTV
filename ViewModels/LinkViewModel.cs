using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public sealed class LinkViewModel : ObservableObject
{
    private IReadOnlyList<StreamSource> _saved = Array.Empty<StreamSource>();
    private string _url = "";
    private string? _error;

    public LinkViewModel(Action<StreamSource, IReadOnlyList<StreamSource>?> play)
    {
        // With more than one saved stream, the player lists them so that another can be picked there.
        void Play(StreamSource stream)
        {
            Error = null;
            play(stream, Saved.Count > 1 && Saved.Contains(stream) ? Saved : null);
        }

        PlayCommand = new RelayCommand(() =>
        {
            var url = Url.Trim();
            if (!Settings.IsValidUrl(url) || !HlsLink.Matches(url))
            {
                Error = "Enter an https:// address of an .m3u8 or .mpd stream.";
                return;
            }

            // A saved stream goes by its own name.
            Play(Saved.FirstOrDefault(stream => stream.Url == url) ?? new StreamSource("Direct stream", url));
        });
        PlaySavedCommand = new RelayCommand(parameter =>
        {
            if (parameter is StreamSource stream)
                Play(stream);
        });
        Reload();
    }

    public ICommand PlayCommand { get; }
    public ICommand PlaySavedCommand { get; }

    public string Url { get => _url; set => Set(ref _url, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    /// <summary>The streams saved on the Source screen that are switched on.</summary>
    public IReadOnlyList<StreamSource> Saved { get => _saved; private set => Set(ref _saved, value); }

    public void Reload()
    {
        Saved = Settings.ActiveStreams;
        Error = null;
    }
}
