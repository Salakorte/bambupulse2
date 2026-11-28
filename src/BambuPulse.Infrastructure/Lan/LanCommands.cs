using System.Globalization;
using System.Text.Json;
using BambuPulse.Core;

namespace BambuPulse.Infrastructure.Lan;

public enum PrinterAction { Pause, Resume, Stop, LightOn, LightOff, Speed }
public enum CommandResult { Acknowledged, Observed, Rejected, TimedOut, Unavailable }
public enum LanStatus { Disconnected, Connecting, WaitingForData, Online, Stale, Reconnecting, IdentityChanged, AccessDenied, Error }

public static class LanCommands
{
    public static bool IsAvailable(PrinterSnapshot snapshot, PrinterAction action, int speed = 0) => action switch
    {
        PrinterAction.Pause => snapshot.State == PrintState.Printing,
        PrinterAction.Resume => snapshot.State == PrintState.Paused,
        PrinterAction.Stop => snapshot.JobActive,
        PrinterAction.LightOn => snapshot.LightOn == false,
        PrinterAction.LightOff => snapshot.LightOn == true,
        PrinterAction.Speed => snapshot.State is PrintState.Printing or PrintState.Paused &&
                               snapshot.Speed.HasValue && speed is >= 1 and <= 4 && snapshot.Speed != speed,
        _ => false
    };

    internal static (string Section, string Name, string Payload) Encode(PrinterAction action, int speed, string sequence)
    {
        var name = action switch
        {
            PrinterAction.Pause => "pause",
            PrinterAction.Resume => "resume",
            PrinterAction.Stop => "stop",
            PrinterAction.Speed => "print_speed",
            PrinterAction.LightOn or PrinterAction.LightOff => "ledctrl",
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        const string chamber = "chamber_light";
        if (action is PrinterAction.LightOn or PrinterAction.LightOff)
            return ("system", name, JsonSerializer.Serialize(new { system = new
            {
                sequence_id = sequence, command = name, led_node = chamber, led_mode = action == PrinterAction.LightOn ? "on" : "off",
                led_on_time = 500, led_off_time = 500, loop_times = 0, interval_time = 0
            } }));

        var param = action == PrinterAction.Speed ? speed.ToString(CultureInfo.InvariantCulture) : "";
        return ("print", name, JsonSerializer.Serialize(new { print = new { sequence_id = sequence, command = name, param } }));
    }

    internal static bool Observed(PrinterSnapshot next, PrinterSnapshot previous, PrinterAction action, int speed)
    {
        var sameJob = (previous.JobId, next.JobId) switch
        {
            ({ } previousId, { } nextId) => previousId == nextId,
            _ => string.Equals(previous.Job, next.Job, StringComparison.Ordinal)
        };
        return action switch
        {
            PrinterAction.Pause => sameJob && next.State == PrintState.Paused,
            PrinterAction.Resume => sameJob && next.State == PrintState.Printing,
            PrinterAction.Stop => (sameJob || next.State == PrintState.Idle) &&
                                  next.State is PrintState.Idle or PrintState.Failed,
            PrinterAction.Speed => sameJob && next.Speed == speed,
            PrinterAction.LightOn => next.LightOn == true,
            PrinterAction.LightOff => next.LightOn == false,
            _ => false
        };
    }
}
