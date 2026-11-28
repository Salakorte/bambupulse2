using System.Globalization;
using System.Windows.Media;

namespace BambuPulse.App;

internal static class AccentColor
{
    internal const string Default = "#69D9AF";

    internal static bool TryNormalize(string? input, out string value)
    {
        var hex = input?.Trim() ?? "";
        if (hex.StartsWith('#')) hex = hex[1..];
        var valid = hex.Length == 6 && hex.All(Uri.IsHexDigit);
        value = valid ? "#" + hex.ToUpperInvariant() : Default;
        return valid;
    }

    internal static Color Parse(string hex) => Color.FromRgb(
        byte.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        byte.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    internal static Color Mix(Color first, Color second, double fraction) => Color.FromRgb(
        MixChannel(first.R, second.R, fraction), MixChannel(first.G, second.G, fraction),
        MixChannel(first.B, second.B, fraction));

    internal static Color Readable(Color source, bool light, params Color[] backgrounds)
    {
        var end = light ? Colors.Black : Colors.White;
        for (var step = 0; step <= 32; step++)
        {
            var candidate = Mix(source, end, step / 32d);
            if (backgrounds.All(background => Contrast(candidate, background) >= 4.6)) return candidate;
        }
        return end;
    }

    private static byte MixChannel(byte first, byte second, double fraction) =>
        (byte)Math.Round(first + (second - first) * fraction);

    private static double Contrast(Color first, Color second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(Color color) =>
        0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

    private static double Linear(byte channel)
    {
        var value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
