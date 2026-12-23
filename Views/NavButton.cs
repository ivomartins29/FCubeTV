using System.Windows.Controls.Primitives;

namespace WPFWebApp.Views;

/// <summary>
/// A sidebar entry, shown as checked while its page is open. Screen readers and other accessibility tools
/// toggle a button without clicking it, which would skip its command, so here a toggle counts as a click.
/// </summary>
public sealed class NavButton : ToggleButton
{
    private bool _clicking;

    protected override void OnClick()
    {
        _clicking = true;
        try
        {
            base.OnClick();
        }
        finally
        {
            _clicking = false;
        }
    }

    // A click toggles too. The checked state itself is left to the binding, which follows the open page.
    protected override void OnToggle()
    {
        if (!_clicking)
            OnClick();
    }
}
