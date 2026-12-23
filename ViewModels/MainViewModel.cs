using System.Windows.Input;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public enum Section { Schedule, Channels, Link, Source }

public sealed class MainViewModel : ObservableObject
{
    private Section _section = Section.Schedule;
    private PlayerViewModel? _player;
    private bool _isFullscreen;
    private bool _isSidebarCollapsed = Settings.IsSidebarCollapsed;

    public MainViewModel()
    {
        Schedule = ScheduleModules.Load((title, sources, source) =>
            Player = new PlayerViewModel(this, title, sources, source));

        Channels = new ChannelsViewModel((channel, others) =>
        {
            var player = new PlayerViewModel(this, channel.Label, new[] { channel }, channel, others);
            Channels!.Remember(channel);
            // The player can switch to another channel.
            player.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PlayerViewModel.Selected))
                    Channels.Remember(player.Selected);
            };
            Player = player;
        });

        Link = new LinkViewModel((stream, others) =>
            Player = new PlayerViewModel(this, stream.Label, new[] { stream }, stream, others));

        Source = new SourceViewModel(Schedule != null, async () =>
        {
            Link.Reload();
            Show(FirstSection());
            if (Schedule != null)
                await Schedule.LoadAsync();
        });

        ShowCommand = new RelayCommand(parameter =>
        {
            if (parameter is Section section)
                Show(section);
        });
        BackCommand = new RelayCommand(Back);
        ToggleSidebarCommand = new RelayCommand(() => IsSidebarCollapsed = !IsSidebarCollapsed);
        ToggleFullscreenCommand = new RelayCommand(() => IsFullscreen = Player != null && !IsFullscreen);

        Show(FirstSection());
    }

    /// <summary>Null when the Schedule module isn't installed.</summary>
    public IScheduleModule? Schedule { get; }

    public ChannelsViewModel Channels { get; }

    public LinkViewModel Link { get; }

    public SourceViewModel Source { get; }

    public ICommand ShowCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ToggleSidebarCommand { get; }
    public ICommand ToggleFullscreenCommand { get; }

    // A menu entry appears once its address is set up and switched on. Source is always there.
    public bool HasSchedule => Schedule != null && Settings.IsValidUrl(Settings.SourceUrl);
    public bool HasChannels => Settings.Lines(Settings.ChannelsUrl).Length > 0;
    public bool HasLink => Settings.ActiveStreams.Count > 0;

    public bool IsSchedule => _section == Section.Schedule;
    public bool IsChannels => _section == Section.Channels;
    public bool IsLink => _section == Section.Link;
    public bool IsSource => _section == Section.Source;
    public bool ShowSchedulePage => IsSchedule && Player == null;
    public bool ShowChannelsPage => IsChannels && Player == null;
    public bool ShowLinkPage => IsLink && Player == null;
    public bool ShowSourcePage => IsSource && Player == null;

    public PlayerViewModel? Player
    {
        get => _player;
        private set
        {
            if (Set(ref _player, value))
                RaisePages();
        }
    }

    public bool IsFullscreen { get => _isFullscreen; set => Set(ref _isFullscreen, value); }

    public bool IsSidebarCollapsed
    {
        get => _isSidebarCollapsed;
        private set
        {
            if (Set(ref _isSidebarCollapsed, value))
                Settings.IsSidebarCollapsed = value;
        }
    }

    private Section FirstSection() =>
        HasSchedule ? Section.Schedule
        : HasChannels ? Section.Channels
        : HasLink ? Section.Link
        : Section.Source;

    private void Show(Section section)
    {
        _section = section;
        if (section == Section.Source)
            Source.Reset();
        Back();
        RaisePages();
        if (section == Section.Channels)
            _ = Channels.LoadAsync();
    }

    private void Back()
    {
        IsFullscreen = false;
        Player = null;
    }

    private void RaisePages()
    {
        Raise(nameof(HasSchedule));
        Raise(nameof(HasChannels));
        Raise(nameof(HasLink));
        Raise(nameof(IsSchedule));
        Raise(nameof(IsChannels));
        Raise(nameof(IsLink));
        Raise(nameof(IsSource));
        Raise(nameof(ShowLinkPage));
        Raise(nameof(ShowChannelsPage));
        Raise(nameof(ShowSchedulePage));
        Raise(nameof(ShowSourcePage));
    }
}
