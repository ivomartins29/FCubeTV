using System;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public sealed class LinkViewModel : ObservableObject
{
    private string _url = "";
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
            play(new StreamSource("Direct stream", url));
        });
    }

    public ICommand PlayCommand { get; }

    public string Url { get => _url; set => Set(ref _url, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }
}
