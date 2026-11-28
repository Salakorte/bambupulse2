using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace BambuPulse.App;

public enum ThemeMode { Dark, Light, System }

public sealed record Preferences(ThemeMode Theme = ThemeMode.Dark, string Language = "es", bool ResumeLan = true, string Accent = AccentColor.Default, bool ForcePrintMotion = false);

public sealed class PreferencesStore(ILogger<PreferencesStore> log, string? directory = null)
{
    private readonly string pathToPreferences = Path.Combine(directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BambuPulse"), "preferences.json");

    public Preferences Load()
    {
        try
        {
            if (File.Exists(pathToPreferences))
                return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(pathToPreferences)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogWarning("Could not read BambuPulse preferences ({ErrorType})", e.GetType().Name);
        }
        return new();
    }

    public bool Save(Preferences preferences)
    {
        var temp = pathToPreferences + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(pathToPreferences)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(preferences));
            File.Move(temp, pathToPreferences, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Could not write BambuPulse preferences ({ErrorType})", e.GetType().Name);
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogDebug("Could not clean up the temporary preferences file");
            }
        }
    }
}
