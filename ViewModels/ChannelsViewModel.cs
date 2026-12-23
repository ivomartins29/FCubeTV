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
public sealed record ChannelCountry(string Name, string Label)
{
    // What a screen reader says for it.
    public override string ToString() => Label;
}

public sealed class ChannelsViewModel : ObservableObject
{
    private IReadOnlyList<ChannelCountry> _countries = Array.Empty<ChannelCountry>();
    private IReadOnlyList<StreamSource> _shown = Array.Empty<StreamSource>();
    private string _country = "";
    private string _search = "";
    private string _groupSearch = "";
    private IReadOnlyList<StreamSource> _matching = Array.Empty<StreamSource>();
    private string? _summary;
    private int _failedLists;
    private IReadOnlyList<StreamSource> _channels = Array.Empty<StreamSource>();
    private string? _error;
    private bool _isLoading;
    private bool _needsSource;
    private string? _loadedUrl;
    private StreamSource? _lastChannel;

    /// <param name="play">Plays a channel, with the ones that can be switched to from the player.</param>
    public ChannelsViewModel(Action<StreamSource, IReadOnlyList<StreamSource>> play)
    {
        RefreshCommand = new RelayCommand(async () => await LoadAsync());
        WatchCommand = new RelayCommand(parameter =>
        {
            if (parameter is StreamSource channel)
                play(channel, InCountry);
        });
        WatchLastCommand = new RelayCommand(() =>
        {
            // It may be from another group than the one chosen now.
            if (LastChannel is { } channel)
                play(channel, Country == "" || channel.Group == Country ? InCountry : Channels);
        });
    }

    public ICommand RefreshCommand { get; }
    public ICommand WatchCommand { get; }
    public ICommand WatchLastCommand { get; }

    /// <summary>The channel watched last, if it is in the lists.</summary>
    public StreamSource? LastChannel
    {
        get => _lastChannel;
        private set
        {
            if (Set(ref _lastChannel, value))
                Raise(nameof(HasLastChannel));
        }
    }

    public bool HasLastChannel => LastChannel != null;

    /// <summary>Notes the channel being watched, for opening it again later.</summary>
    public void Remember(StreamSource channel)
    {
        LastChannel = channel;
        Settings.LastChannel = (channel.Url, channel.Label);
    }

    private StreamSource? FindLastChannel()
    {
        var (url, label) = Settings.LastChannel;
        return url == "" ? null
            : Channels.FirstOrDefault(channel => channel.Url == url) ?? Channels.FirstOrDefault(channel => channel.Label == label);
    }

    public IReadOnlyList<StreamSource> Channels
    {
        get => _channels;
        private set
        {
            if (!Set(ref _channels, value))
                return;

            if (value.All(channel => channel.Group != Country))
                _country = "";
            LastChannel = FindLastChannel();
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

    /// <summary>Narrows the list of groups by name. The channels on screen stay as they are.</summary>
    public string GroupSearch
    {
        get => _groupSearch;
        set
        {
            if (Set(ref _groupSearch, value))
                ListGroups();
        }
    }

    /// <summary>Finds channels by name, in the chosen group.</summary>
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
        _matching = Channels.Where(channel => ChannelFilter.Matches(channel.Label, Search)).ToList();
        ListGroups();

        var found = Country == "" ? _matching : _matching.Where(channel => channel.Group == Country).ToList();
        Shown = found;
        Summary = Channels.Count == 0 ? null
            : found.Count == 0 ? "No channels match."
            : $"{found.Count} channels";
        if (_failedLists > 0 && Summary != null)
            Summary += _failedLists == 1 ? " · 1 list didn't load" : $" · {_failedLists} lists didn't load";
    }

    // Only the groups with a channel to show and a name that was searched for. The chosen one always stays.
    private void ListGroups()
    {
        var counts = _matching.Where(channel => channel.Group != null)
            .GroupBy(channel => channel.Group!)
            .ToDictionary(group => group.Key, group => group.Count());
        if (Country != "")
            counts.TryAdd(Country, 0);

        var groups = counts.Where(group => group.Key == Country || ChannelFilter.Matches(group.Key, GroupSearch))
            .OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => new ChannelCountry(group.Key, $"{group.Key}  ({group.Value})"))
            .ToList();
        if (Channels.Any(channel => channel.Group != null))
            groups.Insert(0, new ChannelCountry("", $"All  ({_matching.Count})"));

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
