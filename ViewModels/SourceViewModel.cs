using System;
using System.Collections.Generic;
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
    private string? _error;
    private bool _showLogos;

    public SourceViewModel(bool hasSchedule, Action saved)
    {
        HasSchedule = hasSchedule;
        AddListCommand = new RelayCommand(() => ChannelLists.Add(new SourceEntry()));
        AddStreamCommand = new RelayCommand(() => Streams.Add(new SourceEntry()));
        RemoveCommand = new RelayCommand(parameter =>
        {
            if (parameter is SourceEntry entry && !ChannelLists.Remove(entry))
                Streams.Remove(entry);
        });

        SaveCommand = new RelayCommand(async () =>
        {
            // Without the Schedule module its address isn't on the screen. It is kept as it was.
            var all = ChannelLists.Concat(Streams).ToList();
            if (HasSchedule)
                all.Insert(0, Schedule);
            var entered = all.Where(entry => !string.IsNullOrWhiteSpace(entry.Url)).ToList();

            // Any address can be left empty, but not all of them, and a name needs one.
            if (entered.Count == 0 || !entered.All(entry => Settings.IsValidUrl(entry.Url))
                || all.Any(entry => !string.IsNullOrWhiteSpace(entry.Name) && string.IsNullOrWhiteSpace(entry.Url)))
            {
                Error = "Enter a full address starting with https://";
                return;
            }

            var streams = Streams.Where(entry => !string.IsNullOrWhiteSpace(entry.Url)).ToList();
            if (!streams.All(entry => HlsLink.Matches(entry.Url.Trim())))
            {
                Error = "Every stream address must be an .m3u8 or .mpd stream.";
                return;
            }

            // A channel list can end in .m3u8 too, and wouldn't play.
            var lists = await Task.WhenAll(streams.Where(entry => entry.Enabled)
                .Select(entry => IsChannelListAsync(entry.Url.Trim())));
            if (lists.Contains(true))
            {
                Error = "A stream address is a channel list. Add it under channel lists instead.";
                return;
            }

            try
            {
                Settings.Schedule = Schedule;
                Settings.ChannelLists = ChannelLists;
                Settings.Streams = Streams;
                ChannelLogos.Enabled = ShowLogos;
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
            return (await ChannelListService.LoadChannelsAsync(url)).Count > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public ICommand SaveCommand { get; }
    public ICommand AddListCommand { get; }
    public ICommand AddStreamCommand { get; }
    public ICommand RemoveCommand { get; }

    public bool HasSchedule { get; }

    public SourceEntry Schedule { get => _schedule; private set => Set(ref _schedule, value); }

    public ObservableCollection<SourceEntry> ChannelLists { get; } = new();

    public ObservableCollection<SourceEntry> Streams { get; } = new();

    public bool ShowLogos { get => _showLogos; set => Set(ref _showLogos, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    public void Reset()
    {
        Schedule = Settings.Schedule;
        Fill(ChannelLists, Settings.ChannelLists);
        Fill(Streams, Settings.Streams);
        ShowLogos = ChannelLogos.Enabled;
        Error = null;
    }

    private static void Fill(ObservableCollection<SourceEntry> rows, IReadOnlyList<SourceEntry> saved)
    {
        rows.Clear();
        foreach (var entry in saved)
            rows.Add(entry);
        // There is always a row to type in.
        if (rows.Count == 0)
            rows.Add(new SourceEntry());
    }
}
