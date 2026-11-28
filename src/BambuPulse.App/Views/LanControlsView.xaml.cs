using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.Infrastructure.Lan;

namespace BambuPulse.App.Views;

public partial class LanControlsView : UserControl
{
    private bool sending;

    public LanControlsView() => InitializeComponent();

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ShellViewModel old) old.PropertyChanged -= Update;
        if (e.NewValue is ShellViewModel model) model.PropertyChanged += Update;
        Refresh();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => Refresh();
    private void OnSpeedChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void Update(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (!IsVisible || ApplySpeed is null || DataContext is not ShellViewModel { Workspace: { } workspace } model) return;
        var lan = workspace.Lan;
        var snapshot = model.Current?.Snapshot;
        var enabled = lan.Profile?.Endpoint.AllowControls == true && snapshot?.AuthorizationRequired != true;
        Actions.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = UserMessages.T(snapshot?.AuthorizationRequired == true ? "FirmwareAuthorization" :
            !enabled ? "ControlsDisabled" : lan.Status == LanStatus.Stale ? "LanStale" : lan.Status != LanStatus.Online ? "ControlsWaiting" : "ControlsState");
        PausePrint.IsEnabled = !sending && lan.CanSend(PrinterAction.Pause);
        ResumePrint.IsEnabled = !sending && lan.CanSend(PrinterAction.Resume);
        StopPrint.IsEnabled = !sending && lan.CanSend(PrinterAction.Stop);
        var action = snapshot?.LightOn == true ? PrinterAction.LightOff : PrinterAction.LightOn;
        Light.Tag = action.ToString();
        Light.Content = UserMessages.T(action == PrinterAction.LightOn ? "LightOn" : "LightOff");
        Light.IsEnabled = !sending && lan.CanSend(action);
        Speed.IsEnabled = !sending && snapshot?.Speed is not null;
        ApplySpeed.IsEnabled = !sending && lan.CanSend(PrinterAction.Speed, Speed.SelectedIndex + 1);
    }

    private async void ActionClick(object sender, RoutedEventArgs e)
    {
        if (sending || DataContext is not ShellViewModel { Workspace: { } workspace, Current: { } current } ||
            sender is not Button { Tag: string key } || !Enum.TryParse<PrinterAction>(key, out var action)) return;
        var snapshot = current.Snapshot;
        if (action == PrinterAction.Stop && !UserMessages.Confirm(Window.GetWindow(this), "ConfirmStop", current.Job)) return;
        sending = true;
        Refresh();
        try
        {
            Feedback.Text = UserMessages.T("SendingCommand");
            var result = await workspace.Lan.SendAsync(snapshot, action, Speed.SelectedIndex + 1);
            Feedback.Text = UserMessages.T("Command" + result);
        }
        finally
        {
            sending = false;
            Refresh();
        }
    }
}
