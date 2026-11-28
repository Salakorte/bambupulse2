using System.IO;
using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BambuPulse.App;
using BambuPulse.App.Controls;
using BambuPulse.App.ViewModels;
using BambuPulse.App.Views;
using BambuPulse.Core;
using BambuPulse.App.Widgets;
using BambuPulse.Infrastructure.Lan;
using Microsoft.Extensions.Logging.Abstractions;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var clock = new ManualClock();
        var demo = new DemoTelemetry(clock);
        var snapshots = demo.GetSnapshot();
        var printing = snapshots[0];
        Require(snapshots.Count == 3 && snapshots.Select(x => x.State).Distinct().Count() == 3, "Fleet scenarios");
        Require(printing.Progress is > 0 and < 100 && printing.Slots.Count(x => x.Active) == 1, "Job and AMS");
        Require(printing.Trend.Count == 61 && printing.Trend[^1].Nozzle == printing.Nozzle.Actual, "Consistent readings");
        Require(snapshots[2].Nozzle.Actual is null && snapshots[2].Progress is null, "Unavailable values");
        clock.Advance(TimeSpan.FromMinutes(4));
        Require(demo.GetSnapshot()[0].Progress > printing.Progress && demo.GetSnapshot()[0].Remaining < printing.Remaining,
            "Demo advances with the clock");

        var directory = args.FirstOrDefault(x => x != "--loopback");
        var output = directory is not null ? Path.GetFullPath(directory) : null;
        var config = Path.Combine(output ?? Path.Combine(Directory.GetCurrentDirectory(), "artifacts"), $"BambuPulse-check-{Guid.NewGuid():N}");
        var app = new App();
        app.InitializeComponent();
        using var appearance = new Appearance();
        try
        {
            LanChecks.CheckStores(config);
            var store = new PreferencesStore(NullLogger<PreferencesStore>.Instance, config);
            using var lan = new LanPrinterService(clock);
            using var local = new LocalWorkspace(lan, NullLogger<LocalWorkspace>.Instance, config);
            using var widgetManager = new WidgetManager();
            var model = new ShellViewModel(demo, clock, appearance, store, local, widgetManager);
            var window = new MainWindow(model) { ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            widgetManager.Attach(window, model);
            Layout(window);

            var titleBar = (FrameworkElement)window.FindName("TitleBar");
            var maximize = (Button)window.FindName("MaximizeButton");
            var minimize = (Button)window.FindName("MinimizeButton");
            Require(HitTest(window, titleBar.PointToScreen(new Point(465, 22))) == 2,
                "Title strip still participates in native window dragging and double-click");
            Require(HitTest(window, titleBar.PointToScreen(new Point(2, 200))) == 10,
                "Left window border still supports resizing");
            Require(HitTest(window, maximize.PointToScreen(new Point(19, 15))) == 1,
                "Caption control remains an interactive client area");
            Invoke(maximize);
            Require(WaitFor(() => window.WindowState == WindowState.Maximized, TimeSpan.FromSeconds(2)), "Maximize caption button");
            Layout(window);
            Require(maximize.ToolTip as string == "Restaurar tamaño", "Caption button switches to restore");
            Invoke(maximize);
            Require(WaitFor(() => window.WindowState == WindowState.Normal, TimeSpan.FromSeconds(2)), "Restore caption button");
            Invoke(minimize);
            Require(WaitFor(() => window.WindowState == WindowState.Minimized, TimeSpan.FromSeconds(2)), "Minimize caption button");
            SystemCommands.RestoreWindow(window);
            Require(WaitFor(() => window.WindowState == WindowState.Normal, TimeSpan.FromSeconds(2)), "Restore from minimize");
            Layout(window);

            var dashboard = Find<DashboardView>(window).Single();
            var printers = Find<PrintersView>(window).Single();
            var settings = Find<SettingsView>(window).Single();
            var progress = Find<ProgressBar>(dashboard).Single();
            var chart = Find<TemperatureChart>(dashboard).Single();
            Require(dashboard.IsVisible && !printers.IsVisible && !settings.IsVisible, "Initial dashboard");
            Require(progress.Value == model.Current!.Progress && progress.Value > 0, "Bound progress");
            Require(chart.Samples?.Count == 61 && chart.ActualWidth > 200, "Chart layout and samples");
            Require(HasText(dashboard, "PLA Matte") && HasText(dashboard, "Objetivo 220 °C"), "Bound slots and temperatures");
            if (output is not null) Capture(window, Path.Combine(output, "dashboard.png"));

            var printVisual = Find<PrintProgressVisual>(dashboard).Single();
            var printerStage = (FrameworkElement)printVisual.FindName("PrinterStage");
            var gaugeStage = (FrameworkElement)printVisual.FindName("GaugeStage");
            var illustration = (PrinterIllustration)printVisual.FindName("Illustration");
            Require(gaugeStage.IsVisible && !printerStage.IsVisible &&
                Math.Abs(printVisual.BuildFraction - 135d / 186) < 0.001, "Print indicator starts with gauge and uses reported layers");
            printVisual.MotionAllowed = () => false;
            printVisual.SetCurrentValue(PrintProgressVisual.AnimatePrintProperty, false);
            printVisual.SetCurrentValue(PrintProgressVisual.AnimatePrintProperty, true);
            Require(WaitFor(() => printerStage.IsVisible, TimeSpan.FromSeconds(7)) &&
                    !gaugeStage.IsVisible && HasText(printerStage, model.Current!.ProgressText), "Progress alternates into printer animation");
            Require(illustration.IsVisible && illustration.HasP1sEnclosure, "The P1S uses the closed enclosure illustration");
            var start = PrinterIllustration.BuildHeights(0);
            var end = PrinterIllustration.BuildHeights(1);
            Require(start.Bed > end.Bed && start.PartTop == end.PartTop, "The bed lowers while the printed top stays at nozzle height");
            Require(!DependencyPropertyHelper.GetValueSource(illustration, PrinterIllustration.ToolPositionProperty).IsAnimated, "Reduced motion still alternates to a static printer");
            model.SetPrintMotion.Execute("on");
            Layout(window);
            Require(DependencyPropertyHelper.GetValueSource(illustration, PrinterIllustration.ToolPositionProperty).IsAnimated && store.Load().ForcePrintMotion, "Explicitly enabling printer motion starts the head and saves the setting");
            WaitFor(() => false, TimeSpan.FromMilliseconds(360));
            if (output is not null) Capture(window, Path.Combine(output, "print-animation.png"));
            Require(WaitFor(() => gaugeStage.IsVisible, TimeSpan.FromSeconds(6)) && !printerStage.IsVisible,
                    "Progress alternates back into the gauge");
            model.SetPrintMotion.Execute("system");

            model.SetRange.Execute("5");
            Layout(window);
            Require(chart.Minutes == 5, "Chart range command");
            model.Navigate.Execute("Printers");
            Layout(window);
            Require(printers.IsVisible && !dashboard.IsVisible && HasText(printers, "Workshop X1C"), "Printer navigation");
            model.SelectPrinter.Execute("demo-x1");
            Layout(window);
            Require(dashboard.IsVisible && !chart.IsVisible && HasText(dashboard, "Sin conexión"), "Offline dashboard");
            Require(!printVisual.AnimatePrint && gaugeStage.IsVisible && !printerStage.IsVisible, "Offline printer does not animate");
            Require(!illustration.HasP1sEnclosure, "The P1S enclosure is only used for the P1S model");

            model.Navigate.Execute("Settings");
            model.SetTheme.Execute("Light");
            model.SetLanguage.Execute("en");
            Layout(window);
            Require(settings.IsVisible && HasText(settings, "Appearance"), "Language updates in the open window");
            Require(((SolidColorBrush)window.Background).Color.R > 200, "Light theme updates in the open window");
            Require(store.Load() == new Preferences(BambuPulse.App.ThemeMode.Light, "en"), "Settings round trip");
            model.SetTheme.Execute("System");
            Require(model.IsSystem, "System theme command");
            model.SetTheme.Execute("Light");

            model.SelectPrinter.Execute("demo-p1s");
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            Layout(window);
            var viewport = Find<ScrollViewer>(window).First(x => x.ComputedVerticalScrollBarVisibility == Visibility.Visible);
            Require(viewport.ScrollableHeight > 0 && !double.IsNaN(chart.ActualWidth) && chart.ActualWidth > 160,
                "Minimum-size window retains chart and vertical scrolling");
            window.Width = 1280;
            window.Height = 875;
            Layout(window);
            if (output is not null) Capture(window, Path.Combine(output, "dashboard-light.png"));

            model.Navigate.Execute("Settings");
            model.SetTheme.Execute("Dark");
            model.SetLanguage.Execute("es");
            model.SetAccent.Execute("#D99D80");
            Layout(window);
            var copper = Find<RadioButton>(settings).Single(choice => choice.CommandParameter as string == "#D99D80");
            Require(copper.IsChecked == true && store.Load().Accent == "#D99D80", "Accent preset applies and persists");
            if (output is not null) Capture(window, Path.Combine(output, "appearance-copper.png"));
            var draft = Find<TextBox>(settings).Single(field => field.Name == "HexAccent");
            var apply = Find<Button>(settings).Single(action => action.Content as string == "Aplicar color");
            var applyAccent = (IInvokeProvider)new ButtonAutomationPeer(apply).GetPattern(PatternInterface.Invoke)!;
            draft.Text = "invalido";
            model.Refresh();
            Layout(window);
            Require(draft.Text == "invalido", "Live telemetry preserves the custom color draft");
            applyAccent.Invoke();
            Layout(window);
            Require(model.Accent == "#D99D80", "Invalid custom color leaves palette unchanged");
            draft.Text = "#000000";
            applyAccent.Invoke();
            Layout(window);
            var darkAccent = ((SolidColorBrush)app.Resources["Accent"]).Color;
            Require(store.Load().Accent == "#000000" && darkAccent.R > 100, "Very dark accent remains visible in dark theme");
            model.SetTheme.Execute("Light");
            model.SetAccent.Execute("#FFFFFF");
            Layout(window);
            var lightAccent = ((SolidColorBrush)app.Resources["Accent"]).Color;
            Require(store.Load().Accent == "#FFFFFF" && lightAccent.R < 140, "Very light accent remains visible in light theme");
            model.SetTheme.Execute("Dark");
            model.SetAccent.Execute("#D99D80");
            model.Navigate.Execute("Dashboard");
            model.SetRange.Execute("15");
            Layout(window);
            if (output is not null) Capture(window, Path.Combine(output, "dashboard-copper.png"));
            model.SetLanguage.Execute("en");

            foreach (var (mode, filename) in new[]
            {
                (WidgetMode.Compact, "widget-compact.png"), (WidgetMode.Standard, "widget-standard.png"),
                (WidgetMode.Expanded, "widget-expanded.png"), (WidgetMode.Fleet, "widget-fleet.png")
            })
            {
                widgetManager.Show(new(mode));
                Layout(window);
                var sampleWidget = app.Windows.OfType<WidgetWindow>().Single();
                var header = (Button)sampleWidget.FindName("CloseWidget");
                Require(ReferenceEquals(sampleWidget.DataContext, model) && header.IsVisible &&
                    HitTest(sampleWidget, header.PointToScreen(new Point(13, 13))) == 1,
                    "Each layout shares telemetry and has an interactive custom frame");
                var cardScroll = Find<ScrollViewer>(sampleWidget).First();
                Require(cardScroll.ScrollableHeight == 0, $"The default {mode} size displays its full demo content");
                if (output is not null) Capture(sampleWidget, Path.Combine(output, filename));
                widgetManager.CloseWidget();
            }

            clock.Advance(TimeSpan.FromHours(1));
            model.Refresh();
            Layout(window);
            Require(model.Current!.Snapshot.State == PrintState.Idle && progress.Value == 0 &&
                model.Current.Snapshot.Slots.All(slot => !slot.Active) && HasText(dashboard, "No active job"),
                "Demo completion updates the window");
            model.Navigate.Execute("Settings");
            Layout(window);
            var setup = Find<LanSetupView>(settings).Single();
            Require(setup.IsVisible && Find<PasswordBox>(setup).Count() == 1, "LAN enrollment view");
            var storedEndpoint = new PrinterEndpoint("P1S de prueba", "192.168.50.40", "01P000000000001", false);
            var storedCameraPin = new string('B', 64);
            var storedLan = new LanProfile(storedEndpoint, LanProfileStore.Protect("abcd1234"),
                new string('A', 64), storedCameraPin);
            local.Profiles.Save(storedLan);
            model.Navigate.Execute("Printers");
            Layout(window);
            var editSaved = (Button)printers.FindName("EditSavedPrinter");
            Require(editSaved.IsVisible, "The saved LAN printer is editable while demo mode is running");
            Invoke(editSaved);
            Layout(window);
            var editor = (LanSetupView)printers.FindName("PrinterEditor");
            var printerName = (TextBox)editor.FindName("PrinterName");
            var serial = (TextBox)editor.FindName("Serial");
            var allowed = (CheckBox)editor.FindName("AllowControls");
            Require(editor.IsVisible && printerName.Text == storedEndpoint.Name && serial.IsReadOnly &&
                ((PasswordBox)editor.FindName("AccessCode")).Password.Length == 0, "Edit form uses the selected profile and keeps its credential private");
            printerName.Text = "Renombrada";
            allowed.IsChecked = true;
            Invoke((Button)editor.FindName("ConnectButton"));
            Layout(window);
            var edited = local.Profiles.Load()!;
            Require(!editor.IsVisible && HasText(printers, "Renombrada") && edited.Endpoint.AllowControls &&
                edited.ProtectedCode == storedLan.ProtectedCode && edited.CameraPin == storedCameraPin && !model.IsLan,
                "Saving offline changes updates the selected row and preserves connection information");
            Invoke(editSaved);
            Layout(window);
            printerName.Text = "No guardar";
            Invoke((Button)editor.FindName("CancelEditButton"));
            Layout(window);
            Require(local.Profiles.Load()!.Endpoint.Name == "Renombrada" && !editor.IsVisible, "Cancel discards edits");
            local.Profiles.Forget();
            model.UseLan(true);
            model.Navigate.Execute("Dashboard");
            Layout(window);
            Require(model.Printers.Count == 0 && !model.HasDemoPreview && HasText(dashboard, "LAN disconnected"),
                "LAN mode does not present simulated devices");
            model.UseLan(false);
            model.Navigate.Execute("Camera");
            Layout(window);
            var cameraView = Find<CameraView>(window).Single();
            Require(HasText(cameraView, "Set up the P1S over LAN to open its camera."), "Camera auto-start checks for a LAN profile");
            var cameraFrame = (CameraFrame)cameraView.FindName("Preview");
            Require(cameraFrame.ActualHeight == 0, "Camera without a frame does not reserve a black rectangle");
            foreach (var (frameWidth, frameHeight) in new[] { (320, 180), (240, 320) })
            {
                cameraFrame.Source = BitmapSource.Create(frameWidth, frameHeight, 96, 96, PixelFormats.Bgr24, null,
                    new byte[frameWidth * frameHeight * 3], frameWidth * 3);
                Layout(window);
                Require(cameraFrame.ActualWidth > 0 && cameraFrame.ActualHeight > 0 &&
                    Math.Abs(cameraFrame.ActualWidth / cameraFrame.ActualHeight - frameWidth / (double)frameHeight) < 0.005,
                    "Camera surface follows the feed with no extra aspect padding");
            }
            cameraFrame.Source = null;
            if (args.Contains("--loopback")) CheckAutomaticCamera(window, model, lan, cameraFrame);
            model.Navigate.Execute("Inventory");
            Layout(window);
            Require(Find<ListBox>(Find<InventoryView>(window).Single()).Single().Items.Count == 1, "Catalog renders database records");
            model.Navigate.Execute("History");
            Layout(window);
            Require(Find<DataGrid>(Find<HistoryView>(window).Single()).Single().Items.Count == 1, "History renders database records");
            var history = Find<HistoryView>(window).Single();
            var result = Find<ComboBox>(history).Single(control => control.Name == "Result");
            var provider = (IExpandCollapseProvider)new ComboBoxAutomationPeer(result).GetPattern(PatternInterface.ExpandCollapse)!;
            provider.Expand();
            Layout(window);
            var popup = (Popup)result.Template.FindName("PART_Popup", result);
            Require(popup.IsOpen && popup.Child is Border && popup.Child.RenderSize.Width >= result.ActualWidth,
                "Result drop-down opens with its own themed visual and fits the field");
            if (output is not null) CapturePopup(window, popup, Path.Combine(output, "dropdown-dark.png"));
            result.SelectedIndex = 3;
            provider.Collapse();
            Layout(window);
            Require(!popup.IsOpen && Find<DataGrid>(history).Single().Items.Count == 0, "Selection still filters results");
            result.SelectedIndex = 0;
            model.SetTheme.Execute("Light");
            provider.Expand();
            Layout(window);
            Require(popup.IsOpen && ((SolidColorBrush)((Border)popup.Child).Background).Color.R > 200,
                "Open menu uses the active light palette");
            if (output is not null) CapturePopup(window, popup, Path.Combine(output, "dropdown-light.png"));
            provider.Collapse();
            model.SetTheme.Execute("Dark");
            var date = Find<DatePicker>(history).First();
            date.IsDropDownOpen = true;
            Layout(window);
            var calendarPopup = (Popup)date.Template.FindName("PART_Popup", date);
            Require(calendarPopup.IsOpen && calendarPopup.Child is Calendar calendar &&
                    Find<CalendarDayButton>(calendar).Count() == 42, "The themed date picker renders its selectable calendar");
            if (output is not null) CapturePopup(window, calendarPopup, Path.Combine(output, "calendar-dark.png"));
            date.IsDropDownOpen = false;
            date.SelectedDate = new DateTime(2000, 1, 1);
            Layout(window);
            Require(Find<DataGrid>(history).Single().Items.Count == 1, "Date selection binding remains connected");
            date.SelectedDate = null;

            model.Navigate.Execute("Widgets");
            Layout(window);
            var button = Find<Button>(Find<WidgetsView>(window).Single()).Single(x =>
                x.Content as string == "Show or update widget");
            var invoke = (IInvokeProvider)(new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)
                ?? throw new InvalidOperationException("Widget button must support invocation."));
            invoke.Invoke();
            Layout(window);
            var widget = app.Windows.OfType<WidgetWindow>().Single();
            Require(ReferenceEquals(widget.DataContext, model) && Find<ProgressBar>(widget).Any(), "Widget shares live state");
            widget.Close();
            Invoke((Button)window.FindName("CloseButton"));
            Require(WaitFor(() => !window.IsVisible, TimeSpan.FromSeconds(2)), "Close caption button");
            if (args.Contains("--loopback")) Task.Run(LanChecks.CheckLoopbackAsync).GetAwaiter().GetResult();
            Console.WriteLine("PASS: telemetry, WPF startup, progress, temperatures, AMS, chart range, navigation, appearance, settings and resize.");
        }
        finally
        {
            if (Directory.Exists(config))
            {
                foreach (var file in Directory.EnumerateFiles(config)) File.Delete(file);
                Directory.Delete(config);
            }
        }
    }

    private static void CheckAutomaticCamera(Window window, ShellViewModel model, LanPrinterService lan, CameraFrame frame)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=BambuPulse camera fixture", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.UserKeySet);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, PrinterTls.CameraPort);
        listener.Start();
        var pin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var endpoint = new PrinterEndpoint("Fixture", "127.0.0.1", "01P000000000001", false);
        var source = BitmapSource.Create(64, 36, 96, 96, PixelFormats.Bgr24, null, new byte[64 * 36 * 3], 64 * 3);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        var jpeg = buffer.ToArray();

        try
        {
            model.Navigate.Execute("Dashboard");
            lan.Start(new LanProfile(endpoint, LanProfileStore.Protect("abcd1234"), pin, pin));
            model.UseLan(true);
            for (var visit = 0; visit < 2; visit++)
            {
                var serve = Task.Run(async () =>
                {
                    using var client = await listener.AcceptTcpClientAsync(timeout.Token);
                    await using var tls = new SslStream(client.GetStream());
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token);
                    await tls.ReadExactlyAsync(new byte[80], timeout.Token);
                    var header = new byte[16];
                    BinaryPrimitives.WriteInt32LittleEndian(header, jpeg.Length);
                    await tls.WriteAsync(header, timeout.Token);
                    await tls.WriteAsync(jpeg, timeout.Token);
                    try { Require(await tls.ReadAsync(new byte[1], timeout.Token) == 0, "Camera view closes its stream on exit"); }
                    catch (IOException) { }
                }, timeout.Token);

                model.Navigate.Execute("Camera");
                Require(WaitFor(() => frame.Source is not null, TimeSpan.FromSeconds(5)), "Entering the camera tab starts its stream automatically");
                Layout(window);
                Require(Math.Abs(frame.ActualWidth / frame.ActualHeight - 16d / 9) < 0.005, "Live fixture fills an aspect-matched preview");
                model.Navigate.Execute("Dashboard");
                Layout(window);
                Require(!frame.IsVisible, "Leaving the camera route hides the camera view");
                Require(WaitFor(() => frame.Source is null, TimeSpan.FromSeconds(5)), "Leaving the camera tab clears its frame");
                Require(WaitFor(() => serve.IsCompleted, TimeSpan.FromSeconds(5)), "Leaving the camera tab releases its socket");
                serve.GetAwaiter().GetResult();
            }
            listener.Stop();
            model.Navigate.Execute("Camera");
            var camera = Find<CameraView>(window).Single();
            Require(WaitFor(() => Find<TextBlock>(camera).Any(text => text.Text.StartsWith("The camera port (6000) is unreachable")),
                TimeSpan.FromSeconds(6)), "Camera shows a specific message when the saved endpoint does not answer");
            model.Navigate.Execute("Dashboard");
            Console.WriteLine("PASS: camera opens on entry, displays JPEG, closes on exit and reports an unreachable port.");
        }
        finally
        {
            timeout.Cancel();
            listener.Stop();
            lan.Stop();
            model.UseLan(false);
        }
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();

    private static int HitTest(Window window, Point point)
    {
        var coordinates = ((int)point.X & 0xffff) | ((int)point.Y & 0xffff) << 16;
        return (int)SendMessage(new WindowInteropHelper(window).Handle, 0x0084, 0, coordinates);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint parameter, nint data);

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        if (condition()) return true;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        timer.Tick += (_, _) =>
        {
            if (condition() || elapsed.Elapsed >= timeout) frame.Continue = false;
        };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return condition();
    }

    private static void Layout(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static bool HasText(DependencyObject root, string value) =>
        Find<TextBlock>(root).Any(text => text.IsVisible && text.Text == value);

    private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(parent, i)))
                yield return child;
    }

    private static void CapturePopup(Window window, Popup popup, string path)
    {
        var content = (FrameworkElement)window.Content;
        var child = popup.Child;
        var dpi = VisualTreeHelper.GetDpi(content);
        var at = child.PointToScreen(new Point()) - content.PointToScreen(new Point());
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(new VisualBrush(content), null, new Rect(content.RenderSize));
            context.DrawRectangle(new VisualBrush(child), null,
                new Rect(new Point(at.X / dpi.DpiScaleX, at.Y / dpi.DpiScaleY), child.RenderSize));
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        using var output = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
    }

    private static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        image.Render(content);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var output = File.Create(path);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }

    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 11, 26, 17, 20, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan duration) => now += duration;
    }
}
