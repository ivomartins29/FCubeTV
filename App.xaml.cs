using System.Windows;
using WPFWebApp.Services;

namespace WPFWebApp;

public partial class App : Application
{
    protected override void OnExit(ExitEventArgs e)
    {
        Casting.Shutdown();
        base.OnExit(e);
    }
}
