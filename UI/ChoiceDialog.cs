using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>Pick an existing collection / playlist, or type a new name.</summary>
public sealed class ChoiceDialog : Window
{
    private readonly TextBox _newName;
    private string? _picked;

    public ChoiceDialog(Window owner, string title, string prompt, IEnumerable<string> existing, string newPlaceholderHint)
    {
        Owner = owner;
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 10) });

        var names = existing.ToList();
        if (names.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            foreach (string name in names)
            {
                var chip = new Button { Content = name, Style = (Style)FindResource("PillButton") };
                chip.Click += (_, _) =>
                {
                    _picked = name;
                    DialogResult = true;
                };
                wrap.Children.Add(chip);
            }
            panel.Children.Add(new ScrollViewer
            {
                Content = wrap,
                MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            });
        }

        var hint = new TextBlock { Text = newPlaceholderHint, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(hint);

        _newName = new TextBox { Style = (Style)FindResource("InputBox"), Margin = new Thickness(0, 0, 0, 18) };
        panel.Children.Add(_newName);

        var cancel = new Button
        {
            Content = "Cancel",
            Style = (Style)FindResource("PillButton"),
            IsCancel = true,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var create = new Button { Content = "Create and add", Style = (Style)FindResource("AccentButton"), IsDefault = true };
        create.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_newName.Text)) return;
            _picked = _newName.Text.Trim();
            DialogResult = true;
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(create);
        panel.Children.Add(buttons);

        Content = panel;
        Loaded += (_, _) => _newName.Focus();
    }

    /// <summary>The chosen or newly typed name.</summary>
    public string? Choice => _picked;
}
