using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WPFWebApp.Models;
using WPFWebApp.Services;
using WPFWebApp.ViewModels;

namespace WPFWebApp.Views;

public partial class ChannelsView : UserControl
{
    private sealed record TileSize(double Width, double Height, double LogoWidth, double LogoHeight, double LabelSize, bool IsCard);

    // From many small tiles to a few large ones. The name goes beside the logo, or below it on a card.
    private static readonly TileSize[] Sizes =
    {
        new(200, 40, 30, 22, 13, false),
        new(280, 50, 40, 30, 14, false),
        new(180, 124, 110, 60, 13, true),
        new(240, 164, 150, 90, 14, true),
        new(320, 214, 200, 130, 15, true)
    };

    private const int DefaultSize = 1;
    private const double Gap = 10;
    private const double ScrollBarWidth = 10;

    private ObservableCollection<ChannelTile[]> _rows = new();
    private ChannelsViewModel? _viewModel;
    private int _size = Math.Clamp(Settings.ChannelSize ?? DefaultSize, 0, Sizes.Length - 1);
    private int _columns = 1;

    public ChannelsView()
    {
        InitializeComponent();
        ApplySize();
        ShowSizeButtons();
        Rows.ItemsSource = _rows;
        DataContextChanged += (_, _) => Attach(DataContext as ChannelsViewModel);
    }

    private void Attach(ChannelsViewModel? viewModel)
    {
        if (_viewModel != null)
            _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = viewModel;
        if (_viewModel != null)
            _viewModel.PropertyChanged += OnViewModelChanged;
        ShowRows();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ChannelsViewModel.Shown))
            return;

        ShowRows();
        // Another list starts at its top.
        Scroller?.ScrollToTop();
        if (_viewModel?.SelectedCountry is { } group)
            Groups.ScrollIntoView(group);
    }

    private ScrollViewer? Scroller => Rows.Template.FindName("Scroller", Rows) as ScrollViewer;

    private void Smaller_Click(object sender, RoutedEventArgs e) => Resize(_size - 1);

    private void Larger_Click(object sender, RoutedEventArgs e) => Resize(_size + 1);

    private void Resize(int size)
    {
        if (size < 0 || size >= Sizes.Length)
            return;

        var first = FirstInView();
        _size = size;
        Settings.ChannelSize = size;
        ApplySize();
        ShowSizeButtons();
        Rearrange(ColumnsIn(Rows.ActualWidth), first);
    }

    private void ShowSizeButtons()
    {
        Smaller.IsEnabled = _size > 0;
        Larger.IsEnabled = _size < Sizes.Length - 1;
    }

    private void ApplySize()
    {
        var size = Sizes[_size];
        Resources["TileHeight"] = size.Height;
        Resources["LogoWidth"] = size.LogoWidth;
        Resources["LogoHeight"] = size.LogoHeight;
        Resources["PlaySize"] = size.IsCard ? 24.0 : 12.0;
        Resources["LabelSize"] = size.LabelSize;
        Resources["Tile"] = Resources[size.IsCard ? "CardTile" : "RowTile"];
        FitTile(Rows.ActualWidth);
    }

    // Where not even one tile fits, it is made narrower rather than cut off.
    private void FitTile(double available)
    {
        const double sides = 26; // a tile's padding and border
        const double labelGap = 12;

        var size = Sizes[_size];
        var beside = sides + (size.IsCard ? 0 : size.LogoWidth + labelGap);
        var room = available - ScrollBarWidth - Gap;
        var width = room > beside ? Math.Min(size.Width, room) : size.Width;
        Resources["TileWidth"] = width;
        Resources["LabelWidth"] = width - beside;
    }

    private void Rows_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        FitTile(e.NewSize.Width);
        var columns = ColumnsIn(e.NewSize.Width);
        if (columns != _columns)
            Rearrange(columns, FirstInView());
    }

    private int ColumnsIn(double width) => Math.Max(1, (int)((width - ScrollBarWidth) / (Sizes[_size].Width + Gap)));

    private int FirstInView() => (int)Math.Round((Scroller?.VerticalOffset ?? 0) / (Sizes[_size].Height + Gap)) * _columns;

    // Starts the rows anew, with the channel that was at the top still there.
    private void Rearrange(int columns, int first)
    {
        _columns = columns;
        _rows = new ObservableCollection<ChannelTile[]>();
        ShowRows();
        Rows.UpdateLayout();
        Scroller?.ScrollToVerticalOffset(first / columns * (Sizes[_size].Height + Gap));
    }

    // Drawing a tile is the slow part, so the ones on screen are kept and given other channels.
    private void ShowRows()
    {
        var channels = _viewModel?.Shown ?? Array.Empty<StreamSource>();
        var count = (channels.Count + _columns - 1) / _columns;

        // Every change to the collection costs a little, so a first list goes in as a whole.
        if (_rows.Count == 0)
        {
            Rows.ItemsSource = _rows = new ObservableCollection<ChannelTile[]>(
                Enumerable.Range(0, count).Select(row => Fill(NewRow(), channels, row)));
            return;
        }

        while (_rows.Count > count)
            _rows.RemoveAt(_rows.Count - 1);
        for (var row = 0; row < _rows.Count; row++)
            Fill(_rows[row], channels, row);
        while (_rows.Count < count)
            _rows.Add(Fill(NewRow(), channels, _rows.Count));
    }

    private ChannelTile[] NewRow() => Enumerable.Range(0, _columns).Select(_ => new ChannelTile()).ToArray();

    private static ChannelTile[] Fill(ChannelTile[] tiles, IReadOnlyList<StreamSource> channels, int row)
    {
        for (var column = 0; column < tiles.Length; column++)
        {
            var index = row * tiles.Length + column;
            tiles[column].Channel = index < channels.Count ? channels[index] : null;
        }

        return tiles;
    }

    // Not a two-way binding: the list clears its selection when its groups are replaced, and a binding that reports
    // this back then ignores the group that should be highlighted instead.
    private void Group_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel != null && e.AddedItems is [ChannelCountry group])
            _viewModel.Country = group.Name;
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ChannelTile { Channel: { } channel })
            _viewModel?.WatchCommand.Execute(channel);
    }
}

/// <summary>A place in the grid of channels, empty at the end of the last row.</summary>
public sealed class ChannelTile : ObservableObject
{
    private StreamSource? _channel;

    public StreamSource? Channel
    {
        get => _channel;
        set
        {
            if (Set(ref _channel, value))
                Raise(nameof(Visibility));
        }
    }

    public Visibility Visibility => Channel == null ? Visibility.Collapsed : Visibility.Visible;
}
