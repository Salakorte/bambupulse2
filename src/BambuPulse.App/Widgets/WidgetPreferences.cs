using System.IO;
using System.Text.Json;

namespace BambuPulse.App.Widgets;

internal enum WidgetMode { Compact, Standard, Expanded, Fleet }

internal sealed record WidgetPreferences(WidgetMode Mode = WidgetMode.Compact, bool Topmost = true, bool InTaskbar = false,
    double Opacity = 1, double? Left = null, double? Top = null, double? Width = null, double? Height = null, bool Open = false)
{
    internal static WidgetPreferences Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<WidgetPreferences>(File.ReadAllText(path));
                if (settings is not null && Enum.IsDefined(settings.Mode) && settings.Opacity is >= 0.65 and <= 1)
                    return settings;
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
