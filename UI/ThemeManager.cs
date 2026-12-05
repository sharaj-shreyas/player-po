using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>
/// A named look: colours (slots without the "Brush" suffix: Bg, Surface, Accent...), plus fonts and corner radius.
/// Fonts must be installed on Windows; a comma list falls back left to right.
/// </summary>
public sealed record AppTheme(string Name, IReadOnlyDictionary<string, string> Colors, bool IsCustom = false)
{
    public string UiFont { get; init; } = "Segoe UI";
    public string DisplayFont { get; init; } = "Segoe UI Semibold";
    /// <summary>Cards, panels, thumbnails.</summary>
    public double CardRadius { get; init; } = 10;
    /// <summary>Buttons, chips, inputs. Use a big number (e.g. 999) for full pills.</summary>
    public double ControlRadius { get; init; } = 8;
    /// <summary>One line shown in the theme picker.</summary>
    public string? Description { get; init; }

    /// <summary>A colour slot. Optional slots fall back to related ones, everything else to Midnight.</summary>
    public string Get(string slot)
    {
        if (Colors.TryGetValue(slot, out string? value)) return value;
        return slot switch
        {
            "OnAccent" => "#FFFFFF",
            "ChipChecked" => Get("AccentSoft"),
            "ChipCheckedText" => Get("Text"),
            "PillBg" => Get("Card"),
            "PillBorder" => Get("Border"),
            "PillText" => Get("Text"),
            _ => ThemeManager.Midnight.Colors.TryGetValue(slot, out string? fallback) ? fallback : "#FF00FF",
        };
    }
}

/// <summary>
/// Built-in themes plus custom ones loaded from the "Themes" folder next to PlayerPo.exe (one .json per theme).
/// Applying a theme swaps the resource dictionary; everything uses DynamicResource, so the UI repaints live.
/// </summary>
public static class ThemeManager
{
    public static readonly string[] Slots =
    {
        "Bg", "Surface", "Card", "CardHover", "Input", "Border", "Text", "Muted",
        "Accent", "AccentHover", "AccentPressed", "AccentSoft", "ThumbPlaceholder", "Badge", "ScrollThumb",
        "OnAccent",        // text on accent-filled buttons
        "ChipChecked",     // selected chip fill (filters, tabs, options)
        "ChipCheckedText", // text on a selected chip
        "PillBg",          // secondary buttons: fill (transparent = ghost outline)
        "PillBorder",      // secondary buttons: outline
        "PillText",        // secondary buttons: text
    };

    public static readonly AppTheme Midnight = Make("Midnight",
        "#0F1115", "#16191F", "#1C2028", "#232833", "#1C2028", "#262B35", "#E8EAEE", "#8A919E",
        "#7C6CF2", "#8E80F5", "#6656E0", "#2A2550", "#14171D", "#B3000000", "#3A404C", "#FFFFFF")
        with { Description = "The original Player Po dark" };

