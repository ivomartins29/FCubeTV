using System;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public sealed class LinkViewModel : ObservableObject
{
    private string _url = "";
    private string _saved = "";
    private string? _error;

    public LinkViewModel(Action<StreamSource> play)
    {
        PlayCommand = new RelayCommand(() =>
        {
            var url = Url.Trim();
            if (!Settings.IsValidUrl(url) || !HlsLink.Matches(url))
            {
                Error = "Enter an https:// address of an .m3u8 or .mpd stream.";
                return;
            }

            Error = null;
            // The saved stream goes by the name it was given.
            var saved = Settings.Stream;
            play(new StreamSource(saved.Url == url && saved.Name.Length > 0 ? saved.Name : "Direct stream", url));
        });
        Reload();
    }

    public ICommand PlayCommand { get; }

    public string Url { get => _url; set => Set(ref _url, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    /// <summary>Fills in the address saved on the Source screen, if it changed.</summary>
    public void Reload()
    {
        var saved = Settings.StreamUrl;
        if (saved == _saved)
            return;

        Url = _saved = saved;
        Error = null;
    }
}
