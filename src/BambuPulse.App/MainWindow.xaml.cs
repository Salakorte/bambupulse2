using System.Windows;
using System.Windows.Threading;
using BambuPulse.App.ViewModels;

namespace BambuPulse.App;

public partial class MainWindow : Window
{
    public MainWindow(ShellViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        var demoTicks = 0;
        timer.Tick += (_, _) =>
        {
            if ((IsVisible || model.Widgets?.IsOpen == true) && (model.IsLan || ++demoTicks % 5 == 0))
                model.Refresh();
        };
        Loaded += (_, _) => timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void CloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void MaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
}