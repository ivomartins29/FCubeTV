using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using WPFWebApp.Services;

namespace WPFWebApp.Views;

/// <summary>A channel's logo, loaded once it is on screen. Without one it has no picture, and its Source is null.</summary>
public sealed class ChannelLogo : Image
{
    public static readonly DependencyProperty AddressProperty = DependencyProperty.Register(
        nameof(Address), typeof(string), typeof(ChannelLogo),
        new PropertyMetadata(null, (logo, _) => ((ChannelLogo)logo).Update()));

    private CancellationTokenSource? _loading;

    public ChannelLogo() => IsVisibleChanged += (_, _) => Update();

    public string? Address
    {
        get => (string?)GetValue(AddressProperty);
        set => SetValue(AddressProperty, value);
    }

    private async void Update()
    {
        _loading?.Cancel();
        _loading = null;
        // Switched off, it leaves no gap beside the name. It isn't hidden, as it couldn't tell when to come back.
        MaxWidth = ChannelLogos.Enabled ? double.PositiveInfinity : 0;

        if (Address is not { } address || !ChannelLogos.Enabled)
        {
            Source = null;
            return;
        }

        if (ChannelLogos.TryGet(address, out var known))
        {
            Source = known;
            return;
        }

        Source = null;
        if (!IsVisible)
            return;

        var loading = _loading = new CancellationTokenSource();
        try
        {
            var logo = await ChannelLogos.GetAsync(address, loading.Token);
            if (loading == _loading)
                Source = logo;
        }
        catch (OperationCanceledException)
        {
            // Another channel took this place, or it was scrolled away.
        }
    }
}
