using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.Infrastructure.Lan;

namespace BambuPulse.App.Views;

public partial class LanSetupView : UserControl
{
    private PrinterEndpoint? loadedEndpoint;
    private bool busy;
    private bool editing;
    private int editRevision;
    public event Action<bool>? EditFinished;

    public LanSetupView() => InitializeComponent();

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue || editing || DataContext is not ShellViewModel { Workspace: { } workspace }) return;
        try
        {
            if (workspace.Profiles.Load() is not { } saved || saved.Endpoint == loadedEndpoint) return;
            loadedEndpoint = saved.Endpoint;
            Fill(saved.Endpoint);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            System.Text.Json.JsonException or InvalidDataException or ArgumentException)
        {
            Feedback.Text = UserMessages.T("LanProfileError");
        }
    }

    internal void BeginEdit(PrinterEndpoint endpoint)
    {
        editRevision++;
        editing = true;
        FormTitle.SetResourceReference(TextBlock.TextProperty, "EditPrinter");
        FormHelp.SetResourceReference(TextBlock.TextProperty, "EditPrinterHint");
        ConnectButton.SetResourceReference(ContentControl.ContentProperty, "Save");
        CancelEditButton.Visibility = Visibility.Visible;
        DemoButton.Visibility = ForgetButton.Visibility = Visibility.Collapsed;
        Serial.IsReadOnly = true;
        Feedback.Text = "";
        Fill(endpoint);
        Visibility = Visibility.Visible;
        BringIntoView();
        PrinterName.Focus();
    }

    private void Fill(PrinterEndpoint endpoint)
    {
        PrinterName.Text = endpoint.Name;
        Address.Text = endpoint.Address;
        Serial.Text = endpoint.Serial;
        AllowControls.IsChecked = endpoint.AllowControls;
        AccessCode.Clear();
    }

    internal void DismissEdit()
    {
        editRevision++;
        AccessCode.Clear();
        Visibility = Visibility.Collapsed;
    }

    private void CancelEditClick(object sender, RoutedEventArgs e) => EditFinished?.Invoke(false);

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (busy || DataContext is not ShellViewModel { Workspace: { } workspace } model) return;
        if (!PrinterEndpoint.TryCreate(PrinterName.Text, Address.Text, Serial.Text, AllowControls.IsChecked == true,
                out var endpoint))
        {
            Feedback.Text = UserMessages.T("LanInvalid");
            return;
        }

        var code = AccessCode.Password.Trim();
        if (code.Length != 0 && !PrinterEndpoint.ValidAccessCode(code))
        {
            Feedback.Text = UserMessages.T("CodeInvalid");
            return;
        }

        var revision = editRevision;
        SetBusy(true);
        try
        {
            LanProfile? existing = null;
            try { existing = workspace.Profiles.Load(); }
            catch (Exception error) when (error is IOException or System.Text.Json.JsonException or InvalidDataException or ArgumentException)
            {
                // A fresh enrollment can replace a malformed profile.
            }
            var sameDevice = existing is not null && existing.Endpoint.Serial == endpoint.Serial;
            if (!sameDevice && code.Length == 0)
            {
                Feedback.Text = UserMessages.T("CodeInvalid");
                return;
            }

            if (editing && sameDevice && endpoint.Address == existing!.Endpoint.Address && code.Length == 0)
            {
                Save(model, workspace, existing with { Endpoint = endpoint });
                return;
            }

            Feedback.Text = UserMessages.T("ReadingFingerprint");
            var fingerprint = await PrinterTls.ReadFingerprintAsync(endpoint, PrinterTls.MqttPort, CancellationToken.None);
            if (!IsVisible || revision != editRevision || Window.GetWindow(this) is not { } owner) return;
            var sameIdentity = sameDevice && string.Equals(existing!.MqttPin, fingerprint, StringComparison.OrdinalIgnoreCase);
            if (code.Length == 0)
            {
                if (!sameIdentity)
                {
                    Feedback.Text = UserMessages.T("LanCodeForNewCertificate");
                    return;
                }
                _ = LanProfileStore.ReadCode(existing!);
            }
            if (!sameIdentity && !UserMessages.Confirm(owner,
                    sameDevice ? "ReplaceFingerprint" : "TrustFingerprint", fingerprint))
            {
                Feedback.Text = UserMessages.T("LanCancelled");
                return;
            }

            var profile = new LanProfile(endpoint, code.Length == 0 ? existing!.ProtectedCode : LanProfileStore.Protect(code),
                fingerprint, sameIdentity ? existing!.CameraPin : null);
            Save(model, workspace, profile);
        }
        catch (Exception error) when (error is IOException or SocketException or AuthenticationException or OperationCanceledException)
        {
            Feedback.Text = UserMessages.T("LanProbeFailed");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or CryptographicException or FormatException)
        {
            Feedback.Text = UserMessages.T("LanProfileError");
        }
        finally { SetBusy(false); }
    }

    private void Save(ShellViewModel model, LocalWorkspace workspace, LanProfile profile)
    {
        if (editing)
        {
            workspace.SavePrinterSettings(profile, model.IsLan);
            model.Refresh();
            EditFinished?.Invoke(true);
            return;
        }

        workspace.Configure(profile);
        loadedEndpoint = profile.Endpoint;
        AccessCode.Clear();
        Feedback.Text = UserMessages.T("LanSaved");
        model.UseLan(true);
        model.Navigate.Execute("Dashboard");
    }

    private void DemoClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { Workspace: { } workspace } model) return;
        workspace.Lan.Stop();
        model.UseLan(false);
        model.Navigate.Execute("Dashboard");
    }

    private void ForgetClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel { Workspace: { } workspace } model ||
            !UserMessages.Confirm(Window.GetWindow(this), "ConfirmForget")) return;
        try
        {
            workspace.Forget();
            loadedEndpoint = null;
            Address.Clear();
            Serial.Clear();
            AccessCode.Clear();
            AllowControls.IsChecked = false;
            model.UseLan(false);
            Feedback.Text = UserMessages.T("LanForgotten");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Feedback.Text = UserMessages.T("LanProfileError");
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        ConnectButton.IsEnabled = DemoButton.IsEnabled = ForgetButton.IsEnabled = CancelEditButton.IsEnabled = !value;
        PrinterName.IsEnabled = Address.IsEnabled = Serial.IsEnabled = AccessCode.IsEnabled = AllowControls.IsEnabled = !value;
    }
}
