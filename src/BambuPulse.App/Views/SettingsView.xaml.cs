using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;

namespace BambuPulse.App.Views;

public partial class SettingsView : UserControl
{
    private string? shownAccent;

    public SettingsView() => InitializeComponent();

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ShellViewModel old) old.PropertyChanged -= OnModelUpdate;
        if (e.NewValue is ShellViewModel model) model.PropertyChanged += OnModelUpdate;
        SyncAccent();
    }

    private void OnModelUpdate(object? sender, PropertyChangedEventArgs e) => SyncAccent();
    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => SyncAccent();

    private void SyncAccent()
    {
        if (!IsVisible || HexAccent is null || DataContext is not ShellViewModel model || shownAccent == model.Accent) return;
        shownAccent = HexAccent.Text = model.Accent;
        AccentFeedback.Text = "";
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ApplyHex(sender, e);
        e.Handled = true;
    }

    private void ApplyHex(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel model) return;
        if (!AccentColor.TryNormalize(HexAccent.Text, out var hex))
        {
            AccentFeedback.Text = UserMessages.T("InvalidAccent");
            return;
        }

        model.SetAccent.Execute(hex);
        HexAccent.Text = model.Accent;
        AccentFeedback.Text = "";
    }

    private void PickAccent(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel model) return;
        var color = AccentColor.Parse(model.Accent);
        using var picker = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B)
        };
        if (picker.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        model.SetAccent.Execute($"#{picker.Color.R:X2}{picker.Color.G:X2}{picker.Color.B:X2}");
        HexAccent.Text = model.Accent;
        AccentFeedback.Text = "";
    }
}
