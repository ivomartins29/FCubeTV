using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WPFWebApp.ScheduleModule;

public partial class ScheduleView : UserControl
{
    public ScheduleView()
    {
        InitializeComponent();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => SearchBox.Focus()));
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) =>
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
}
