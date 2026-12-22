using System.Windows;

namespace Shrinkvert.App;

partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        Refresh();
    }

    void OnToggle(object sender, RoutedEventArgs e)
    {
        if (ExplorerMenu.IsRegistered) ExplorerMenu.Unregister();
        else ExplorerMenu.Register(Environment.ProcessPath!);
        Refresh();
    }

    void Refresh()
    {
        Status.Text = ExplorerMenu.IsRegistered ? "On" : "Off";
        Toggle.Content = ExplorerMenu.IsRegistered ? "Turn off" : "Turn on";
    }
}
