using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>A named colour set. Keys are the theme slots without the "Brush" suffix (Bg, Surface, Accent...).</summary>
public sealed record AppTheme(string Name, IReadOnlyDictionary<string, string> Colors, bool IsCustom = false)
{
    public string Get(string slot) =>
        Colors.TryGetValue(slot, out string? value) ? value : ThemeManager.Midnight.Colors[slot];
}

/// <summary>
/// Built-in themes plus custom ones loaded from the "Themes" folder next to PlayerPo.exe (one .json per theme).
/// Applying a theme swaps the colour dictionary; everything uses DynamicResource, so the UI repaints live.
/// </summary>
public static class ThemeManager
{
    public static readonly string[] Slots =
    {
        "Bg", "Surface", "Card", "CardHover", "Input", "Border", "Text", "Muted",
        "Accent", "AccentHover", "AccentPressed", "AccentSoft", "ThumbPlaceholder", "Badge", "ScrollThumb",
    };

    public static readonly AppTheme Midnight = Make("Midnight",
        "#0F1115", "#16191F", "#1C2028", "#232833", "#1C2028", "#262B35", "#E8EAEE", "#8A919E",
        "#7C6CF2", "#8E80F5", "#6656E0", "#2A2550", "#14171D", "#B3000000", "#3A404C");

    private static readonly AppTheme[] BuiltIn =
    {
        Midnight,
        Make("OLED Black",
            "#000000", "#0A0A0A", "#121212", "#1C1C1C", "#121212", "#222222", "#F2F2F2", "#8C8C8C",
            "#2F80ED", "#4A93F0", "#1F6BD1", "#0E2440", "#0D0D0D", "#B3000000", "#333333"),
        Make("Ocean",
            "#0B1622", "#0F1E2E", "#142638", "#1A3047", "#142638", "#1F3550", "#E6F1FA", "#7F97AD",
            "#1FB6C9", "#3CC6D7", "#1597A8", "#0F3B45", "#0D1B29", "#B3000000", "#2A4560"),
        Make("Rose",
            "#140F12", "#1B1418", "#23191F", "#2D2028", "#23191F", "#33252D", "#F5E9EE", "#A38C97",
            "#E85D8A", "#EE7A9F", "#CF4775", "#4A2133", "#1A1216", "#B3000000", "#4A3540"),
        Make("Forest",
            "#0E1310", "#131A15", "#18221B", "#1F2B23", "#18221B", "#26332A", "#E7F0E9", "#8A9C8F",
            "#3FB27F", "#5BC495", "#2E9668", "#183A2A", "#121914", "#B3000000", "#34453A"),
        Make("Light",
            "#F5F6F8", "#FFFFFF", "#FFFFFF", "#EEF0F4", "#F0F2F5", "#E1E4EA", "#1B1E24", "#6B7280",
            "#6D5DF5", "#7F71F7", "#5847E0", "#E8E5FD", "#E9ECF1", "#B3000000", "#C5CAD3"),
    };

    public static string CustomFolder => Path.Combine(AppContext.BaseDirectory, "Themes");

    /// <summary>Built-in themes first, then any valid .json themes from the Themes folder.</summary>
    public static List<AppTheme> All()
    {
        var themes = new List<AppTheme>(BuiltIn);
        if (!Directory.Exists(CustomFolder)) return themes;

        foreach (string path in Directory.EnumerateFiles(CustomFolder, "*.json"))
        {
            try
            {
                var file = JsonSerializer.Deserialize<ThemeFile>(File.ReadAllText(path),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (file?.Colors is null) continue;

                var colors = file.Colors
                    .Where(kv => Slots.Contains(kv.Key, StringComparer.OrdinalIgnoreCase) && IsColor(kv.Value))
                    .ToDictionary(kv => Slots.First(s => s.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)), kv => kv.Value);
                string name = string.IsNullOrWhiteSpace(file.Name) ? Path.GetFileNameWithoutExtension(path) : file.Name.Trim();
                themes.RemoveAll(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                themes.Add(new AppTheme(name, colors, IsCustom: true));
            }
            catch
            {
                // Broken theme file: skip it.
            }
        }
        return themes;
    }

    public static AppTheme Find(string? name) =>
        All().FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Midnight;

    /// <summary>Swaps the app's colour dictionary for this theme.</summary>
    public static void Apply(AppTheme theme)
    {
        var dictionary = new ResourceDictionary();
        foreach (string slot in Slots)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.Get(slot)));
            brush.Freeze();
            dictionary[slot + "Brush"] = brush;
        }

        var merged = Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = dictionary; // [0] is the colour dictionary, [1] the styles
        else merged.Add(dictionary);
    }

    /// <summary>Creates the Themes folder with an example file people can copy and edit.</summary>
    public static void EnsureCustomFolder()
    {
        Directory.CreateDirectory(CustomFolder);
        string example = Path.Combine(CustomFolder, "example-theme.json.txt");
        if (File.Exists(example)) return;

        var sample = new ThemeFile
        {
            Name = "My theme",
            Colors = Slots.ToDictionary(s => s, s => Midnight.Colors[s]),
        };
        File.WriteAllText(example,
            "// Copy this file, rename it to something.json, change the colours (#RRGGBB or #AARRGGBB),\n" +
            "// then reopen Themes in Player Po. Missing colours fall back to Midnight.\n" +
            JsonSerializer.Serialize(sample, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsColor(string value)
    {
        try
        {
            ColorConverter.ConvertFromString(value);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static AppTheme Make(string name, params string[] colors)
    {
        var map = new Dictionary<string, string>();
        for (int i = 0; i < Slots.Length; i++) map[Slots[i]] = colors[i];
        return new AppTheme(name, map);
    }

    private sealed class ThemeFile
    {
        public string? Name { get; set; }
        public Dictionary<string, string>? Colors { get; set; }
    }
}
