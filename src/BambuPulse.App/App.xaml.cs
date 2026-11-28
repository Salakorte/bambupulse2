using System.Windows;
using BambuPulse.App.ViewModels;
using BambuPulse.Core;
using BambuPulse.App.Widgets;
using BambuPulse.Infrastructure.Lan;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BambuPulse.App;

public partial class App : Application
{
    private ServiceProvider? services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var registrations = new ServiceCollection();
        registrations.AddLogging(builder => builder.AddDebug());
        registrations.AddSingleton(TimeProvider.System);
        registrations.AddSingleton<IPrinterTelemetryService, DemoTelemetry>();
        registrations.AddSingleton<Appearance>();
        registrations.AddSingleton<LanPrinterService>();
        registrations.AddSingleton<LocalWorkspace>();
        registrations.AddSingleton<PreferencesStore>();
        registrations.AddSingleton<ShellViewModel>();
        registrations.AddSingleton<WidgetManager>();
        registrations.AddSingleton<MainWindow>();
        services = registrations.BuildServiceProvider();
        MainWindow = services.GetRequiredService<MainWindow>();
        services.GetRequiredService<ILogger<App>>().LogInformation("Starting BambuPulse");
        var widgets = services.GetRequiredService<WidgetManager>();
        MainWindow.Closing += (_, _) => widgets.Dispose();
        MainWindow.Show();
        widgets.Attach(MainWindow, services.GetRequiredService<ShellViewModel>());
        if (e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase)) widgets.HideToTray();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        services?.Dispose();
        base.OnExit(e);
    }
}
