using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using WPFWebApp.Models;
using WPFWebApp.ViewModels;

namespace WPFWebApp.Views;

public partial class ChannelsView : UserControl
{
    // A tile with its margin, and the scroll bar beside the tiles.
    private const double TileWidth = 290;
    private const double ScrollBarWidth = 10;

    private ObservableCollection<ChannelTile[]> _rows = new();
    private ChannelsViewModel? _viewModel;
    private int _columns = 1;

    public ChannelsView()
    {
        InitializeComponent();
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
        (Rows.Template.FindName("Scroller", Rows) as ScrollViewer)?.ScrollToTop();
        if (_viewModel?.SelectedCountry is { } group)
            Groups.ScrollIntoView(group);
    }

    private void Rows_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var columns = Math.Max(1, (int)((e.NewSize.Width - ScrollBarWidth) / TileWidth));
        if (columns == _columns)
            return;

        _columns = columns;
        _rows = new ObservableCollection<ChannelTile[]>();
        ShowRows();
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
