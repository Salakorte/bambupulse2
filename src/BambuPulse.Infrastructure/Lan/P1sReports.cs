using System.Globalization;
using System.Text.Json;
using BambuPulse.Core;

namespace BambuPulse.Infrastructure.Lan;

public sealed class P1sReports(PrinterEndpoint endpoint)
{
    private readonly Dictionary<(int Unit, int Tray), FilamentSlot> slots = [];
    private readonly Queue<TemperatureSample> samples = new();
    private PrinterSnapshot snapshot = Empty(endpoint);
    private int? activeTray;
    private DateTimeOffset lastSample;

    public static PrinterSnapshot Empty(PrinterEndpoint endpoint) =>
        new(endpoint.Serial, endpoint.Name, ModelFromSerial(endpoint.Serial), PrintState.Offline, null, null, null, null, null,
            new(null, null), new(null, null), new(null, null), [], []);

    private static string ModelFromSerial(string serial) => serial.Length >= 3 ? serial[..3].ToUpperInvariant() switch
    {
        "01P" => "P1S",
        "01S" => "P1P",
        "039" => "A1",
        "030" => "A1 mini",
        "00M" => "X1 Carbon",
        "00W" => "X1",
        "03W" => "X1E",
        "22E" => "P2S",
        _ => ""
    } : "";

    public PrinterSnapshot? Merge(JsonElement root, DateTimeOffset now)
    {
        if (Get(root, "print") is not { ValueKind: JsonValueKind.Object } print ||
            Text(print, "command") is { } command && command != "push_status")
            return null;

        var rawState = Text(print, "gcode_state");
        var state = rawState is null
            ? snapshot.State == PrintState.Offline ? PrintState.Unknown : snapshot.State
            : ReadState(rawState);
        var name = Text(print, "subtask_name") ?? Text(print, "gcode_file");
        var id = Nonzero(Text(print, "subtask_id")) ?? Nonzero(Text(print, "task_id"));
        var active = state is PrintState.Preparing or PrintState.Printing or PrintState.Paused;
        var newJob = active && (!snapshot.JobActive ||
            id is not null && snapshot.JobId is not null && id != snapshot.JobId ||
            id is null && snapshot.JobId is null && name is not null && snapshot.Job is not null && name != snapshot.Job);
        var jobRelevant = active || state is PrintState.Finished or PrintState.Failed;
        var minutes = Integer(print, "mc_remaining_time", 0, 7 * 24 * 60);
        var nozzle = ReadTemperature(print, "nozzle", snapshot.Nozzle);
        var bed = ReadTemperature(print, "bed", snapshot.Bed);
        ReadAms(print);
        if (now - lastSample >= TimeSpan.FromSeconds(15) &&
            (Number(print, "nozzle_temper") is not null || Number(print, "bed_temper") is not null))
        {
            samples.Enqueue(new(now, nozzle.Actual, bed.Actual));
            lastSample = now;
        }
        while (samples.TryPeek(out var first) && now - first.Time > TimeSpan.FromMinutes(15))
            samples.Dequeue();

        snapshot = snapshot with
        {
            State = state,
            Job = jobRelevant ? name ?? (newJob ? null : snapshot.Job) : null,
            JobId = jobRelevant ? id ?? (newJob ? null : snapshot.JobId) : null,
            Progress = jobRelevant ? Integer(print, "mc_percent", 0, 100) ?? (newJob ? null : snapshot.Progress) : null,
            Layer = jobRelevant ? Integer(print, "layer_num", 0, 100000) ?? (newJob ? null : snapshot.Layer) : null,
            TotalLayers = jobRelevant ? Integer(print, "total_layer_num", 1, 100000) ?? (newJob ? null : snapshot.TotalLayers) : null,
            Remaining = active ? minutes is { } m ? TimeSpan.FromMinutes(m) : newJob ? null : snapshot.Remaining : null,
            Nozzle = nozzle,
            Bed = bed,
            Chamber = ReadTemperature(print, "chamber", snapshot.Chamber),
            Slots = slots.OrderBy(x => x.Key).Select(x => x.Value with
            {
                Active = active && x.Value.Present != false && activeTray == x.Key.Unit * 4 + x.Key.Tray
            }).ToArray(),
            Trend = samples.ToArray(),
            LightOn = ReadLight(print) ?? snapshot.LightOn,
            Speed = Integer(print, "spd_lvl", 1, 4) ?? snapshot.Speed,
            AuthorizationRequired = ReadAuthorization(print) ?? snapshot.AuthorizationRequired
        };
        return snapshot;
    }

