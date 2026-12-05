using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>Records a new secret key sequence: press the keys, see them appear, save.</summary>
public sealed class SecretCodeDialog : Window
{
    private readonly List<string> _tokens = new();
    private readonly TextBlock _display;
    private readonly TextBlock _hint;
    private readonly Button _save;

    public SecretCodeDialog(Window owner, string currentDescription)
    {
        Owner = owner;
        Title = "Secret code";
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
            Text = "Type the keys of your new code on the library screen to open the private space. " +
                   $"Letters, numbers and arrow keys, {SecretCode.MinLength} to {SecretCode.MaxLength} keys.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        });
        var current = new TextBlock { Text = "Current: " + currentDescription, FontSize = 12, Margin = new Thickness(0, 0, 0, 14) };
        current.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(current);

        _display = new TextBlock
        {
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 34,
        };
        var box = new Border
        {
            Padding = new Thickness(14),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = _display,
        };
        box.SetResourceReference(Border.BackgroundProperty, "InputBrush");
        box.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        panel.Children.Add(box);

        _hint = new TextBlock { FontSize = 12, Margin = new Thickness(0, 8, 0, 16), TextWrapping = TextWrapping.Wrap };
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(_hint);

        var clear = new Button { Content = "Clear", Style = (Style)FindResource("PillButton"), Focusable = false };
        clear.Click += (_, _) =>
        {
            _tokens.Clear();
            Refresh();
        };
        var useDefault = new Button { Content = "Use default", Style = (Style)FindResource("PillButton"), Focusable = false };
        useDefault.Click += (_, _) =>
        {
            UseDefault = true;
            DialogResult = true;
        };
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("PillButton"), Focusable = false };
        cancel.Click += (_, _) => DialogResult = false;
        _save = new Button { Content = "Save code", Style = (Style)FindResource("AccentButton"), Focusable = false };
        _save.Click += (_, _) => DialogResult = true;

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(clear);
        left.Children.Add(useDefault);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(cancel);
        right.Children.Add(_save);
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        buttons.Children.Add(left);
        panel.Children.Add(buttons);

        Content = panel;
        PreviewKeyDown += OnKey;
        Refresh();
    }

    /// <summary>The recorded keys, when saved.</summary>
    public IReadOnlyList<string> Tokens => _tokens;

    /// <summary>True when the user chose to go back to the default code.</summary>
    public bool UseDefault { get; private set; }

    private void OnKey(object sender, KeyEventArgs e)
    {
        e.Handled = true; // every key is part of the code here, including Enter-less recording
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            return;
        }
        if (e.Key == Key.Back)
        {
            if (_tokens.Count > 0) _tokens.RemoveAt(_tokens.Count - 1);
            Refresh();
            return;
        }

        string? token = SecretCode.Token(e.Key == Key.System ? e.SystemKey : e.Key);
        if (token is null or "#" || _tokens.Count >= SecretCode.MaxLength) return;
        _tokens.Add(token);
        Refresh();
    }

    private void Refresh()
    {
        _display.Text = _tokens.Count == 0 ? "press keys…" : SecretCode.Describe(_tokens);
        _display.Opacity = _tokens.Count == 0 ? 0.5 : 1;
        _save.IsEnabled = _tokens.Count >= SecretCode.MinLength;
        _hint.Text = _tokens.Count < SecretCode.MinLength
            ? $"{SecretCode.MinLength - _tokens.Count} more key(s) needed. Backspace removes the last one, Esc cancels."
            : $"{_tokens.Count} keys. Make it something you'll remember: there's no way to see it again.";
    }
}
