using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using WPFWebApp.Models;
using WPFWebApp.Services;
using WPFWebApp.ViewModels;

namespace WPFWebApp.ScheduleModule;

public sealed class ScheduleViewModel : ObservableObject
{
    private const string AllCategories = "All";

    private Schedule? _schedule;
    private IReadOnlyList<ScheduleDay> _days = Array.Empty<ScheduleDay>();
    private IReadOnlyList<string> _categories = Array.Empty<string>();
    private IReadOnlyList<Programme> _programmes = Array.Empty<Programme>();
    private ScheduleDay? _selectedDay;
    private string? _selectedCategory;
    private string _search = "";
    private string? _error;
    private bool _isLoading;
    private bool _needsSource;
    private bool _isStale;
    private string? _loadedUrl;
    private readonly DispatcherTimer _retryTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public ScheduleViewModel(Action<Programme, StreamSource> play)
    {
        RefreshCommand = new RelayCommand(async () => await LoadAsync());
        WatchCommand = new RelayCommand(parameter =>
        {
            if (parameter is not StreamSource source)
                return;

            var programme = Programmes.FirstOrDefault(m => m.Sources.Any(s => ReferenceEquals(s, source)));
            if (programme != null)
                play(programme, source);
        });

        // Keep trying after a failure, and at once when the network comes back.
        _retryTimer.Tick += async (_, _) => await LoadAsync();
        var dispatcher = Dispatcher.CurrentDispatcher;
        NetworkChange.NetworkAvailabilityChanged += (_, args) =>
        {
            if (args.IsAvailable)
                dispatcher.InvokeAsync(async () =>
                {
                    if (_retryTimer.IsEnabled)
                        await LoadAsync();
                });
        };
    }

    public ICommand RefreshCommand { get; }
    public ICommand WatchCommand { get; }

    public IReadOnlyList<ScheduleDay> Days { get => _days; private set => Set(ref _days, value); }
    public IReadOnlyList<string> Categories { get => _categories; private set => Set(ref _categories, value); }

    public IReadOnlyList<Programme> Programmes
    {
        get => _programmes;
        private set
        {
            _programmes = value;
            Raise();
            Raise(nameof(Summary));
            Raise(nameof(IsEmpty));
        }
    }

    public ScheduleDay? SelectedDay
    {
        get => _selectedDay;
        set
        {
            if (!Set(ref _selectedDay, value))
                return;

            var previous = SelectedCategory;
            Categories = (value?.Programmes ?? Array.Empty<Programme>())
                .Select(m => m.Category)
                .Distinct()
                .OrderBy(c => c)
                .Prepend(AllCategories)
                .ToList();
            _selectedCategory = previous != null && Categories.Contains(previous) ? previous : AllCategories;
            Raise(nameof(SelectedCategory));
            Filter();
        }
    }

    public string? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (Set(ref _selectedCategory, value))
                Filter();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
                Filter();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (!Set(ref _isLoading, value))
                return;

            Raise(nameof(IsEmpty));
            Raise(nameof(ShowSpinner));
        }
    }

    /// <summary>A refresh over a list that is already on screen doesn't cover it.</summary>
    public bool ShowSpinner => IsLoading && _schedule == null;

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value))
                Raise(nameof(IsEmpty));
        }
    }

    public bool NeedsSource
    {
        get => _needsSource;
        private set
        {
            if (Set(ref _needsSource, value))
                Raise(nameof(IsEmpty));
        }
    }

    public bool IsEmpty => !IsLoading && !NeedsSource && Error == null && Programmes.Count == 0;

    public string Summary => _schedule == null
        ? ""
        : $"{Programmes.Count} {(Programmes.Count == 1 ? "programme" : "programmes")}"
          + (_schedule.LastUpdate.Length > 0 ? $" · schedule updated {_schedule.LastUpdate}" : "")
          + (_isStale ? " · couldn't refresh, showing saved copy" : "");

    public async Task LoadAsync()
    {
        if (IsLoading)
            return;

        var url = Settings.SourceUrl;
        Error = null;
        NeedsSource = !Settings.IsValidUrl(url);
        if (NeedsSource)
        {
            Clear();
            return;
        }

        if (url != _loadedUrl)
            Clear();
        _loadedUrl = url;
        _retryTimer.Stop();

        // Show the last copy at once, then refresh it.
        if (_schedule == null && ScheduleService.LoadCached(url, ScheduleService.CacheFile) is { } cached)
            Show(cached);

        IsLoading = true;
        try
        {
            var schedule = await ScheduleService.LoadAsync(url);
            _isStale = false;
            Show(schedule);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or IOException)
        {
            _retryTimer.Start();
            Fail(NetworkInterface.GetIsNetworkAvailable()
                ? "Couldn't download the schedule. Retrying every 30 seconds; check the source address if this continues."
                : "You're offline. The schedule will load when the connection returns.");
        }
        catch (Exception)
        {
            Fail("The file at your source address couldn't be read as a schedule.");
        }
        finally
        {
            IsLoading = false;
        }

        // The address was changed while this one was loading.
        if (Settings.SourceUrl != url)
            await LoadAsync();
    }

    private void Show(Schedule schedule)
    {
        var previous = SelectedDay?.Name;
        var today = DateTime.Now.DayOfWeek.ToString();

        _schedule = schedule;
        Days = schedule.Days;
        SelectedDay = Days.FirstOrDefault(d => d.Name == previous)
                      ?? Days.FirstOrDefault(d => d.Name == today)
                      ?? Days[0];
    }

    private void Fail(string message)
    {
        // A list that is already on screen is more useful than an error.
        if (_schedule != null)
        {
            _isStale = true;
            Raise(nameof(Summary));
            return;
        }

        Clear();
        Error = message;
    }

    private void Clear()
    {
        _schedule = null;
        _isStale = false;
        Days = Array.Empty<ScheduleDay>();
        SelectedDay = null;
        Raise(nameof(Summary));
    }

    private void Filter()
    {
        var term = Search.Trim();

        Programmes = (SelectedDay?.Programmes ?? Array.Empty<Programme>())
            .Where(m => SelectedCategory is null or AllCategories || m.Category == SelectedCategory)
            .Where(m => term.Length == 0
                        || m.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                        || m.Category.Contains(term, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
    }
}
