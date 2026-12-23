using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Input;
using WPFWebApp.Models;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

/// <param name="Name">The group's name, or "" for all channels.</param>
public sealed record ChannelCountry(string Name, string Label);

public sealed class ChannelsViewModel : ObservableObject
{
    private IReadOnlyList<ChannelCountry> _countries = Array.Empty<ChannelCountry>();
    private IReadOnlyList<StreamSource> _shown = Array.Empty<StreamSource>();
    private string _country = "";
    private string _search = "";
    private string? _summary;
    private int _failedLists;
    private IReadOnlyList<StreamSource> _channels = Array.Empty<StreamSource>();
    private string? _error;
    private bool _isLoading;
    private bool _needsSource;
    private string? _loadedUrl;

    public ChannelsViewModel(Action<StreamSource> play)
    {
        RefreshCommand = new RelayCommand(async () => await LoadAsync());
        WatchCommand = new RelayCommand(parameter =>
        {
            if (parameter is StreamSource channel)
                play(channel);
        });
    }

    public ICommand RefreshCommand { get; }
    public ICommand WatchCommand { get; }

    public IReadOnlyList<StreamSource> Channels
    {
        get => _channels;
        private set
        {
            if (!Set(ref _channels, value))
                return;

            if (value.All(channel => channel.Group != Country))
                _country = "";
            Filter();
        }
    }

    public IReadOnlyList<ChannelCountry> Countries { get => _countries; private set => Set(ref _countries, value); }

    public bool HasCountries => Countries.Count > 0;

    /// <summary>The chosen group's name, or "" for all channels.</summary>
    public string Country
    {
        get => _country;
        set
        {
            if (Set(ref _country, value))
                Filter();
        }
    }

    public ChannelCountry? SelectedCountry => Countries.FirstOrDefault(country => country.Name == Country);

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
                Filter();
        }
    }

    /// <summary>The channels on screen.</summary>
    public IReadOnlyList<StreamSource> Shown { get => _shown; private set => Set(ref _shown, value); }

    public string? Summary { get => _summary; private set => Set(ref _summary, value); }

    /// <summary>Every channel of the chosen country, for switching between them in the player.</summary>
    public IReadOnlyList<StreamSource> InCountry =>
        Country == "" ? Channels : Channels.Where(channel => channel.Group == Country).ToList();

    private void Filter()
    {
        var matching = Channels.Where(channel => ChannelFilter.Matches(channel, Search)).ToList();
        ListGroups(matching);

        var found = Country == "" ? matching : matching.Where(channel => channel.Group == Country).ToList();
        Shown = found;
        Summary = Channels.Count == 0 ? null
            : found.Count == 0 ? "No channels match."
            : $"{found.Count} channels";
        if (_failedLists > 0 && Summary != null)
            Summary += _failedLists == 1 ? " · 1 list didn't load" : $" · {_failedLists} lists didn't load";
    }

    // Only the groups with something to show, counted by what matches. The chosen one stays, even at none.
    private void ListGroups(IReadOnlyList<StreamSource> matching)
    {
        var counts = matching.Where(channel => channel.Group != null)
            .GroupBy(channel => channel.Group!)
            .ToDictionary(group => group.Key, group => group.Count());
        if (Country != "")
            counts.TryAdd(Country, 0);

        var groups = counts.OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => new ChannelCountry(group.Key, $"{group.Key}  ({group.Value})"))
            .ToList();
        if (Channels.Any(channel => channel.Group != null))
            groups.Insert(0, new ChannelCountry("", $"All  ({matching.Count})"));

        Countries = groups;
        Raise(nameof(HasCountries));
        // Replacing the items drops the list's highlight.
        Raise(nameof(SelectedCountry));
    }

    public bool IsLoading { get => _isLoading; private set => Set(ref _isLoading, value); }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    public bool NeedsSource { get => _needsSource; private set => Set(ref _needsSource, value); }

    // One list that fails mustn't take the others with it.
    private static async Task<(IReadOnlyList<StreamSource> Channels, string? Error)> LoadListAsync(string url)
    {
        try
        {
            return (await ChannelListService.LoadChannelsAsync(url), null);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            return (Array.Empty<StreamSource>(), "Couldn't download the channel list. Check your connection and the address.");
        }
        catch (Exception)
        {
            return (Array.Empty<StreamSource>(), "The file at your address couldn't be read as a channel list.");
        }
    }

    // In the order of the lists. An address named twice is shown once, keeping the entry that has headers.
    private static IReadOnlyList<StreamSource> Merge(IEnumerable<StreamSource> channels) =>
        channels.GroupBy(channel => channel.Url)
            .Select(same =>
            {
                var best = same.FirstOrDefault(channel => channel.Headers != null) ?? same.First();
                return best with
                {
                    Group = best.Group ?? same.Select(channel => channel.Group).FirstOrDefault(g => g != null),
                    Logo = best.Logo ?? same.Select(channel => channel.Logo).FirstOrDefault(l => l != null)
                };
            })
            .ToList();

    public async Task LoadAsync()
    {
        if (IsLoading)
            return;

        var url = Settings.ChannelsUrl;
        Error = null;
        var addresses = Settings.Lines(url).Where(Settings.IsValidUrl).ToList();
        NeedsSource = addresses.Count == 0;
        if (url != _loadedUrl)
            Channels = Array.Empty<StreamSource>();
        _loadedUrl = url;
        _failedLists = 0;
        if (NeedsSource)
            return;

        IsLoading = true;
        try
        {
            var lists = await Task.WhenAll(addresses.Select(LoadListAsync));
            var channels = await Task.Run(() => Merge(lists.SelectMany(list => list.Channels)));
            _failedLists = lists.Count(list => list.Error != null);

            // A list that is already on screen is more useful than an error.
            if (channels.Count > 0)
            {
                Channels = channels;
            }
            else if (Channels.Count == 0)
                Error = lists[0].Error;
        }
        finally
        {
            IsLoading = false;
        }

        // The address was changed while this one was loading.
        if (Settings.ChannelsUrl != url)
            await LoadAsync();
    }
}
