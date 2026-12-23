using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using WPFWebApp.Models;
using WPFWebApp.Services;
using WPFWebApp.ViewModels;

namespace WPFWebApp.Views;

public partial class PlayerView : UserControl
{
    // Stream pages usually autoplay muted. This unmutes each video as it starts, in every frame,
    // and stops insisting once the viewer has clicked inside the player.
    private const string UnmuteScript = """
        (() => {
            const seen = new WeakSet();
            let touched = false;
            const unmute = media => {
                if (!media.muted && media.volume > 0) return;
                media.muted = false;
                if (media.volume === 0) media.volume = 1;
            };
            addEventListener('pointerdown', () => touched = true, true);
            addEventListener('playing', e => {
                const media = e.target;
                if (!(media instanceof HTMLMediaElement) || seen.has(media)) return;
                seen.add(media);
                unmute(media);
                // Some players mute again right after starting.
                setTimeout(() => { if (!touched) unmute(media); }, 1500);
            }, true);

            // Some players add their own "click here to unmute" button: press it, then hide it.
            const prompt = /^\s*(click|tap)( here)? to unmute\W*$/i;
            const label = element => element.value || element.textContent || '';
            const pressed = new WeakSet();
            // A stylesheet rule keeps it hidden when the player sets it visible again.
            const hidden = new CSSStyleSheet();
            hidden.replaceSync('[data-gametime-hidden] { display: none !important; }');
            const dismiss = () => {
                for (const element of document.querySelectorAll('body *')) {
                    if (pressed.has(element) || !prompt.test(label(element))) continue;
                    // Wait for the innermost match, whose click also reaches its parents.
                    if ([...element.children].some(child => prompt.test(label(child)))) continue;

                    pressed.add(element);
                    element.click();

                    let outer = element;
                    while (outer.parentElement !== document.body && prompt.test(label(outer.parentElement)))
                        outer = outer.parentElement;
                    outer.setAttribute('data-gametime-hidden', '');
                    if (!document.adoptedStyleSheets.includes(hidden))
                        document.adoptedStyleSheets = [...document.adoptedStyleSheets, hidden];
                }
            };
            let pending = false;
            new MutationObserver(() => {
                if (pending) return;
                pending = true;
                setTimeout(() => { pending = false; dismiss(); }, 300);
            }).observe(document, { childList: true, subtree: true, characterData: true });
        })();
        """;

    // Runs in every frame: reports a video that should be playing but has stopped moving.
    private const string StallScript = """
        (() => {
            const message = 'gametime:stalled';
            if (window === window.top)
                addEventListener('message', e => { if (e.data === message) window.chrome.webview.postMessage(message); });

            const seen = new Map();
            setInterval(() => {
                for (const media of document.querySelectorAll('video')) {
                    const last = seen.get(media) || { time: -1, still: 0, played: false };
                    const playing = !media.paused && !media.ended;
                    const moved = media.currentTime !== last.time;
                    last.played = last.played || (playing && media.currentTime > 0);
                    last.still = playing && !moved && last.played ? last.still + 1 : 0;
                    last.time = media.currentTime;
                    seen.set(media, last);
                    if (last.still === 4) window.top.postMessage(message, '*');
                }
            }, 5000);
        })();
        """;

    private const int MaxRetries = 2;
    private const int MaxRecoveries = 3;

    private static Task<CoreWebView2Environment>? _environment;

    private readonly HashSet<StreamSource> _failed = new();
    private PlayerViewModel? _viewModel;
    // The player page the app itself opened; only that one may fetch through the app.
    private string? _playerPage;
    private bool _closed;
    private bool _switching;
    private bool _waitingForNetwork;
    private bool _onTv;
    private int _retries;
    private int _recoveries;
    private int _request;
    private DateTime _lastRecovery;

    /// <summary>Starting the browser engine is the slow part, so it can be done ahead of the first match.</summary>
    public static Task<CoreWebView2Environment> PrepareAsync()
    {
        if (_environment is { IsFaulted: false })
            return _environment;

        var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameTime");
        // Without this the browser refuses to play sound until the page is clicked.
        var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
        return _environment = CoreWebView2Environment.CreateAsync(null, userData, options);
    }

