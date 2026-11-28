using System.ComponentModel;
using System.Windows.Input;
using BambuPulse.Core;
using BambuPulse.App.Widgets;
using BambuPulse.Infrastructure.Lan;

namespace BambuPulse.App.ViewModels;

public sealed class ShellViewModel : INotifyPropertyChanged
{
    private readonly IPrinterTelemetryService telemetry;
    private readonly TimeProvider clock;
    private readonly Appearance appearance;
    private readonly PreferencesStore store;
    private Preferences preferences;
    private string selectedId = "";
    private string page = "Dashboard";
    private int range = 15;
    private bool lanMode;

    public ShellViewModel(IPrinterTelemetryService telemetry, TimeProvider clock, Appearance appearance, PreferencesStore store, LocalWorkspace? workspace = null, WidgetManager? widgets = null)
    {
        this.telemetry = telemetry;
        this.clock = clock;
        this.appearance = appearance;
        this.store = store;
        Workspace = workspace;
        Widgets = widgets;
        var stored = store.Load();
        AccentColor.TryNormalize(stored.Accent, out var accent);
        preferences = new(Enum.IsDefined(stored.Theme) ? stored.Theme : ThemeMode.Dark,
            stored.Language == "en" ? "en" : "es", stored.ResumeLan, accent, stored.ForcePrintMotion);
        lanMode = stored.ResumeLan && workspace?.Restore() == true;
        Refresh();

        appearance.Apply(preferences.Theme, preferences.Language, preferences.Accent);
        Navigate = new ActionCommand(value =>
        {
            page = value;
            Changed();
        });
        SelectPrinter = new ActionCommand(value =>
        {
            selectedId = value;
            page = "Dashboard";
            Changed();
        });
        SetRange = new ActionCommand(value =>
        {
            range = value == "5" ? 5 : 15;
            Changed();
        });
        SetTheme = new ActionCommand(value => Apply(preferences with { Theme = Enum.Parse<ThemeMode>(value) }));
        SetAccent = new ActionCommand(value =>
        {
            if (AccentColor.TryNormalize(value, out var next) && next != preferences.Accent)
                Apply(preferences with { Accent = next });
        });
        SetPrintMotion = new ActionCommand(value => Apply(preferences with { ForcePrintMotion = value == "on" }));
        SetLanguage = new ActionCommand(value => Apply(preferences with { Language = value }));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand Navigate { get; }
    public ICommand SelectPrinter { get; }
    public ICommand SetRange { get; }
    public ICommand SetTheme { get; }
    public ICommand SetAccent { get; }
    public string Accent => preferences.Accent;
    public ICommand SetPrintMotion { get; }
    public bool ForcePrintMotion => preferences.ForcePrintMotion;
    public bool UseSystemMotion => !ForcePrintMotion;
    public ICommand SetLanguage { get; }
    public LocalWorkspace? Workspace { get; }
    public WidgetManager? Widgets { get; }
    public bool HasWorkspace => Workspace is not null;
    public bool ShowActiveSlot => IsLan && Current?.ActiveSlot is not null;
    public bool AnimatePrint => Current?.Printing == true && (!IsLan || Workspace?.Lan.Status == LanStatus.Online);
    public bool HasDemoPreview => !IsLan && Current?.Printing == true;
    public bool ShowConnectionLabel => IsLan || Workspace?.ProfileError == true;
    public bool IsLan => lanMode;
    public string ModeLabel => T(lanMode ? "LanMode" : "Demo");
    public string ConnectionLabel => Workspace?.ProfileError == true && !lanMode
        ? T("LanProfileError") : T("Lan" + (Workspace?.Lan.Status ?? LanStatus.Disconnected));
    public bool IsCamera => page == "Camera";
    public bool IsInventory => page == "Inventory";
    public bool IsHistory => page == "History";
    public bool IsWidgets => page == "Widgets";
    public bool IsDashboard => page == "Dashboard";
    public bool IsPrinters => page == "Printers";
    public bool IsSettings => page == "Settings";
    public bool IsDark => preferences.Theme == ThemeMode.Dark;
    public bool IsLight => preferences.Theme == ThemeMode.Light;
    public bool IsSystem => preferences.Theme == ThemeMode.System;
    public bool IsSpanish => preferences.Language == "es";
    public bool IsEnglish => preferences.Language == "en";
    public bool Range5 => range == 5;
    public bool Range15 => range == 15;
    public bool SaveFailed { get; private set; }
    public string PageTitle => T(page);
    public bool HasOnlinePrinters => Printers.Any(x => x.Online);
    public string FleetCount => string.Format(T("OnlineCount"), Printers.Count(x => x.Online), Printers.Count);
    public IReadOnlyList<PrinterItem> Printers { get; private set; } = [];
    public PrinterItem? Current => Printers.FirstOrDefault(x => x.Id == selectedId);
    public bool HasTrend => Current?.Snapshot.Trend.Count > 1;
    public bool HasAms => Current?.Slots.Count > 0;
    public int ChartMinutes => range;

    public void Refresh()
    {
        var snapshots = lanMode && Workspace is { } workspace ? workspace.Lan.GetSnapshot() : telemetry.GetSnapshot();
        var items = Printers.ToDictionary(x => x.Id);
        var next = snapshots.Select(snapshot =>
        {
            if (!items.TryGetValue(snapshot.Id, out var item))
                return new PrinterItem(snapshot, preferences.Language, clock);
            item.Update(snapshot, preferences.Language);
            return item;
        }).ToArray();

        if (!Printers.SequenceEqual(next)) Printers = next;
        if (!next.Any(x => x.Id == selectedId)) selectedId = next.FirstOrDefault()?.Id ?? "";
        Changed();
    }

    public void UseLan(bool enabled)
    {
        lanMode = enabled;
        preferences = preferences with { ResumeLan = enabled };
        SaveFailed = !store.Save(preferences);
        Refresh();
    }

    private string T(string key) => Copy.Get(key, preferences.Language);

    private void Apply(Preferences value)
    {
        preferences = value;
        appearance.Apply(value.Theme, value.Language, value.Accent);
        SaveFailed = !store.Save(value);
        Refresh();
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    private sealed class ActionCommand(Action<string> run) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => parameter is string;
        public void Execute(object? parameter)
        {
            if (parameter is string value) run(value);
        }
    }
}
