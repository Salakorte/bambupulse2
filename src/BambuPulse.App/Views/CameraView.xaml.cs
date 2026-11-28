using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.Infrastructure.Lan;

namespace BambuPulse.App.Views;

public partial class CameraView : UserControl
{
    private CancellationTokenSource? stream;
    private Window? enlarged;
    private bool closingStream;
    private bool startPending;
    private bool startQueued;

    public CameraView()
    {
        InitializeComponent();
        Loaded += (_, _) => OnCameraVisibility(IsVisible);
        Unloaded += (_, _) =>
        {
            startPending = false;
            CancelStream();
        };
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => OnCameraVisibility((bool)e.NewValue);

    private void OnCameraVisibility(bool visible)
    {
        startPending = visible;
        if (!visible) CancelStream();
        else StartWhenReady();
    }

    private void StartClick(object sender, RoutedEventArgs e)
    {
        startPending = true;
        StartWhenReady();
    }

    private void StartWhenReady()
    {
        if (!startPending || startQueued || stream is not null || !IsVisible || !IsLoaded) return;
        startQueued = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            startQueued = false;
            if (!startPending || stream is not null || !IsVisible || !IsLoaded) return;
            startPending = false;
            _ = RunStreamAsync();
        });
    }

    private async Task RunStreamAsync()
    {
        if (DataContext is not ShellViewModel { IsLan: true, Workspace: { } workspace } ||
            workspace.Lan.Profile is not { } profile)
        {
            Feedback.Text = UserMessages.T("CameraNeedsLan");
            return;
        }

        var source = stream = new CancellationTokenSource();
        var token = source.Token;
        Connect.Visibility = Visibility.Collapsed;
        ResetPin.IsEnabled = false;
        Stop.Visibility = Visibility.Visible;
        Stop.IsEnabled = true;
        try
        {
            if (profile.CameraPin is null)
            {
                Feedback.Text = UserMessages.T("ReadingFingerprint");
                var pin = await PrinterTls.ReadFingerprintAsync(profile.Endpoint, PrinterTls.CameraPort, token);
                token.ThrowIfCancellationRequested();
                if (!UserMessages.Confirm(Window.GetWindow(this), "TrustCameraFingerprint", pin))
                {
                    Feedback.Text = UserMessages.T("LanCancelled");
                    return;
                }

                token.ThrowIfCancellationRequested();
                profile = profile with { CameraPin = pin };
                workspace.Profiles.Save(profile);
                workspace.Lan.UpdateCameraPin(pin);
            }

            Feedback.Text = UserMessages.T("CameraConnecting");
            var stopwatch = Stopwatch.StartNew();
            var frames = 0;
            double? rate = null;
            await Task.Run(() => P1sCamera.StreamAsync(profile, async (bytes, cancel) =>
            {
                using var memory = new MemoryStream(bytes, writable: false);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 1280;
                image.StreamSource = memory;
                image.EndInit();
                image.Freeze();
                frames++;
                if (stopwatch.Elapsed.TotalSeconds >= 3)
                {
                    rate = frames / stopwatch.Elapsed.TotalSeconds;
                    frames = 0;
                    stopwatch.Restart();
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    if (cancel.IsCancellationRequested || !IsVisible || DataContext is not ShellViewModel { IsCamera: true }) return;
                    Preview.Source = image;
                    Fullscreen.IsEnabled = true;
                    Feedback.Text = rate is double fps
                        ? string.Format(UserMessages.T("CameraRate"), fps)
                        : UserMessages.T("CameraLive");
                }, System.Windows.Threading.DispatcherPriority.Background, cancel);
            }, token), token);
        }
        catch (Exception error) when (token.IsCancellationRequested &&
            error is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            Feedback.Text = UserMessages.T("CameraReady");
        }
        catch (CameraStreamException error)
        {
            var key = error.Failure switch
            {
                CameraFailure.PortUnavailable => "CameraPortUnavailable",
                CameraFailure.SecureConnection => "CameraSecureConnection",
                CameraFailure.FirstFrameTimeout => "CameraFirstFrameTimeout",
                CameraFailure.FirstFrameClosed => "CameraFirstFrameClosed",
                CameraFailure.InvalidFrame => "CameraInvalidFrame",
                _ => "CameraStreamInterrupted"
            };
            Feedback.Text = UserMessages.T(key);
        }
        catch (AuthenticationException)
        {
            Feedback.Text = UserMessages.T("CameraCertificateError");
        }
        catch (Exception error) when (error is SocketException or OperationCanceledException)
        {
            Feedback.Text = UserMessages.T("CameraPortUnavailable");
        }
        catch (Exception error) when (error is IOException or
            NotSupportedException or UnauthorizedAccessException or FormatException or CryptographicException or InvalidOperationException)
        {
            Feedback.Text = UserMessages.T("CameraFailed");
        }
        finally
        {
            stream = null;
            closingStream = false;
            source.Dispose();
            Preview.Source = null;
            Stop.Visibility = Visibility.Collapsed;
            Stop.IsEnabled = Fullscreen.IsEnabled = false;
            Connect.ClearValue(VisibilityProperty);
            ResetPin.IsEnabled = true;
            enlarged?.Close();
            StartWhenReady();
        }
    }

    private void ResetPinClick(object sender, RoutedEventArgs e)
    {
        if (stream is not null || DataContext is not ShellViewModel { Workspace: { } workspace } ||
            workspace.Lan.Profile is not { } profile || !UserMessages.Confirm(Window.GetWindow(this), "ConfirmResetCamera")) return;
        try
        {
            workspace.Profiles.Save(profile with { CameraPin = null });
            workspace.Lan.UpdateCameraPin(null);
            startPending = true;
            StartWhenReady();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Feedback.Text = UserMessages.T("LanProfileError");
        }
    }

    private void StopClick(object sender, RoutedEventArgs e) => CancelStream();

    private void CancelStream()
    {
        if (closingStream || stream is null) return;
        closingStream = true;
        Stop.IsEnabled = false;
        Preview.Source = null;
        Fullscreen.IsEnabled = false;
        stream.Cancel();
    }

    private void FullscreenClick(object sender, RoutedEventArgs e)
    {
        if (Preview.Source is null || enlarged is not null) return;
        var image = new CameraFrame { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        image.SetBinding(CameraFrame.SourceProperty, new Binding(nameof(CameraFrame.Source)) { Source = Preview });
        enlarged = new Window
        {
            Owner = Window.GetWindow(this), WindowStyle = WindowStyle.None, WindowState = WindowState.Maximized,
            ResizeMode = ResizeMode.NoResize, Content = image, Title = UserMessages.T("Camera")
        };
        enlarged.SetResourceReference(Window.BackgroundProperty, "Canvas");
        enlarged.KeyDown += (_, key) => { if (key.Key == Key.Escape) enlarged?.Close(); };
        enlarged.MouseUp += (_, _) => enlarged?.Close();
        enlarged.Closed += (_, _) => enlarged = null;
        enlarged.Show();
    }
}