    public PlayerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += (_, _) => Attach(DataContext as PlayerViewModel);
        Casting.Ended += OnCastEnded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        Attach(DataContext as PlayerViewModel);
        // Looked up ahead of time, so the Cast menu opens at once.
        _ = CastDiscovery.FindAsync();

        try
        {
            var environment = await PrepareAsync();
            if (_closed)
                return;

            await Browser.EnsureCoreWebView2Async(environment);
            if (_closed)
                return;

            var core = Browser.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(HlsLink.Host, Path.Combine(AppContext.BaseDirectory, "Assets", "Player"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.XmlHttpRequest);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Fetch);
            core.WebResourceRequested += OnWebResourceRequested;
            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, args) => args.Handled = true; // blocks pop-ups
            core.ContainsFullScreenElementChanged += (_, _) =>
            {
                if (_viewModel != null)
                    _viewModel.Shell.IsFullscreen = core.ContainsFullScreenElement;
            };
            core.ProcessFailed += OnProcessFailed;
            core.WebMessageReceived += OnWebMessageReceived;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(UnmuteScript);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(StallScript);
            if (_closed)
                return;

            Navigate();
        }
        catch (Exception) when (!_closed)
        {
            ShowMessage("The player couldn't start. Make sure the Microsoft Edge WebView2 Runtime is installed.");
        }
        catch (Exception)
        {
            // The page was left while the browser was still starting.
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Close();

    private void Attach(PlayerViewModel? viewModel)
    {
        if (ReferenceEquals(viewModel, _viewModel))
            return;

        if (_viewModel != null)
            _viewModel.PropertyChanged -= OnViewModelChanged;

        _viewModel = viewModel;

        if (_viewModel != null)
        {
            ShowWebsiteButton();
            ShowChannels();
            _viewModel.PropertyChanged += OnViewModelChanged;
            Navigate();
        }
    }

    private void Close()
    {
        if (_closed)
            return;

        _closed = true;
        // There is no player left to show on the TV.
        if (Casting.Mirroring)
            _ = Casting.StopAsync();
        Casting.Ended -= OnCastEnded;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        Attach(null);
        Browser.Dispose();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlayerViewModel.Selected))
            return;

        ShowWebsiteButton();
        ChannelList.SelectedItem = _viewModel?.Selected;
        Navigate();
    }

    private void ShowChannels()
    {
        var channels = _viewModel!.Channels;
        var offered = channels.Count > 1;
        ChannelsButton.Visibility = ChannelPanel.Visibility = offered ? Visibility.Visible : Visibility.Collapsed;
        ChannelSearch.Text = "";
        ChannelList.ItemsSource = offered ? new ListCollectionView(channels.ToList()) : null;
        ChannelList.SelectedItem = _viewModel.Selected;
        ChannelList.ScrollIntoView(_viewModel.Selected);
    }

    private void Channels_Click(object sender, RoutedEventArgs e) =>
        ChannelPanel.Visibility = ChannelPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void ChannelSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ChannelList.ItemsSource is not ListCollectionView view)
            return;

        var wanted = ChannelSearch.Text.Trim();
        view.Filter = item => ChannelFilter.Matches((StreamSource)item, wanted);
        // Filtering the playing channel out drops the highlight, so put it back.
        ChannelList.SelectedItem = _viewModel?.Selected;
    }

    private void ChannelList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelList.SelectedItem is not StreamSource channel || _viewModel == null || channel == _viewModel.Selected)
            return;

        ShowNotice(null);
        _viewModel.Watch(channel);
    }

    /// <summary>Opens the selected source as a fresh start: on first load, a new choice or Reload.</summary>
    private void Navigate()
    {
        if (!_switching)
            _failed.Clear();

        _retries = 0;
        _recoveries = 0;
        Open(_switching ? "Trying another source…" : "Opening stream…");
    }

    private async void Open(string status)
    {
        if (_closed || _viewModel == null || Browser.CoreWebView2 == null)
            return;

        // While a TV is chosen, everything opened goes there.
        if (Casting.Device is { } tv && !Casting.Mirroring)
        {
            SendToTv(tv);
            return;
        }

        var request = ++_request;
        var source = _viewModel.Selected;
        _onTv = false;
        _waitingForNetwork = false;
        Browser.Visibility = Visibility.Hidden;
        Busy.Visibility = Visibility.Visible;
        Status.Text = status;
        // Whatever was playing mustn't be heard while the next one is looked up.
        _ = Browser.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m => m.pause())");

        var address = source.Url;
        var kind = HlsLink.KindOf(address);
        if (kind == StreamKind.Page && !IsWebPage(address))
        {
            (kind, address) = await StreamProxy.DetectAsync(address, source.Headers);
            if (_closed || request != _request)
                return;
        }

        if (kind != StreamKind.Page)
            Browser.CoreWebView2.Navigate(_playerPage = HlsLink.PageFor(address, kind));
        else if (HlsLink.IsPlain(address))
            ShowMessage("This unencrypted link isn't a stream the player can use, or it isn't answering.");
        else
            Browser.CoreWebView2.Navigate(address);
    }

    private async void SendToTv(CastDevice tv)
    {
        if (_closed || _viewModel == null || Browser.CoreWebView2 == null)
            return;

        var request = ++_request;
        ShowNotice($"Connecting to {tv.Name}…");
        var result = await Casting.PlayAsync(tv, _viewModel.Selected, _viewModel.Title);
        if (_closed || request != _request)
            return;

        if (result == CastResult.Playing)
        {
            _onTv = true;
            ShowNotice(null);
            ShowMessage($"Playing on {tv.Name}. Use the Cast button to stop."
                + (Casting.ThroughThisPc ? "\nIt goes through this PC unencrypted, so others on your network could watch." : ""));
            // Unloads the local player, so the stream isn't downloaded twice.
            Browser.CoreWebView2.Navigate($"https://{HlsLink.Host}/hls.html");
            return;
        }

        var wasOnTv = _onTv;
        await Casting.StopAsync();
        if (_closed || request != _request)
            return;

        ShowNotice(result switch
        {
            CastResult.NotAStream => "This source is a web page, so it can't be sent to the TV. Use Cast › Mirror this screen instead.",
            CastResult.Unreachable => $"{tv.Name} didn't answer. Check that it is on and on the same network.",
            CastResult.Untrusted => $"{tv.Name} couldn't prove it is a genuine Cast device, so nothing was sent to it.",
            _ => $"{tv.Name} couldn't play this stream. If Windows asked about the firewall, allow GameTime and try again."
        });

        // Whatever was playing here carries on, unless it had already moved to the TV.
        if (wasOnTv || Browser.Visibility != Visibility.Visible)
            Navigate();
    }

    private async void Cast_Click(object sender, RoutedEventArgs e)
    {
        // Each click also refreshes the list for the next one.
        var search = CastDiscovery.FindAsync();
        var devices = CastDiscovery.Known;
        if (devices.Count == 0)
        {
            CastButton.IsEnabled = false;
            ShowNotice("Looking for TVs…");
            devices = await search;
            CastButton.IsEnabled = true;
            if (_closed)
                return;
        }

        ShowNotice(devices.Count > 0 ? null : "No TV with Chromecast built-in answered. Check that it is on and on the same network.");

        var menu = new ContextMenu { PlacementTarget = CastButton, Placement = PlacementMode.Bottom };
        void Add(string header, Action action, bool chosen = false)
        {
            var item = new MenuItem { Header = header, IsChecked = chosen };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        foreach (var device in devices)
            Add(device.Name, () => SendToTv(device), !Casting.Mirroring && device.Address.Equals(Casting.Device?.Address));
        // For sources that open as web pages: the TV gets a video of the player instead of the stream.
        foreach (var device in devices)
            Add($"Send player as video to {device.Name}", () => MirrorToTv(device),
                Casting.Mirroring && device.Address.Equals(Casting.Device?.Address));
        if (devices.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var (rate, name) in new[] { (0, "Auto"), (30, "30 fps"), (60, "60 fps") })
                Add($"Video frame rate: {name}", () => ChooseFrameRate(rate), Casting.ChosenFrameRate == rate);
        }

        if (Casting.Device != null)
            Add("Stop casting", StopCasting);
        if (menu.Items.Count > 0)
            menu.Items.Add(new Separator());
        Add("Mirror this screen…", () =>
            Process.Start(new ProcessStartInfo("ms-settings-connectabledevices:devicediscovery") { UseShellExecute = true }));

        menu.IsOpen = true;
    }

    private void ChooseFrameRate(int rate)
    {
        if (Casting.ChosenFrameRate == rate)
            return;

        Casting.ChosenFrameRate = rate;
        // Video already being sent starts again at the new rate.
        if (Casting.Mirroring && Casting.Device is { } tv)
            MirrorToTv(tv);
    }

    private async void MirrorToTv(CastDevice tv)
    {
        if (_closed || _viewModel == null || Window.GetWindow(this) is not { } window)
            return;

        if (WindowCapture.FindFFmpeg() is not { } ffmpeg)
        {
            ShowNotice("Sending the player as video needs FFmpeg. Install it with: winget install Gyan.FFmpeg.Essentials");
            return;
        }

        // The picture is taken from the player, so it has to be playing here.
        if (_onTv)
        {
            await Casting.StopAsync();
            Navigate();
        }

        ShowNotice($"Starting video for {tv.Name}…");
        CastButton.IsEnabled = false;
        // Fullscreen leaves only the player in the window.
        var shell = _viewModel.Shell;
        shell.IsFullscreen = true;
        (window as MainWindow)?.FitFullscreenTo16By9();
        var result = await Casting.MirrorAsync(tv, new WindowInteropHelper(window).Handle, ffmpeg, _viewModel.Title);
        CastButton.IsEnabled = true;
        if (_closed)
        {
            await Casting.StopAsync();
            return;
        }

        if (result != CastResult.Playing)
            shell.IsFullscreen = false;
        ShowNotice(result switch
        {
            CastResult.Playing => $"Sending this player to {tv.Name} at {Casting.FrameRate} fps. Keep the window open; use Cast to stop. Picture and all PC sound travel unencrypted on your network.",
            CastResult.CaptureFailed => "FFmpeg couldn't capture the player. Details are in cast.log.",
            CastResult.Unreachable => $"{tv.Name} didn't answer. Check that it is on and on the same network.",
            CastResult.Untrusted => $"{tv.Name} couldn't prove it is a genuine Cast device, so nothing was sent to it.",
            _ => $"{tv.Name} couldn't play the video. If Windows asked about the firewall, allow GameTime and try again."
        });
    }

    private async void StopCasting()
    {
        ++_request;
        var mirrored = Casting.Mirroring;
        await Casting.StopAsync();
        ShowNotice(null);
        if (_closed)
            return;

        // A mirrored player never stopped playing here; it only has to leave fullscreen.
        if (!mirrored)
            Navigate();
        else if (_viewModel != null)
            _viewModel.Shell.IsFullscreen = false;
    }

    private void OnCastEnded() => Dispatcher.InvokeAsync(() =>
    {
        if (_closed || !_onTv)
            return;

        ShowNotice("The TV stopped playing.");
        Navigate();
    });

    private void ShowNotice(string? message)
    {
        Notice.Text = message ?? "";
        Notice.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
    }

    // The page a playlist names as the stream's referrer is normally the broadcaster's own player.
    private string? WebsiteOf(StreamSource source) =>
        source.Headers != null && source.Headers.TryGetValue("Referer", out var page)
                               && page.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? page
            : null;

    private void ShowWebsiteButton() =>
        Website.Visibility = _viewModel != null && WebsiteOf(_viewModel.Selected) != null
            ? Visibility.Visible
            : Visibility.Collapsed;

    // Opens in the default browser, leaving the app's player paused behind it.
    private void Website_Click(object sender, RoutedEventArgs e)
    {
        if (_closed || _viewModel == null || WebsiteOf(_viewModel.Selected) is not { } page)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            ShowNotice("Windows couldn't open a browser for this website.");
            return;
        }

        _ = Browser.CoreWebView2?.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m => m.pause())");
    }

    private static bool IsWebPage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".php" or ".html" or ".htm";

    private async void Recover()
    {
        if (_closed || _onTv || _viewModel == null)
            return;

        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            _waitingForNetwork = true;
            ShowMessage("You're offline. The stream will reload when the connection returns.");
            return;
        }

        if (_retries < MaxRetries)
        {
            var request = ++_request;
            _retries++;
            Browser.Visibility = Visibility.Hidden;
            Busy.Visibility = Visibility.Visible;
            Status.Text = $"Connection problem. Retrying ({_retries} of {MaxRetries})…";
            await Task.Delay(TimeSpan.FromSeconds(2 * _retries));

            // Unless the viewer has left or picked something else meanwhile.
            if (!_closed && request == _request)
                Open(Status.Text);
            return;
        }

        _failed.Add(_viewModel.Selected);
        var next = _viewModel.Sources.FirstOrDefault(source => !_failed.Contains(source));
        if (next == null)
        {
            ShowMessage(_viewModel.HasAlternatives
                ? "None of the sources loaded. Check your connection and reload."
                : "This stream didn't load. Check your connection and reload.");
            return;
        }

        _switching = true;
        _viewModel.Selected = next;
        _switching = false;
    }

    // A frozen video or a crashed page: reload, but don't loop on a stream that is simply over.
    private void Reconnect()
    {
        if (_onTv)
            return;

        if (DateTime.UtcNow - _lastRecovery > TimeSpan.FromMinutes(5))
            _recoveries = 0;
        if (_recoveries >= MaxRecoveries)
            return;

        _recoveries++;
        _lastRecovery = DateTime.UtcNow;
        Open("Stream stopped. Reconnecting…");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.WebMessageAsJson == "\"gametime:stalled\"")
            Reconnect();
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited
            or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            Reconnect();
        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _environment = null;
            ShowMessage("The player stopped unexpectedly. Go back and open the match again.");
        }
    }

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable)
            Dispatcher.InvokeAsync(() =>
            {
                if (_waitingForNetwork)
                    Navigate();
            });
    }

    // The app fetches streams that need headers or use http://; the rest load as usual.
    private async void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_closed || _viewModel == null || !e.Request.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return;

        var headers = _viewModel.Selected.Headers;
        // Other sites' pages must not be able to reach http servers through the app.
        var plain = HlsLink.Unwrap(e.Request.Uri) != null;
        if (!IsPlayerPage(Browser.CoreWebView2.Source) || (!plain && headers == null))
            return;

        using var deferral = e.GetDeferral();
        var environment = await PrepareAsync();
        if (await StreamProxy.FetchAsync(environment, e.Request, headers, _viewModel.Selected.Url) is { } response)
            e.Response = response;
    }

    // Compared unescaped, since the browser may write the same address differently.
    private bool IsPlayerPage(string url) =>
        _playerPage != null && Uri.UnescapeDataString(url) == Uri.UnescapeDataString(_playerPage);

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            e.Cancel = true;
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        // Cancelled means superseded or blocked above; neither is a failed stream.
        if (_closed || _onTv || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            return;

        // HTTP error responses still render: the site's own page (or a bot check) is more useful than ours.
        if (!IsConnectionFailure(e.WebErrorStatus))
            Browser.Visibility = Visibility.Visible;
        else
            Recover();
    }

    private static bool IsConnectionFailure(CoreWebView2WebErrorStatus status) => status is
        CoreWebView2WebErrorStatus.HostNameNotResolved or
        CoreWebView2WebErrorStatus.CannotConnect or
        CoreWebView2WebErrorStatus.ServerUnreachable or
        CoreWebView2WebErrorStatus.Timeout or
        CoreWebView2WebErrorStatus.Disconnected or
        CoreWebView2WebErrorStatus.ConnectionAborted or
        CoreWebView2WebErrorStatus.ConnectionReset;

    private void ShowMessage(string message)
    {
        Browser.Visibility = Visibility.Hidden;
        Busy.Visibility = Visibility.Collapsed;
        Status.Text = message;
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => Navigate();
}
