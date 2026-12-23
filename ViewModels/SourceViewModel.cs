using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public sealed class SourceViewModel : ObservableObject
{
    private SourceEntry _schedule = new();
    private SourceEntry _stream = new();
    private string? _error;

    public SourceViewModel(Action saved)
    {
        AddListCommand = new RelayCommand(() => ChannelLists.Add(new SourceEntry()));
        RemoveListCommand = new RelayCommand(parameter =>
        {
            if (parameter is SourceEntry entry)
                ChannelLists.Remove(entry);
        });

        SaveCommand = new RelayCommand(async () =>
        {
            var all = ChannelLists.Prepend(Schedule).Append(Stream).ToList();
            var entered = all.Where(entry => !string.IsNullOrWhiteSpace(entry.Url)).ToList();

            // Any address can be left empty, but not all of them, and a name needs one.
            if (entered.Count == 0 || !entered.All(entry => Settings.IsValidUrl(entry.Url))
                || all.Any(entry => !string.IsNullOrWhiteSpace(entry.Name) && string.IsNullOrWhiteSpace(entry.Url)))
            {
                Error = "Enter a full address starting with https://";
                return;
            }

            if (!string.IsNullOrWhiteSpace(Stream.Url) && !HlsLink.Matches(Stream.Url.Trim()))
            {
                Error = "The stream address must be an .m3u8 or .mpd stream.";
                return;
            }

            // A channel list can end in .m3u8 too, and wouldn't play.
            if (Stream.Enabled && await IsChannelListAsync(Stream.Url.Trim()))
            {
                Error = "The stream address is a channel list. Add it under channel lists instead.";
                return;
            }

            try
            {
                Settings.Schedule = Schedule;
                Settings.ChannelLists = ChannelLists;
                Settings.Stream = Stream;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Error = "The address couldn't be saved.";
                return;
            }

            saved();
        });
    }

    // An address that can't be read is left for the player to try.
    private static async Task<bool> IsChannelListAsync(string url)
    {
        if (HlsLink.KindOf(url) != StreamKind.Hls)
            return false;

        try
        {
            return (await ScheduleService.LoadChannelsAsync(url)).Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public ICommand SaveCommand { get; }
    public ICommand AddListCommand { get; }
    public ICommand RemoveListCommand { get; }

    public SourceEntry Schedule { get => _schedule; private set => Set(ref _schedule, value); }

    public ObservableCollection<SourceEntry> ChannelLists { get; } = new();

    public SourceEntry Stream { get => _stream; private set => Set(ref _stream, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    public void Reset()
    {
        Schedule = Settings.Schedule;
        Stream = Settings.Stream;
        ChannelLists.Clear();
        foreach (var entry in Settings.ChannelLists)
            ChannelLists.Add(entry);
        // There is always a row to type in.
        if (ChannelLists.Count == 0)
            ChannelLists.Add(new SourceEntry());
        Error = null;
    }
}
