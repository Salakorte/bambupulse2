using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using BambuPulse.App.ViewModels;
using static BambuPulse.App.Controls.UserMessages;

namespace BambuPulse.App.Widgets;

public partial class WidgetWindow : Window
{
    private readonly ShellViewModel model;

    internal WidgetWindow(ShellViewModel model, WidgetPreferences preferences)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        Title = $"BambuPulse · {T("Widgets")}";
        Topmost = preferences.Topmost;
        ShowInTaskbar = preferences.InTaskbar;
        Opacity = preferences.Opacity;
        MinimizeWidget.Visibility = Show(preferences.InTaskbar);
        StandardDetails.Visibility = Show(preferences.Mode is WidgetMode.Standard or WidgetMode.Expanded);
        ExpandedDetails.Visibility = Show(preferences.Mode == WidgetMode.Expanded);
        SinglePrinter.Visibility = Show(preferences.Mode != WidgetMode.Fleet);
        PrinterFleet.Visibility = Show(preferences.Mode == WidgetMode.Fleet);
        Width = Math.Clamp(preferences.Width ?? 334, 270, 1200);
        Height = Math.Clamp(preferences.Height ?? (preferences.Mode switch
        {
            WidgetMode.Compact => 184,
            WidgetMode.Standard => 276,
            WidgetMode.Fleet => 310,
            _ => 448
        }), MinHeight, 950);
        if (preferences.Left is double x && preferences.Top is double y)
        {
            Left = x;
            Top = y;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Loaded += (_, _) => RecoverPosition();
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void RecoverPosition()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromHandle(handle);
        var work = screen.WorkingArea;
        var device = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var available = new Rect(device.Transform(new Point(work.Left, work.Top)),
            device.Transform(new Point(work.Right, work.Bottom)));
        var x = Math.Clamp(Left, available.Left, Math.Max(available.Left, available.Right - ActualWidth));
        var y = Math.Clamp(Top, available.Top, Math.Max(available.Top, available.Bottom - ActualHeight));
        Left = x;
        Top = y;
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void OpenCamera(object sender, RoutedEventArgs e)
    {
        var main = Application.Current.MainWindow;
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
        model.Navigate.Execute("Camera");
    }
}
