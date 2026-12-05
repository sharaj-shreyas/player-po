using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>Theme picker. Clicking a theme applies it immediately.</summary>
public sealed class ThemesDialog : Window
{
    private readonly Action<string> _onChosen;
    private readonly WrapPanel _list = new();
    private string _current;

    public ThemesDialog(Window owner, string currentTheme, Action<string> onChosen)
    {
        Owner = owner;
        _current = currentTheme;
        _onChosen = onChosen;
        Title = "Themes";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI");
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var hint = new TextBlock
        {
            Text = "Custom themes: put .json theme files in the Themes folder next to PlayerPo.exe. " +
                   "An example file is created there when you open the folder.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Margin = new Thickness(0, 6, 0, 14),
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var openFolder = new Button { Content = "Open themes folder", Style = (Style)FindResource("PillButton") };
        openFolder.Click += (_, _) => OpenFolder();
        var reload = new Button { Content = "Reload", Style = (Style)FindResource("PillButton") };
        reload.Click += (_, _) => Fill();
        var close = new Button { Content = "Done", Style = (Style)FindResource("AccentButton"), IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(openFolder);
        left.Children.Add(reload);
        var buttons = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        buttons.Children.Add(left);

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(_list);
        panel.Children.Add(hint);
        panel.Children.Add(buttons);
        Content = panel;

        Fill();
    }

    private void Fill()
    {
        _list.Children.Clear();
        foreach (AppTheme theme in ThemeManager.All())
        {
            var option = new RadioButton
            {
                GroupName = "Themes",
                IsChecked = theme.Name.Equals(_current, StringComparison.OrdinalIgnoreCase),
                Margin = new Thickness(0, 0, 10, 10),
                Cursor = System.Windows.Input.Cursors.Hand,
                Focusable = false,
                Template = PreviewTemplate(),
                Content = new ThemeSwatch { Theme = theme },
            };
            option.Checked += (_, _) =>
            {
                _current = theme.Name;
                ThemeManager.Apply(theme);
                _onChosen(theme.Name);
            };
            _list.Children.Add(option);
        }
    }

    /// <summary>A small card that previews the theme's own colours.</summary>
    private static ControlTemplate PreviewTemplate()
    {
        var template = new ControlTemplate(typeof(RadioButton));
        var outer = new FrameworkElementFactory(typeof(Border), "Outer");
        outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        outer.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        outer.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        outer.SetValue(Border.PaddingProperty, new Thickness(2));
        outer.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        template.VisualTree = outer;

        var selected = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "Outer"));
        template.Triggers.Add(selected);
        return template;
    }

    private void OpenFolder()
    {
        try
        {
            ThemeManager.EnsureCustomFolder();
            System.Diagnostics.Process.Start("explorer.exe", $"\"{ThemeManager.CustomFolder}\"");
        }
        catch
        {
            // Read-only location etc.
        }
    }
}

/// <summary>Mini preview of a theme, drawn with the theme's colours (not the active ones).</summary>
public sealed class ThemeSwatch : Border
{
    public static readonly DependencyProperty ThemeProperty = DependencyProperty.Register(
        nameof(Theme), typeof(AppTheme), typeof(ThemeSwatch),
        new PropertyMetadata(null, (d, _) => ((ThemeSwatch)d).Build()));

    public AppTheme? Theme
    {
        get => (AppTheme?)GetValue(ThemeProperty);
        set => SetValue(ThemeProperty, value);
    }

    private static Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

    private void Build()
    {
        if (Theme is not { } t) return;
        Width = 160;
        Height = 104;
        CornerRadius = new CornerRadius(8);
        Background = B(t.Get("Bg"));
        Padding = new Thickness(10);

        var card = new Border
        {
            Background = B(t.Get("Card")),
            BorderBrush = B(t.Get("Border")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Height = 34,
            Child = new Border
            {
                Background = B(t.Get("Accent")),
                CornerRadius = new CornerRadius(4),
                Width = 36,
                Height = 12,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(8, 0, 0, 0),
            },
        };
        var name = new TextBlock
        {
            Text = t.IsCustom ? t.Name + "  (custom)" : t.Name,
            Foreground = B(t.Get("Text")),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 10, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var stack = new StackPanel();
        stack.Children.Add(card);
        stack.Children.Add(name);
        Child = stack;
    }
}