    private static readonly AppTheme[] BuiltIn =
    {
        Midnight,

        Make("OLED Black",
            "#000000", "#0A0A0A", "#121212", "#1C1C1C", "#121212", "#222222", "#F2F2F2", "#8C8C8C",
            "#2F80ED", "#4A93F0", "#1F6BD1", "#0E2440", "#0D0D0D", "#B3000000", "#333333", "#FFFFFF")
            with { Description = "True black for OLED screens" },

        Make("Ocean",
            "#0B1622", "#0F1E2E", "#142638", "#1A3047", "#142638", "#1F3550", "#E6F1FA", "#7F97AD",
            "#1FB6C9", "#3CC6D7", "#1597A8", "#0F3B45", "#0D1B29", "#B3000000", "#2A4560", "#FFFFFF"),

        Make("Rose",
            "#140F12", "#1B1418", "#23191F", "#2D2028", "#23191F", "#33252D", "#F5E9EE", "#A38C97",
            "#E85D8A", "#EE7A9F", "#CF4775", "#4A2133", "#1A1216", "#B3000000", "#4A3540", "#FFFFFF"),

        Make("Forest",
            "#0E1310", "#131A15", "#18221B", "#1F2B23", "#18221B", "#26332A", "#E7F0E9", "#8A9C8F",
            "#3FB27F", "#5BC495", "#2E9668", "#183A2A", "#121914", "#B3000000", "#34453A", "#FFFFFF"),

        Make("Light",
            "#F5F6F8", "#FFFFFF", "#FFFFFF", "#EEF0F4", "#F0F2F5", "#E1E4EA", "#1B1E24", "#6B7280",
            "#6D5DF5", "#7F71F7", "#5847E0", "#E8E5FD", "#E9ECF1", "#B3000000", "#C5CAD3", "#FFFFFF"),

        // ---- From the style references ----

        // Miranda: old-world broadsheet on warm parchment. Ink black does all the contrast work,
        // Ember Orange only on the small stamp-like badges. Serif everywhere, near-square corners.
        Make("Miranda",
            "#E2DEDB", // Bg: Parchment
            "#E2DEDB", // Surface: same stock, separated by ink hairlines
            "#CDC6BE", // Card: Bone Cream
            "#C3BBB2", // CardHover
            "#D7D1CB", // Input
            "#5A1D1D1B", // Border: Ink Black hairline
            "#1D1D1B", // Text: Ink Black
            "#69645F", // Muted: Charcoal
            "#1D1D1B", // Accent: filled ink actions
            "#000000", // AccentHover: Pure Black
            "#3A3936", // AccentPressed
            "#CDC6BE", // AccentSoft: selected chip / nav = Bone Cream
            "#CDC6BE", // ThumbPlaceholder
            "#C03F13", // Badge: Ember Orange stamp
            "#9C958E", // ScrollThumb
            "#E2DEDB") // OnAccent: parchment text on ink
            .WithColors(
                ("ChipChecked", "#1D1D1B"), ("ChipCheckedText", "#E2DEDB"),
                ("PillBg", "#00000000"), ("PillBorder", "#1D1D1B"), ("PillText", "#1D1D1B"))
            with
            {
                UiFont = "Georgia, Cambria, Times New Roman",
                DisplayFont = "Georgia, Cambria",
                CardRadius = 11.5,
                ControlRadius = 2.88,
                Description = "Broadsheet on warm parchment",
            },

        // Flying Papers: Saturday-morning riso poster. Dusk Violet stage, Lilac Shadow blocks,
        // Hi-Vis Yellow as the one loud action, cream text, 6px cards and full pill controls.
        Make("Flying Papers",
            "#8584BD", // Bg: Dusk Violet stage
            "#61609A", // Surface: Lilac Shadow
            "#61609A", // Card: Lilac Shadow block
            "#6D6CA8", // CardHover
            "#61609A", // Input
            "#66F9F5F2", // Border: Bone White hairline
            "#F9F5F2", // Text: Bone White (reverse text on violet)
            "#DCD9EE", // Muted
            "#F4ED36", // Accent: Hi-Vis Yellow
            "#F9CC73", // AccentHover: Buttery Yellow
            "#E2DA22", // AccentPressed
            "#4E4D86", // AccentSoft
            "#6F6EA9", // ThumbPlaceholder
            "#AC4F98", // Badge: Magenta Punch
            "#B5B4D8", // ScrollThumb
            "#000000") // OnAccent: black on yellow
            .WithColors(
                ("ChipChecked", "#F4ED36"), ("ChipCheckedText", "#000000"),
                ("PillBg", "#00000000"), ("PillBorder", "#F4ED36"), ("PillText", "#F4ED36"))
            with
            {
                UiFont = "Segoe UI",
                DisplayFont = "Bahnschrift, Segoe UI Black",
                CardRadius = 6,
                ControlRadius = 999,
                Description = "Riso cartoon poster on violet",
            },

        // Hungry Tiger: turmeric gold on a tandoor wall. Three-step brown surfaces, gold text and
        // actions, Chili Red only for badges, pills for every control.
        Make("Hungry Tiger",
            "#823513", // Bg: Ember Rust
            "#6B2E12", // Surface: Cardamom Brown
            "#402011", // Card: Dark Spice
            "#4E2815", // CardHover
            "#402011", // Input: Dark Spice
            "#9F531B", // Border: Saffron Glow
            "#FAAE33", // Text: Tiger Gold
            "#E3A35C", // Muted: softened gold
            "#FAAE33", // Accent: Tiger Gold
            "#FFC25A", // AccentHover
            "#E09A24", // AccentPressed
            "#5A2A12", // AccentSoft
            "#281006", // ThumbPlaceholder: Charred Clove
            "#D1255C", // Badge: Chili Red
            "#9F531B", // ScrollThumb: Saffron Glow
            "#281006") // OnAccent: Charred Clove on gold
            .WithColors(
                ("ChipChecked", "#FAAE33"), ("ChipCheckedText", "#281006"),
                ("PillBg", "#00000000"), ("PillBorder", "#FAAE33"), ("PillText", "#FAAE33"))
            with
            {
                UiFont = "Bahnschrift, Segoe UI",
                DisplayFont = "Bahnschrift, Segoe UI Black",
                CardRadius = 6,
                ControlRadius = 999,
                Description = "Turmeric gold on rust",
            },
    };

