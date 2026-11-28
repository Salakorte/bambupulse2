using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace BambuPulse.App;

public sealed class Appearance : IDisposable
{
    private ThemeMode currentTheme;
    private string? currentLanguage;
    private string accent = AccentColor.Default;
    private readonly ResourceDictionary resources = Application.Current.Resources;

    public Appearance() => SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;

    public void Apply(ThemeMode theme, string language, string color)
    {
        AccentColor.TryNormalize(color, out var next);
        var paletteChanged = currentLanguage is null || currentTheme != theme || accent != next;
        currentTheme = theme;
        accent = next;
        if (currentLanguage != language)
        {
            currentLanguage = language;
            var culture = CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "es-ES");
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            foreach (var (key, pair) in Copy.Strings)
                resources[key] = language == "en" ? pair.En : pair.Es;
        }
        if (paletteChanged) UpdatePalette();
    }

    private void UpdatePalette()
    {
        var light = currentTheme == ThemeMode.Light || currentTheme == ThemeMode.System &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0) is 1;

        foreach (var (key, dark, bright) in Palette)
            SetBrush(key, AccentColor.Parse(light ? bright : dark));

        var raw = AccentColor.Parse(accent);
        var canvas = ((SolidColorBrush)resources["Canvas"]).Color;
        var surface = ((SolidColorBrush)resources["Surface"]).Color;
        var hover = ((SolidColorBrush)resources["Hover"]).Color;
        var tint = AccentColor.Mix(surface, raw, light ? 0.15 : 0.18);
        var strong = AccentColor.Readable(raw, light, canvas, surface, hover, tint);
        SetBrush("Accent", strong);
        SetBrush("AccentSurface", tint);
        SetBrush("AccentEdge", AccentColor.Mix(surface, strong, light ? 0.34 : 0.46));
        SetBrush("AccentInk", AccentColor.Readable(light ? Colors.White : Colors.Black, !light, strong));
        SetBrush("AccentRaw", raw);
        SetBrush("JobSurface", AccentColor.Mix(surface, raw, light ? 0.06 : 0.10));
    }

    private void SetBrush(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        resources[key] = brush;
    }

    private void OnSystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (currentTheme == ThemeMode.System)
            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (currentTheme == ThemeMode.System) UpdatePalette();
            });
    }

    public void Dispose() => SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;

    private static readonly (string Key, string Dark, string Light)[] Palette =
    [
        ("Canvas", "#101113", "#F2F3F5"), ("Rail", "#151618", "#E9EBEF"),
        ("Surface", "#191B1E", "#FFFFFF"), ("Inset", "#121416", "#F5F6F8"),
        ("Hover", "#24272C", "#E7EAF0"), ("Line", "#30343A", "#D6DBE3"),
        ("Ink", "#F3F4F6", "#181D25"), ("Muted", "#A7AFBB", "#525D6E"),
        ("Warm", "#F5B487", "#8C421E"), ("Cool", "#8CBDF4", "#255C9A"),
        ("StatusGood", "#80DAB1", "#156746"),
        ("DangerSurface", "#48252B", "#FBE1E6"), ("DangerInk", "#FFC1C9", "#9C2338")
    ];
}
