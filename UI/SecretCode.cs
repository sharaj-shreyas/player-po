using System.Windows.Input;

namespace PlayerPo.UI;

/// <summary>
/// Watches keystrokes on the library screen for the private space's secret sequence.
/// Keys must follow each other within a couple of seconds; anything else just scrolls out of the buffer.
/// </summary>
public sealed class SecretCode
{
    /// <summary>Default sequence until the user sets their own: up up down down left right left right B A.</summary>
    public static readonly string[] Default = { "Up", "Up", "Down", "Down", "Left", "Right", "Left", "Right", "B", "A" };

    public const int MinLength = 4;
    public const int MaxLength = 16;

    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(2.5);
    private readonly List<string> _recent = new();
    private DateTime _lastKey = DateTime.MinValue;

    /// <summary>The token for a key ("A", "7", "Up"...), or null for keys that don't count (Shift, Ctrl...).</summary>
    public static string? Token(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        if (key >= Key.D0 && key <= Key.D9) return ((int)(key - Key.D0)).ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return ((int)(key - Key.NumPad0)).ToString();
        return key switch
        {
            Key.Up or Key.Down or Key.Left or Key.Right => key.ToString(),
            Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                or Key.LWin or Key.RWin or Key.System or Key.CapsLock => null,
            _ => "#", // any other key breaks a sequence in progress
        };
    }

    /// <summary>Feeds one key press; returns the most recent keys (newest last) to check against the code.</summary>
    public IReadOnlyList<string>? Push(Key key)
    {
        string? token = Token(key);
        if (token is null) return null;

        DateTime now = DateTime.UtcNow;
        if (now - _lastKey > MaxGap) _recent.Clear();
        _lastKey = now;

        _recent.Add(token);
        if (_recent.Count > MaxLength) _recent.RemoveAt(0);
        return _recent;
    }

    public void Reset() => _recent.Clear();

    /// <summary>For display: "↑ ↑ ↓ ↓ ← → ← → B A".</summary>
    public static string Describe(IEnumerable<string> tokens) => string.Join("  ", tokens.Select(t => t switch
    {
        "Up" => "↑",
        "Down" => "↓",
        "Left" => "←",
        "Right" => "→",
        _ => t,
    }));
}
