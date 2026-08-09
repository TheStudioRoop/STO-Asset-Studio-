using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace STOAzerothStudio;

public enum StudioTheme
{
    Federation,
    Kdf,
    Romulan
}

public static class StudioThemeManager
{
    private static readonly IReadOnlyDictionary<string, string> FederationPalette =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BgBrush"] = "#050506",
            ["PanelBrush"] = "#0B0C10",
            ["PanelAltBrush"] = "#171922",
            ["ViewportBrush"] = "#010204",
            ["BorderBrush"] = "#6B7088",
            ["TextBrush"] = "#F3F0E8",
            ["MutedBrush"] = "#B8B4C7",
            ["LcarsGoldBrush"] = "#CCAA66",
            ["LcarsAmberBrush"] = "#CC9966",
            ["LcarsOrangeBrush"] = "#CC6633",
            ["LcarsBurntOrangeBrush"] = "#994422",
            ["LcarsPeachBrush"] = "#CC7766",
            ["LcarsTanBrush"] = "#CCB080",
            ["LcarsPurpleBrush"] = "#9999CC",
            ["LcarsLavenderBrush"] = "#B8A8CC",
            ["LcarsBlueBrush"] = "#6688AA",
            ["LcarsRedBrush"] = "#AA4455",
            ["AccentBrush"] = "#CC7744",
            ["SelectionBrush"] = "#665A88",
            ["ListHoverBrush"] = "#29263A",
            ["TreeHoverBrush"] = "#333047",
            ["HeaderTextBrush"] = "#08080A",
            ["ControlForegroundBrush"] = "#08080A",
            ["ControlBorderBrush"] = "#9999CC",
            ["ConsoleGridBrush"] = "#00000000"
        };

    private static readonly IReadOnlyDictionary<string, string> KdfPalette =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BgBrush"] = "#020000",
            ["PanelBrush"] = "#F20A0202",
            ["PanelAltBrush"] = "#F5160302",
            ["ViewportBrush"] = "#010000",
            ["BorderBrush"] = "#64160A",
            ["TextBrush"] = "#FFE5B5",
            ["MutedBrush"] = "#C97A45",
            ["LcarsGoldBrush"] = "#A64A0F",
            ["LcarsAmberBrush"] = "#713007",
            ["LcarsOrangeBrush"] = "#B5260C",
            ["LcarsBurntOrangeBrush"] = "#5D0C07",
            ["LcarsPeachBrush"] = "#C94818",
            ["LcarsTanBrush"] = "#6B2A0F",
            ["LcarsPurpleBrush"] = "#8A160B",
            ["LcarsLavenderBrush"] = "#B4250F",
            ["LcarsBlueBrush"] = "#C75016",
            ["LcarsRedBrush"] = "#DB2A12",
            ["AccentBrush"] = "#FF5A17",
            ["SelectionBrush"] = "#651008",
            ["ListHoverBrush"] = "#2A0703",
            ["TreeHoverBrush"] = "#370904",
            ["HeaderTextBrush"] = "#FFD08A",
            ["ControlForegroundBrush"] = "#FFE0A0",
            ["ControlBorderBrush"] = "#E44414",
            ["ConsoleGridBrush"] = "#6E1609"
        };

    private static readonly IReadOnlyDictionary<string, string> RomulanPalette =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BgBrush"] = "#000706",
            ["PanelBrush"] = "#F2041513",
            ["PanelAltBrush"] = "#F50A2420",
            ["ViewportBrush"] = "#000504",
            ["BorderBrush"] = "#0B514A",
            ["TextBrush"] = "#DFFFF5",
            ["MutedBrush"] = "#82CDBD",
            ["LcarsGoldBrush"] = "#52B89A",
            ["LcarsAmberBrush"] = "#1C7767",
            ["LcarsOrangeBrush"] = "#007E78",
            ["LcarsBurntOrangeBrush"] = "#174A46",
            ["LcarsPeachBrush"] = "#D34A8A",
            ["LcarsTanBrush"] = "#2D8F7A",
            ["LcarsPurpleBrush"] = "#8D2E69",
            ["LcarsLavenderBrush"] = "#C34F8C",
            ["LcarsBlueBrush"] = "#00A9A7",
            ["LcarsRedBrush"] = "#E04C8A",
            ["AccentBrush"] = "#00E7CF",
            ["SelectionBrush"] = "#174F49",
            ["ListHoverBrush"] = "#092E2A",
            ["TreeHoverBrush"] = "#0B3B36",
            ["HeaderTextBrush"] = "#E6FFF7",
            ["ControlForegroundBrush"] = "#E6FFF7",
            ["ControlBorderBrush"] = "#00C9B8",
            ["ConsoleGridBrush"] = "#0D625A"
        };

    public static StudioTheme Current { get; private set; } = StudioTheme.Federation;

    public static void Apply(StudioTheme theme, bool persist = true)
    {
        IReadOnlyDictionary<string, string> palette = theme switch
        {
            StudioTheme.Kdf => KdfPalette,
            StudioTheme.Romulan => RomulanPalette,
            _ => FederationPalette
        };

        foreach ((string key, string value) in palette)
        {
            SetBrushColor(key, (Color)ColorConverter.ConvertFromString(value));
        }

        bool isConsoleTheme = theme != StudioTheme.Federation;
        SetResourceValue("UiFontFamily", new FontFamily(
            isConsoleTheme ? "Bahnschrift SemiCondensed" : "Segoe UI"));
        SetResourceValue("ControlCornerRadius", isConsoleTheme
            ? new CornerRadius(1)
            : new CornerRadius(22, 8, 8, 22));
        SetResourceValue("PanelCornerRadius", isConsoleTheme
            ? new CornerRadius(1)
            : new CornerRadius(16));
        SetResourceValue("ScrollCornerRadius", isConsoleTheme
            ? new CornerRadius(1)
            : new CornerRadius(8));
        SetResourceValue("ControlBorderThickness", isConsoleTheme
            ? new Thickness(1.5)
            : new Thickness(0));

        Current = theme;
        if (persist)
            StudioThemeSettingsStore.Save(theme);
    }

    private static void SetBrushColor(string key, Color color)
    {
        ResourceDictionary resources = Application.Current.Resources;
        foreach (ResourceDictionary dictionary in resources.MergedDictionaries.Reverse())
        {
            if (dictionary[key] is not SolidColorBrush brush)
                continue;

            if (brush.IsFrozen)
            {
                var replacement = brush.CloneCurrentValue();
                replacement.Color = color;
                dictionary[key] = replacement;
            }
            else
            {
                brush.Color = color;
            }

            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static void SetResourceValue(string key, object value)
    {
        ResourceDictionary resources = Application.Current.Resources;
        foreach (ResourceDictionary dictionary in resources.MergedDictionaries.Reverse())
        {
            if (!dictionary.Contains(key))
                continue;

            dictionary[key] = value;
            return;
        }

        resources[key] = value;
    }
}

public static class StudioThemeSettingsStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STOAzerothStudio",
        "ui-theme.json");

    public static StudioTheme Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return StudioTheme.Federation;

            string json = File.ReadAllText(SettingsPath);
            ThemeSettings? settings = JsonSerializer.Deserialize<ThemeSettings>(json);
            return Enum.TryParse(settings?.Theme, true, out StudioTheme theme)
                ? theme
                : StudioTheme.Federation;
        }
        catch
        {
            return StudioTheme.Federation;
        }
    }

    public static void Save(StudioTheme theme)
    {
        try
        {
            string? directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            string json = JsonSerializer.Serialize(
                new ThemeSettings(theme.ToString()),
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Theme persistence should never prevent Studio from running.
        }
    }

    private sealed record ThemeSettings(string Theme);
}
