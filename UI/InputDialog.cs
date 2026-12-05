using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>Small dark dialog with one text box (used for Rename).</summary>
public sealed class InputDialog : Window
{
    private readonly TextBox _box;

    public InputDialog(Window owner, string title, string prompt, string initialValue, string okText = "OK")
    {
        Owner = owner;
        Title = title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");
        SetResourceReference(FontFamilyProperty, "UiFont");

        _box = new TextBox { Text = initialValue, Style = (Style)FindResource("InputBox"), Margin = new Thickness(0, 0, 0, 18) };

        var cancel = new Button
        {
            Content = "Cancel",
            Style = (Style)FindResource("PillButton"),
            IsCancel = true,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var ok = new Button { Content = okText, Style = (Style)FindResource("AccentButton"), IsDefault = true };
        ok.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_box.Text)) DialogResult = true;
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 10) });
        panel.Children.Add(_box);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) =>
        {
            _box.Focus();
            _box.SelectAll();
        };
    }

    public string Value => _box.Text.Trim();
}
