namespace BambuPulse.Core;

public enum PrintState { Offline, Idle, Printing, Preparing, Paused, Finished, Failed, Unknown }

public sealed record Temperature(double? Actual, double? Target);

public sealed record FilamentSlot(int Number, string Material, string Color, int? Remaining, bool Active = false,
    bool? Present = null, int Unit = 0);

public sealed record TemperatureSample(DateTimeOffset Time, double? Nozzle, double? Bed);

public sealed record PrinterSnapshot(
    string Id, string Name, string Model, PrintState State, string? Job, int? Progress,
    int? Layer, int? TotalLayers, TimeSpan? Remaining, Temperature Nozzle, Temperature Bed,
    Temperature Chamber, IReadOnlyList<FilamentSlot> Slots, IReadOnlyList<TemperatureSample> Trend,
    string? JobId = null, bool? LightOn = null, int? Speed = null, bool? AuthorizationRequired = null)
{
    public bool JobActive => State is PrintState.Preparing or PrintState.Printing or PrintState.Paused;
}

public interface IPrinterTelemetryService
{
    IReadOnlyList<PrinterSnapshot> GetSnapshot();
}
