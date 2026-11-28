using System.Windows;
using System.Windows.Controls;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;

namespace BambuPulse.App.Views;

public partial class PrintersView : UserControl
{
    private Button? editButton;

    public PrintersView()
    {
        InitializeComponent();
        PrinterEditor.EditFinished += FinishEdit;
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue) RefreshSavedRow();
        else if (PrinterEditor is not null)
        {
            PrinterEditor.DismissEdit();
            EditFeedback.Text = "";
        }
    }

    private void RefreshSavedRow()
    {
        if (SavedProfileRow is null) return;
        var saved = DataContext is ShellViewModel { IsLan: false, Workspace: { } workspace }
            ? workspace.ReadSavedPrinter() : null;
        SavedProfileRow.Visibility = saved is null ? Visibility.Collapsed : Visibility.Visible;
        SavedProfileName.Text = saved?.Name ?? "";
    }

    private void EditClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not ShellViewModel { Workspace: { } workspace } ||
            workspace.ReadSavedPrinter() is not { } endpoint ||
            button.Tag is string serial && serial != endpoint.Serial) return;

        editButton = button;
        EditFeedback.Text = "";
        PrinterEditor.BeginEdit(endpoint);
    }

    private void FinishEdit(bool saved)
    {
        PrinterEditor.DismissEdit();
        if (saved) EditFeedback.Text = UserMessages.T("PrinterSettingsSaved");
        RefreshSavedRow();
        editButton?.Focus();
    }
}