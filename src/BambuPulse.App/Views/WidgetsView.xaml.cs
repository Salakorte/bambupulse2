using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.App.Widgets;
using static BambuPulse.App.Controls.UserMessages;

namespace BambuPulse.App.Views;

public partial class WidgetsView : UserControl
{
    public WidgetsView() => InitializeComponent();

    private WidgetManager? Manager => (DataContext as ShellViewModel)?.Widgets;

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || Manager is not { } manager) return;
        var options = manager.Options;
        Mode.SelectedIndex = (int)options.Mode;
        Top.IsChecked = options.Topmost;
        Taskbar.IsChecked = options.InTaskbar;
        OpacityControl.Value = options.Opacity;
        try { Startup.IsChecked = WidgetManager.RunsAtStartup(); }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            Startup.IsEnabled = false;
        }
    }

    private void ShowClick(object sender, RoutedEventArgs e)
    {
        if (Manager is not { } manager) return;
        manager.Show(new((WidgetMode)Mode.SelectedIndex, Top.IsChecked == true, Taskbar.IsChecked == true, OpacityControl.Value));
        Feedback.Text = T(manager.SaveFailed ? "WidgetSaveError" : "WidgetOpened");
    }

    private void CloseClick(object sender, RoutedEventArgs e)
    {
        Manager?.CloseWidget();
        Feedback.Text = T("WidgetClosed");
    }

    private void TrayClick(object sender, RoutedEventArgs e) => Manager?.HideToTray();

    private void StartupClick(object sender, RoutedEventArgs e)
    {
        try { WidgetManager.SetStartup(Startup.IsChecked == true); }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
        {
            Startup.IsChecked = Startup.IsChecked != true;
            Feedback.Text = T("StartupError");
        }
    }
}
