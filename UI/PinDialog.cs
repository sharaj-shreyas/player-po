using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>Asks for the private space PIN, or sets a new one (asked twice).</summary>
public sealed class PinDialog : Window
{
    private readonly PasswordBox _pin;
    private readonly PasswordBox? _repeat;
    private readonly TextBlock _error;

    public PinDialog(Window owner, bool createNew)
    {
        Owner = owner;
        Title = createNew ? "Set up private space" : "Private space";
        Width = 380;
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
            Text = createNew
                ? "Choose a PIN or password (at least 4 characters). After typing the secret code on the library screen, this PIN opens the private space."
                : "Enter your PIN",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        });

        _pin = MakeBox();
        panel.Children.Add(_pin);

        if (createNew)
        {
            panel.Children.Add(new TextBlock { Text = "Repeat it", Margin = new Thickness(0, 10, 0, 6) });
            _repeat = MakeBox();
            panel.Children.Add(_repeat);
        }

        _error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x80, 0x7A)), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(_error);

        var cancel = new Button
        {
            Content = "Cancel",
            Style = (Style)FindResource("PillButton"),
            IsCancel = true,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var ok = new Button { Content = createNew ? "Set PIN" : "Unlock", Style = (Style)FindResource("AccentButton"), IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (_pin.Password.Length < 4)
            {
                _error.Text = "Use at least 4 characters.";
                return;
            }
            if (_repeat is not null && _repeat.Password != _pin.Password)
            {
                _error.Text = "The two entries don't match.";
                return;
            }
            DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) => _pin.Focus();
    }

    public string Pin => _pin.Password;

    public void ShowError(string message) => _error.Text = message;

    private PasswordBox MakeBox()
    {
        var box = new PasswordBox { Padding = new Thickness(8, 7, 8, 7), FontSize = 14, BorderThickness = new Thickness(1) };
        box.SetResourceReference(BackgroundProperty, "InputBrush");
        box.SetResourceReference(ForegroundProperty, "TextBrush");
        box.SetResourceReference(BorderBrushProperty, "BorderBrush");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "TextBrush");
        return box;
    }
}
