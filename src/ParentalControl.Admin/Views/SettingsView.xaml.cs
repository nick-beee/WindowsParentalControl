using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ParentalControl.Admin.ViewModels;

namespace ParentalControl.Admin.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // The server status reads server_link again every 10 seconds, but only while this view is visible (issue #103).
        Loaded += (_, _) => (DataContext as SettingsViewModel)?.StartServerStatusPolling();
        Unloaded += (_, _) => (DataContext as SettingsViewModel)?.StopServerStatusPolling();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        (e.OldValue as SettingsViewModel)?.StopServerStatusPolling();
        if (IsLoaded)
            (e.NewValue as SettingsViewModel)?.StartServerStatusPolling();
    }

    private void ScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer scv)
        {
            scv.ScrollToVerticalOffset(scv.VerticalOffset - (e.Delta / 2.0));
            e.Handled = true;
        }
    }
}
