using System.Windows.Input;
using WPFWebApp.Services;

namespace WPFWebApp.ViewModels;

public enum Section { Games, Channels, Link, Source }

public sealed class MainViewModel : ObservableObject
{
    private Section _section = Section.Games;
    private PlayerViewModel? _player;
    private bool _isFullscreen;

    public MainViewModel()
    {
        Games = new GamesViewModel((match, source) =>
            Player = new PlayerViewModel(this, match.Title, match.Sources, source));

        Channels = new ChannelsViewModel(channel =>
            Player = new PlayerViewModel(this, channel.Label, new[] { channel }, channel, Channels!.InCountry));

        Link = new LinkViewModel((stream, others) =>
            Player = new PlayerViewModel(this, stream.Label, new[] { stream }, stream, others));

        Source = new SourceViewModel(async () =>
        {
            Link.Reload();
            Show(FirstSection());
            await Games.LoadAsync();
        });

        ShowCommand = new RelayCommand(parameter =>
        {
            if (parameter is Section section)
                Show(section);
        });
        BackCommand = new RelayCommand(Back);
        ToggleFullscreenCommand = new RelayCommand(() => IsFullscreen = Player != null && !IsFullscreen);

        Show(FirstSection());
    }

    public GamesViewModel Games { get; }

    public ChannelsViewModel Channels { get; }

    public LinkViewModel Link { get; }

    public SourceViewModel Source { get; }

    public ICommand ShowCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ToggleFullscreenCommand { get; }

    // A menu entry appears once its address is set up and switched on. Source is always there.
    public bool HasGames => Settings.IsValidUrl(Settings.SourceUrl);
    public bool HasChannels => Settings.Lines(Settings.ChannelsUrl).Length > 0;
    public bool HasLink => Settings.ActiveStreams.Count > 0;

    public bool IsGames => _section == Section.Games;
    public bool IsChannels => _section == Section.Channels;
    public bool IsLink => _section == Section.Link;
    public bool IsSource => _section == Section.Source;
    public bool ShowGamesPage => IsGames && Player == null;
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

    private Section FirstSection() =>
        HasGames ? Section.Games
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
        Raise(nameof(HasGames));
        Raise(nameof(HasChannels));
        Raise(nameof(HasLink));
        Raise(nameof(IsGames));
        Raise(nameof(IsChannels));
        Raise(nameof(IsLink));
        Raise(nameof(IsSource));
        Raise(nameof(ShowLinkPage));
        Raise(nameof(ShowChannelsPage));
        Raise(nameof(ShowGamesPage));
        Raise(nameof(ShowSourcePage));
    }
}
