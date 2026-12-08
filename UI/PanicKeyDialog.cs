using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlayerPo.UI;

/// <summary>Choose the panic key (press it) and what panicking does.</summary>
public sealed class PanicKeyDialog : Window
{
    /// <summary>Keys that make sense as a panic key: they don't type anything and aren't used elsewhere.</summary>
    private static readonly HashSet<Key> Allowed = new()
    {
        Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F7, Key.F8, Key.F9, Key.F10, Key.F11, Key.F12,
        Key.Pause, Key.Scroll, Key.Insert, Key.OemTilde, Key.Apps,
    };

    private readonly TextBlock _keyText;
    private readonly TextBlock _hint;
    private readonly CheckBox _enabled;
    private readonly CheckBox _minimize;

    public PanicKeyDialog(Window owner, bool enabled, Key key, bool minimize)
    {
        Owner = owner;
        PanicKey = key;
        Title = "Panic key";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock
        {
            Text = "One key press, from anywhere in Player Po: stops all playback, closes viewers and dialogs, " +
                   "locks the private space and goes back to All items.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 14),
        });

        _keyText = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
        var box = new Border
        {
            Padding = new Thickness(14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = _keyText,
            ToolTip = "Press the key you want",
        };
        box.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        panel.Children.Add(box);

        _hint = new TextBlock { FontSize = 12, Margin = new Thickness(0, 8, 0, 14), TextWrapping = TextWrapping.Wrap };
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(_hint);

        _enabled = new CheckBox { Content = "Panic key on", IsChecked = enabled, Style = (Style)FindResource("ChipStyle"), Focusable = false, Margin = new Thickness(0, 0, 8, 8) };
        _minimize = new CheckBox { Content = "Also minimize Player Po", IsChecked = minimize, Style = (Style)FindResource("ChipStyle"), Focusable = false, Margin = new Thickness(0, 0, 8, 8) };
        var options = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        options.Children.Add(_enabled);
        options.Children.Add(_minimize);
        panel.Children.Add(options);

        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("PillButton"), Focusable = false, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => DialogResult = false;
        var save = new Button { Content = "Save", Style = (Style)FindResource("AccentButton"), Focusable = false };
        save.Click += (_, _) => DialogResult = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);

        Content = panel;
        PreviewKeyDown += OnKey;
        ShowKey(null);
    }

    public Key PanicKey { get; private set; }
    public bool PanicEnabled => _enabled.IsChecked == true;
    public bool Minimize => _minimize.IsChecked == true;

    private void OnKey(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape)
        {
            DialogResult = false;
            return;
        }
        if (!Allowed.Contains(key))
        {
            ShowKey($"{Name(key)} can't be used: it types or controls something. Try F1-F12, ` (backtick), Pause, Scroll Lock or Insert.");
            return;
        }
        PanicKey = key;
        ShowKey(null);
    }

    private void ShowKey(string? problem)
    {
        _keyText.Text = Name(PanicKey);
        _hint.Text = problem ?? "Press another key to change it. On laptops, F-keys may need the Fn key. Esc cancels.";
    }

    public static string Name(Key key) => key switch
    {
        Key.OemTilde => "` (backtick)",
        Key.Scroll => "Scroll Lock",
        Key.Apps => "Menu key",
        _ => key.ToString(),
    };
}