    public static string CustomFolder => Path.Combine(AppContext.BaseDirectory, "Themes");

    /// <summary>Built-in themes first, then any valid .json themes from the Themes folder.</summary>
    public static List<AppTheme> All()
    {
        var themes = new List<AppTheme>(BuiltIn);
        if (!Directory.Exists(CustomFolder)) return themes;

        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        foreach (string path in Directory.EnumerateFiles(CustomFolder, "*.json"))
        {
            try
            {
                var file = JsonSerializer.Deserialize<ThemeFile>(File.ReadAllText(path), options);
                if (file?.Colors is null) continue;

                var colors = file.Colors
                    .Where(kv => Slots.Contains(kv.Key, StringComparer.OrdinalIgnoreCase) && IsColor(kv.Value))
                    .ToDictionary(kv => Slots.First(s => s.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)), kv => kv.Value);
                string name = string.IsNullOrWhiteSpace(file.Name) ? Path.GetFileNameWithoutExtension(path) : file.Name.Trim();

                var theme = new AppTheme(name, colors, IsCustom: true) { Description = file.Description };
                if (!string.IsNullOrWhiteSpace(file.UiFont)) theme = theme with { UiFont = file.UiFont };
                if (!string.IsNullOrWhiteSpace(file.DisplayFont)) theme = theme with { DisplayFont = file.DisplayFont };
                if (file.CardRadius is >= 0) theme = theme with { CardRadius = file.CardRadius.Value };
                if (file.ControlRadius is >= 0) theme = theme with { ControlRadius = file.ControlRadius.Value };

                themes.RemoveAll(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                themes.Add(theme);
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

    /// <summary>Swaps the app's colour/type/shape dictionary for this theme.</summary>
    public static void Apply(AppTheme theme)
    {
        var dictionary = new ResourceDictionary();
        foreach (string slot in Slots)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.Get(slot)));
            brush.Freeze();
            dictionary[slot + "Brush"] = brush;
        }

        dictionary["UiFont"] = new FontFamily(theme.UiFont);
        dictionary["DisplayFont"] = new FontFamily(theme.DisplayFont);
        dictionary["CardRadius"] = new CornerRadius(theme.CardRadius);
        dictionary["CardTopRadius"] = new CornerRadius(theme.CardRadius, theme.CardRadius, 0, 0);
        dictionary["ControlRadius"] = theme.ControlRadius; // a double; UI/Corners.cs clamps it per control

        var merged = Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = dictionary; // [0] is the theme dictionary, [1] the styles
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
            Description = "Edit me",
            UiFont = Midnight.UiFont,
            DisplayFont = Midnight.DisplayFont,
            CardRadius = Midnight.CardRadius,
            ControlRadius = Midnight.ControlRadius,
            Colors = Slots.ToDictionary(s => s, s => Midnight.Get(s)),
        };
        File.WriteAllText(example,
            "// Copy this file, rename it to something.json, change the values, then press Reload in Themes.\n" +
            "// Colours: #RRGGBB or #AARRGGBB. Fonts: any installed font, comma-separated fallbacks.\n" +
            "// Radius: 0 = square, 999 = pill. Anything missing falls back to Midnight.\n" +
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

    /// <summary>Colours in <see cref="Slots"/> order; slots not given use the fallbacks in AppTheme.Get.</summary>
    private static AppTheme Make(string name, params string[] colors)
    {
        var map = new Dictionary<string, string>();
        for (int i = 0; i < Slots.Length && i < colors.Length; i++) map[Slots[i]] = colors[i];
        return new AppTheme(name, map);
    }

    private static AppTheme WithColors(this AppTheme theme, params (string Slot, string Color)[] extra)
    {
        var map = new Dictionary<string, string>(theme.Colors);
        foreach (var (slot, color) in extra) map[slot] = color;
        return theme with { Colors = map };
    }

    private sealed class ThemeFile
    {
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? UiFont { get; set; }
        public string? DisplayFont { get; set; }
        public double? CardRadius { get; set; }
        public double? ControlRadius { get; set; }
        public Dictionary<string, string>? Colors { get; set; }
    }
}
