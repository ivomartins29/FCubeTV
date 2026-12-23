using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WPFWebApp.Views;

public partial class SourceView : UserControl
{
    public SourceView()
    {
        InitializeComponent();
        Version.Text = $"FCube TV {typeof(SourceView).Assembly.GetName().Version?.ToString(3)}";
    }

    // Opens in the default browser.
    private void Link_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo((string)((Button)sender).Tag) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // Windows has no browser to open it with.
        }
    }
}

/// <summary>Visible when there is a value: only rows inside a list can be removed.</summary>
public sealed class HasValueConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value == null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible when there is no value: the icon that stands in for a logo.</summary>
public sealed class MissingConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value == null ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
