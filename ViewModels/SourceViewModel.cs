using System;
using System.IO;
using System.Linq;
using System.Windows.Input;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public sealed class SourceViewModel : ObservableObject
{
    private string _url = "";
    private string _channelsUrl = "";
    private string? _error;

    public SourceViewModel(Action saved)
    {
        SaveCommand = new RelayCommand(() =>
        {
            // Either address can be left empty, but not both.
            var entered = Settings.Lines(ChannelsUrl).Append(Url).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
            if (entered.Count == 0 || !entered.All(Settings.IsValidUrl))
            {
                Error = "Enter a full address starting with https://";
                return;
            }

            try
            {
                Settings.SourceUrl = Url;
                Settings.ChannelsUrl = ChannelsUrl;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Error = "The address couldn't be saved.";
                return;
            }

            saved();
        });
    }

    public ICommand SaveCommand { get; }

    public string Url { get => _url; set => Set(ref _url, value); }

    public string ChannelsUrl { get => _channelsUrl; set => Set(ref _channelsUrl, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    public void Reset()
    {
        Url = Settings.SourceUrl;
        ChannelsUrl = Settings.ChannelsUrl;
        Error = null;
    }
}
