using System.Text.Json;

namespace PlayerPo.Core;

/// <summary>
/// Small settings file next to the .exe (PlayerPo.settings.json), so it stays portable.
/// Resume positions are keyed by the random vault file name, so no titles are stored here.
/// </summary>
public sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "PlayerPo.settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public double Volume { get; set; } = 100;
    public double SubtitleScale { get; set; } = 1;
    public bool AutoplayNext { get; set; } = true;
    public bool RememberPosition { get; set; } = true;
    public Dictionary<string, double> Positions { get; set; } = new();

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch
        {
            // A broken settings file just means defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Read-only folder etc. Not worth bothering the user.
        }
    }
}
