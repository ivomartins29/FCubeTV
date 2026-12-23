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

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelChanged;
        Loaded += async (_, _) =>
        {
            _ = PreparePlayerAsync();
            await _viewModel.Games.LoadAsync();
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
            // The player reports this when a match is opened.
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
            WindowState = _stateBeforeFullscreen;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
