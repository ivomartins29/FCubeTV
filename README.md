<img src="Assets/icon.png" alt="" width="96">

# FCube TV

A Windows app for watching live sports, 24/7 channels and stream links in one place, and sending them to a TV.

- **Games**: lists the games from a TV programme schedule and opens each one in the built-in player.
- **24/7 Channels**: shows channels from your own lists or M3U playlists, with search and groups.
- **Play link**: plays saved HLS and DASH stream addresses.
- **Cast**: sends a stream, or a live video of the player, to a TV with Chromecast built-in.

It comes without any schedule, channels or streams: you add your own on the **Source** screen. FCube TV was called GameTime before.

## Requirements

- Windows 10 or 11 (the installer needs a 64-bit Windows 10 version 1809 or later)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, and the .NET 10 Desktop Runtime to run a build of your own; the installer includes the runtime
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already installed on most up-to-date Windows machines)
- Internet access: the schedule is downloaded each time you open or refresh the games list

## Schedule source

The app ships without a schedule address. Set one on the **Source** screen in the sidebar. It must be an `https://` address, either of a text file in the format the app parses or of a web page that loads such a file, and it is saved in `%APPDATA%\FCubeTV\source.txt`. Streams in it with `http://` addresses are marked **http**: they are unencrypted. You are responsible for the source you use.

Each address on the **Source** screen can be given a name, and has a switch: one that is off stays saved but isn't used. A stream's name is shown as its title in the player. **Games**, **24/7 Channels** and **Play link** appear in the sidebar only when their address is set and switched on.

The **24/7 Channels** screen reads optional channel list addresses from the same **Source** screen (**Add list** adds another), and shows the lists together. Each is an `https://` text file with one `Name - https://…` line per channel, or an M3U playlist. `http://` entries are marked **http**: they are unencrypted, and play only if they are HLS or DASH streams. It is saved in `%APPDATA%\FCubeTV\channels.txt`.

The **Source** screen also takes optional `https://` `.m3u8` or `.mpd` stream addresses (**Add stream** adds another), which are listed on the **Play link** screen. With more than one, the player lists them beside the video so you can switch. They are saved in `%APPDATA%\FCubeTV\stream.txt`.

Search finds channels by name or group. The list of groups narrows to those with a match. When an M3U list sets `group-title`, every group is listed beside the channels; picking one also limits the list in the player to it.

While a channel is playing, the list beside the player switches to another one; the **Channels** button shows or hides it.

## Direct streams

When an M3U entry names a referrer page, the player has a **Website** button that opens it in your default browser, for channels whose stream won't play.

An address in a list without `.m3u8` or `.mpd` is checked when opened, and uses the same player if it turns out to be HLS or DASH.

**Play link** plays an `https://` `.m3u8` address. When the stream offers several resolutions they are listed in the player, starting on the highest; **Auto** follows your connection speed. The player loads [hls.js](https://github.com/video-dev/hls.js) from jsDelivr, so it needs internet access, and the stream's server must allow playback from other sites. `.mpd` (DASH) addresses play too, using [dash.js](https://github.com/Dash-Industry-Forum/dash.js); DRM-protected streams don't. `.m3u8` and `.mpd` links in the schedule or channel list play the same way. When an M3U entry names a user agent, referrer or origin (`#EXTVLCOPT`), the app sends it with the stream's requests. A public test stream: `https://test-streams.mux.dev/x36xhzz/x36xhzz.m3u8`

## Cast to a TV

The **Cast** button in the player sends the stream to a TV with Chromecast built-in (Google Cast) on the same network; the TV fetches and plays it itself. It works with direct HLS and DASH streams. A stream the TV can't fetch itself (it needs request headers or uses http://) goes through this PC **without encryption**, so others on your network could watch it. Sources that open as web pages can't be cast: use **Cast > Mirror this screen**, which opens the Windows wireless display panel.

**Cast > Send player as video** sends the TV a live video of the player, so it also works for web pages. It needs [FFmpeg](https://ffmpeg.org) 8 or newer (`winget install Gyan.FFmpeg.Essentials`), adds a few seconds of delay, takes all of the PC's sound, sends both to the TV **without encryption**, and needs the window left open. On a screen that isn't 16:9, such as an ultrawide one, the player is narrowed to 16:9 meanwhile so that it fills the TV. DRM-protected video is likely to be black. The **Video frame rate** entries in the Cast menu choose 30 or 60 fps; **Auto** tries 60 and falls back to 30 if this PC or the TV can't manage it.

Streams the TV can't fetch itself (because the server wants request headers, or they use `http://`) are relayed through this PC, so keep the app open and allow it through Windows Firewall when asked (tick **Public** too if Windows lists your network as public).

## Connection problems

Failed downloads and streams are retried automatically, and a stream that stays unreachable switches to the next source. The last schedule is kept in `%APPDATA%\FCubeTV\schedule.txt` for up to 24 hours, so the list shows at once on the next start and stays available if a refresh fails.

## Run it with Visual Studio

1. Open `WPFWebApp.sln` in Visual Studio 2026 (the first version that supports .NET 10) with the **.NET desktop development** workload.
2. Press **F5** (or **Debug > Start Debugging**).

## Run it from the command line

Run these from the repository folder:

```powershell
dotnet restore FCubeTV.csproj
```

```powershell
dotnet run --project FCubeTV.csproj
```

To build a release version without running it:

```powershell
dotnet build FCubeTV.csproj -c Release
```

The executable is written to `bin\Release\net10.0-windows\`.

## Build the installer

With [Inno Setup 6](https://jrsoftware.org/isinfo.php) installed (`winget install JRSoftware.InnoSetup`):

```powershell
powershell -ExecutionPolicy Bypass -File installer\build.ps1 -Version 1.1.0
```

This writes `installer\Output\FCubeTV-Setup-1.1.0.exe`. It isn't code-signed, so Windows SmartScreen may warn when it is run. It installs for the current user without administrator rights and includes the .NET runtime. Raise `-Version` for each new release. Uninstalling keeps your settings in `%APPDATA%\FCubeTV`. Installing over a version from when the app was called GameTime replaces it, and its settings are moved to the new folder on the first start.

## Privacy

FCube TV has no accounts, analytics or telemetry of its own. It connects to the addresses you add and whatever they lead to, to jsDelivr for the player libraries, and to Cast devices on your network. The WebView2 browser it uses is Microsoft's and follows [Microsoft's own data settings](https://learn.microsoft.com/microsoft-edge/webview2/concepts/data-privacy).

Settings, browser data and `cast.log` stay in `%APPDATA%\FCubeTV`. The log names your TV and the servers you cast from, so look through it before you share it.

## Content

This project hosts, supplies and recommends no streams, channel lists or schedules. Use it only with content you have the right to watch.

## Contributing

Bug reports and pull requests are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). Report security problems privately, as [SECURITY.md](SECURITY.md) describes. Third-party components are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

## License

FCube TV is released under the [MIT License](LICENSE).

## Notes

- Game pages open in WebView2 and keep their data in `%APPDATA%\FCubeTV`.
- The icon is drawn in `Assets\icon.svg`. `icon.png` and `icon.ico` (16 to 256 pixels) are made from it, so update all three together.
