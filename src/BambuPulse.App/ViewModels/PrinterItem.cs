using System.ComponentModel;
using BambuPulse.Core;

namespace BambuPulse.App.ViewModels;

public sealed class PrinterItem : INotifyPropertyChanged
{
    private readonly TimeProvider clock;
    private string language;

    public PrinterItem(PrinterSnapshot snapshot, string language, TimeProvider clock)
    {
        this.clock = clock;
        this.language = language;
        Snapshot = snapshot;
        Temperatures = BuildTemperatures();
        Slots = BuildSlots();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public PrinterSnapshot Snapshot { get; private set; }
    public string Id => Snapshot.Id;
    public string Name => Snapshot.Name;
    public string Model => string.IsNullOrEmpty(Snapshot.Model) ? T("UnknownModel") : Snapshot.Model;
    public bool Online => Snapshot.State != PrintState.Offline;
    public bool Printing => Snapshot.State == PrintState.Printing;
    public string Status => T(Snapshot.State.ToString());
    public string Job => Snapshot.Job ?? T("NoJob");
    public double Progress => Snapshot.Progress ?? 0;
    public double BuildFraction => Snapshot.Layer is int layer && Snapshot.TotalLayers is > 0 and int total
        ? (double)layer / total
        : Progress / 100;
    public string ProgressText => Snapshot.Progress is int value ? $"{value}%" : "—";
    public string Layer => Snapshot.Layer is int layer && Snapshot.TotalLayers is int total ? $"{layer} / {total}" : "—";
    public string Remaining => Snapshot.Remaining is TimeSpan time
        ? (time.TotalHours >= 1
            ? string.Format(T("Hours"), (int)time.TotalHours, time.Minutes)
            : string.Format(T("Minutes"), Math.Ceiling(time.TotalMinutes)))
        : "—";
    public string Finish => Snapshot.Remaining is TimeSpan time
        ? clock.GetLocalNow().Add(time).ToString("t") : "—";
    public string SlotCount => $"{Snapshot.Slots.Count(x => x.Material.Length > 0)} / {Snapshot.Slots.Count}";
    public SlotItem? ActiveSlot => Slots.FirstOrDefault(slot => slot.Active);
    public IReadOnlyList<TemperatureItem> Temperatures { get; private set; }
    public IReadOnlyList<SlotItem> Slots { get; private set; }

    public void Update(PrinterSnapshot next, string nextLanguage)
    {
        if (next == Snapshot && nextLanguage == language) return;
        var slotsChanged = nextLanguage != language || !Snapshot.Slots.SequenceEqual(next.Slots);
        Snapshot = next;
        language = nextLanguage;
        Temperatures = BuildTemperatures();
        if (slotsChanged) Slots = BuildSlots();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private TemperatureItem[] BuildTemperatures() => new[]
    {
        new TemperatureItem(T("Nozzle"), Snapshot.Nozzle, "Warm", T("Target")),
        new TemperatureItem(T("Bed"), Snapshot.Bed, "Cool", T("Target"))
    };

    private SlotItem[] BuildSlots() => Snapshot.Slots.Select(x =>
        new SlotItem(Snapshot.Slots.Any(slot => slot.Unit > 0) ? string.Format(T("SlotUnit"), x.Unit + 1, x.Number) : string.Format(T("Slot"), x.Number),
            x.Material.Length > 0 ? x.Material : T(x.Present == false ? "Empty" : "SlotUnknown"),
            x.Material.Length > 0 ? x.Color : "Transparent", x.Remaining is int amount ? $"{amount}%" : "—", x.Active)
    ).ToArray();

    private string T(string key) => Copy.Get(key, language);
}

public sealed record SlotItem(string Label, string Material, string Color, string Remaining, bool Active);

public sealed record TemperatureItem(string Name, Temperature Temperature, string BrushKey, string Format)
{
    public string Actual => Display(Temperature.Actual);
    public string Target => string.Format(Format, Display(Temperature.Target));

    private static string Display(double? value) => value is double degrees ? $"{degrees:0} °C" : "—";
}
