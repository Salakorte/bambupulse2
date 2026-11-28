namespace BambuPulse.Core;

public sealed class DemoTelemetry(TimeProvider clock) : IPrinterTelemetryService
{
    private readonly DateTimeOffset started = clock.GetUtcNow();
    private static readonly Temperature Unavailable = new(null, null);

    private static readonly IReadOnlyList<FilamentSlot> LabSlots = Array.AsReadOnly<FilamentSlot>(
    [
        new(1, "PLA Matte", "#8ADCB2", 72, true),
        new(2, "PLA Basic", "#E7DFCE", 48),
        new(3, "PETG HF", "#8190C4", 91),
        new(4, "", "#000000", null, Present: false)
    ]);

    private static readonly IReadOnlyList<FilamentSlot> IdleSlots =
        Array.AsReadOnly(LabSlots.Select(slot => slot with { Active = false }).ToArray());

    public IReadOnlyList<PrinterSnapshot> GetSnapshot()
    {
        var now = clock.GetUtcNow();
        var elapsed = now - started;
        var layer = Math.Clamp(128 + (int)(elapsed.TotalSeconds * 58 / 1860), 128, 185);
        var remaining = TimeSpan.FromSeconds(Math.Max(0, 1860 - elapsed.TotalSeconds));
        var active = remaining > TimeSpan.Zero;
        var trend = Enumerable.Range(0, 61)
            .Select(i => Sample(now.AddSeconds((i - 60) * 15)))
            .ToArray();
        var latest = trend[^1];
        return
        [
            new("demo-p1s", "Studio P1S", "P1S", active ? PrintState.Printing : PrintState.Idle,
                active ? "Gridfinity · 4×3" : null, active ? layer * 100 / 186 : null,
                active ? layer : null, active ? 186 : null, active ? remaining : null,
                new(latest.Nozzle, active ? 220 : 0), new(latest.Bed, active ? 60 : 0),
                Unavailable, active ? LabSlots : IdleSlots, trend),
            new("demo-a1", "Bench A1", "A1", PrintState.Idle, null, null, null, null, null,
                new(27, null), new(24, null), Unavailable, [], []),
            new("demo-x1", "Workshop X1C", "X1 Carbon", PrintState.Offline, null, null, null, null, null,
                Unavailable, Unavailable, Unavailable, [], [])
        ];
    }

    private TemperatureSample Sample(DateTimeOffset time)
    {
        var seconds = (time - started).TotalSeconds;
        var warmup = Math.Clamp((seconds + 740) / 380, 0, 1);
        var cooldown = Math.Clamp((seconds - 1860) / 600, 0, 1);
        var nozzle = 24 + (195 + 2.4 * Math.Sin(seconds / 20) + 1.2 * Math.Sin(seconds / 8)) * warmup * (1 - cooldown);
        var bed = 24 + (36 + 0.8 * Math.Sin(seconds / 31)) * warmup * (1 - cooldown);
        return new(time, nozzle, bed);
    }
}
