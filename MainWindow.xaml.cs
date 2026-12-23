using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WPFWebApp.ViewModels;
using WPFWebApp.Views;

namespace WPFWebApp;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private WindowState _stateBeforeFullscreen;
    private Rect _boundsBeforeFullscreen;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
        Loaded += async (_, _) =>
        {
            _ = PreparePlayerAsync();
            if (_viewModel.Schedule != null)
                await _viewModel.Schedule.LoadAsync();
        };
    }

    private static async Task PreparePlayerAsync()
    {
        try
        {
            await PlayerView.PrepareAsync();
        }
        catch (Exception)
        {
            // The player reports this when a programme is opened.
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Match the native title bar to the dark theme.
        const int useImmersiveDarkMode = 20;
        var enabled = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, useImmersiveDarkMode, ref enabled, sizeof(int));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.Escape && _viewModel.IsFullscreen)
        {
            _viewModel.IsFullscreen = false;
            e.Handled = true;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsFullscreen))
            return;

        if (_viewModel.IsFullscreen)
        {
            _stateBeforeFullscreen = WindowState;
            _boundsBeforeFullscreen = RestoreBounds;
            Sidebar.Visibility = Visibility.Collapsed;
            WindowStyle = WindowStyle.None;
            // A maximized window has to be re-maximized to cover the taskbar.
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            Sidebar.Visibility = Visibility.Visible;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = WindowState.Normal;
            (Left, Top, Width, Height) = (_boundsBeforeFullscreen.Left, _boundsBeforeFullscreen.Top,
                _boundsBeforeFullscreen.Width, _boundsBeforeFullscreen.Height);
            WindowState = _stateBeforeFullscreen;
        }
    }

    /// <summary>
    /// In fullscreen on a screen that isn't 16:9, narrows the window to 16:9, so that a video of it
    /// fills a TV instead of carrying the bars at the sides of this screen with it.
    /// </summary>
    public void FitFullscreenTo16By9()
    {
        var window = new WindowInteropHelper(this).Handle;
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        const uint nearest = 2;
        if (!_viewModel.IsFullscreen || !GetMonitorInfo(MonitorFromWindow(window, nearest), ref monitor))
            return;

        var screen = monitor.Screen;
        int across = screen.Right - screen.Left, down = screen.Bottom - screen.Top;
        var width = Math.Min(across, down * 16 / 9);
        var height = Math.Min(down, across * 9 / 16);
        // Already 16:9, give or take rounding.
        if (across - width <= 2 && down - height <= 2)
            return;

        // Without this a window that isn't maximized keeps a resizing border.
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Normal;
        const uint noZOrder = 0x0004;
        SetWindowPos(window, IntPtr.Zero, screen.Left + (across - width) / 2, screen.Top + (down - height) / 2,
            width, height, noZOrder);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Screen, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