    private void ReadAms(JsonElement print)
    {
        var ams = Get(print, "ams");
        activeTray = Integer(ams, "tray_now", 0, 255) ?? Integer(print, "tray_now", 0, 255) ?? activeTray;
        var presentMask = ReadBits(ams, "tray_exist_bits");
        var unitMask = ReadBits(ams, "ams_exist_bits");

        if (Get(ams, "ams") is { ValueKind: JsonValueKind.Array } units)
        {
            foreach (var unit in units.EnumerateArray())
            {
                if (Integer(unit, "id", 0, 3) is not { } unitId ||
                    Get(unit, "tray") is not { ValueKind: JsonValueKind.Array } trays) continue;

                foreach (var tray in trays.EnumerateArray())
                {
                    if (Integer(tray, "id", 0, 3) is not { } trayId) continue;
                    var key = (unitId, trayId);
                    slots.TryGetValue(key, out var previous);
                    var material = Text(tray, "tray_type");
                    var present = presentMask is ulong bits
                        ? (bits & (1UL << (unitId * 4 + trayId))) != 0
                        : material is not null ? true : previous?.Present;
                    slots[key] = new(trayId + 1,
                        present == false ? "" : material ?? previous?.Material ?? "",
                        present == false ? "Transparent" : ParseColor(Text(tray, "tray_color")) ?? previous?.Color ?? "Transparent",
                        present == false ? null : Integer(tray, "remain", 0, 100) ??
                            (material is not null && material != previous?.Material ? null : previous?.Remaining),
                        Present: present, Unit: unitId);
                }
            }
        }

        foreach (var key in slots.Keys.ToArray())
        {
            if (unitMask is ulong connected && (connected & (1UL << key.Unit)) == 0)
                slots.Remove(key);
            else if (presentMask is ulong existing && (existing & (1UL << (key.Unit * 4 + key.Tray))) == 0)
                slots[key] = new(key.Tray + 1, "", "Transparent", null, Present: false, Unit: key.Unit);
        }
    }

    private static PrintState ReadState(string state) => state.ToUpperInvariant() switch
    {
        "RUNNING" or "PRINTING" => PrintState.Printing,
        "PAUSE" or "PAUSED" => PrintState.Paused,
        "PREPARE" or "SLICING" => PrintState.Preparing,
        "FINISH" or "FINISHED" => PrintState.Finished,
        "FAILED" => PrintState.Failed,
        "IDLE" => PrintState.Idle,
        "OFFLINE" => PrintState.Offline,
        _ => PrintState.Unknown
    };

    private static bool? ReadLight(JsonElement print)
    {
        if (Get(print, "lights_report") is not { ValueKind: JsonValueKind.Array } lights) return null;
        foreach (var light in lights.EnumerateArray())
        {
            if (Text(light, "node") != "chamber_light") continue;
            return Text(light, "mode") switch { "on" => true, "off" => false, _ => null };
        }

        return null;
    }

    private static bool? ReadAuthorization(JsonElement print) =>
        ReadBits(print, "fun") is ulong bits ? (bits & 0x20000000UL) != 0 : null;

    private static Temperature ReadTemperature(JsonElement print, string key, Temperature previous) =>
        new(Number(print, key + "_temper", -40, 400) ?? previous.Actual,
            Number(print, key + "_target_temper", 0, 400) ?? previous.Target);

    private static string? ParseColor(string? text) =>
        text is { Length: 6 or 8 } && text.All(Uri.IsHexDigit) ? "#" + text[..6] : null;
    private static string? Nonzero(string? value) => value is not null && value.Any(c => c != '0') ? value : null;
    internal static JsonElement Get(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var found) ? found : default;
    internal static string? Text(JsonElement value, string key)
    {
        var property = Get(value, key);
        var text = property.ValueKind switch
        {
            JsonValueKind.String => property.GetString()?.Trim(),
            JsonValueKind.Number => property.GetRawText(),
            _ => null
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static ulong? ReadBits(JsonElement element, string key)
    {
        var value = Get(element, key);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetUInt64(out var numeric)) return numeric;
        var text = Text(element, key);
        if (text?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true) text = text[2..];
        return ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits) ? bits : null;
    }

    private static double? Number(JsonElement value, string key, double min = -40, double max = 400) =>
        double.TryParse(Text(value, key), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) &&
            result >= min && result <= max ? result : null;

    private static int? Integer(JsonElement value, string key, int min, int max) =>
        int.TryParse(Text(value, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) &&
            result >= min && result <= max ? result : null;
}
