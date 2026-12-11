using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlayerPo.UI;

/// <summary>Keyboard cheat sheet (? or F1). The section for the current screen comes first.</summary>
public sealed class ShortcutsDialog : Window
{
    public const string Library = "Library";
    public const string Player = "Player";
    public const string Multi = "Multi-view";
    public const string Images = "Image viewer";
    public const string Documents = "Documents";

    private static readonly (string Section, (string Keys, string Action)[] Rows)[] Sections =
    {
        (Library, new[]
        {
            ("Enter / double-click", "Open"),
            ("F2", "Rename"),
            ("S", "Add / remove favourite"),
            ("Delete", "Delete selected (asks first)"),
            ("Ctrl+A", "Select all"),
            ("Ctrl / Shift + click", "Add to selection / select a range"),
            ("Hover a video card", "Preview frames"),
            ("? / F1", "This cheat sheet"),
        }),
        (Player, new[]
        {
            ("Space / click video", "Play / pause"),
            ("Double-click video", "Fullscreen"),
            ("← / →", "Seek 5 s"),
            ("↑ / ↓ / wheel", "Volume (up to 200%)"),
            ("0 – 9", "Jump to 0% – 90%"),
            ("[ / ] / =", "Slower / faster / normal speed"),
            (", / .", "Previous / next frame"),
            ("N / P", "Next / previous item"),
            ("V / B", "Cycle subtitle / audio track"),
            ("G / H", "Subtitle delay −/+ 50 ms"),
            ("J / K", "Audio delay −/+ 50 ms"),
            ("L", "Loop file"),
            ("M", "Mute"),
            ("F", "Fullscreen"),
            ("I", "Media info"),
            ("Right-click video", "Settings panel"),
            ("Hover seek bar", "Frame preview"),
            ("Esc", "Close panel → leave fullscreen → back"),
        }),
        (Multi, new[]
        {
            ("1 – 9 / Tab", "Choose active video"),
            ("Space", "Play / pause active"),
            ("P", "Pause / play all"),
            ("S", "Sync all to active"),
            ("H", "Hear all / active only"),
            ("L", "Cycle layouts"),
            ("← / → , ↑ / ↓", "Seek / volume (active)"),
            ("A", "Add video"),
            ("Delete", "Close active tile"),
            ("F / Esc", "Fullscreen / back"),
        }),
        (Images, new[]
        {
            ("← / → , Page Up / Down", "Previous / next"),
            ("Home / End", "First / last"),
            ("+ / − / wheel", "Zoom"),
            ("0 / 1", "Fit / actual pixels"),
            ("Double-click", "Fit ↔ 100%"),
            ("Drag", "Pan"),
            ("R", "Rotate"),
            ("Space", "Slideshow"),
            ("F / Esc", "Fullscreen / back"),
        }),
        (Documents, new[]
        {
            ("+ / − , Ctrl + wheel", "Zoom (PDF)"),
            ("0", "Fit width (PDF)"),
            ("Arrows, Page Up / Down", "Scroll"),
            ("Esc", "Back"),
        }),
    };

    public ShortcutsDialog(Window owner, string currentSection)
    {
        Owner = owner;
        Title = "Keyboard shortcuts";
        Width = 760;
        Height = Math.Min(720, owner.ActualHeight * 0.9);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        // Two columns of sections; the current screen's section first.
        var ordered = Sections.OrderBy(s => s.Section == currentSection ? 0 : 1).ToList();
        var columns = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        columns.Children.Add(left);
        columns.Children.Add(right);

        for (int i = 0; i < ordered.Count; i++)
            (i % 2 == 0 ? left : right).Children.Add(BuildSection(ordered[i].Section, ordered[i].Rows, ordered[i].Section == currentSection));

        var note = new TextBlock
        {
            Text = "The panic key and the private space's secret code are set inside the private space.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(22, 0, 22, 18),
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var stack = new StackPanel();
        stack.Children.Add(columns);
        stack.Children.Add(note);
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.F1 || (e.Key == Key.OemQuestion && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                Close();
                e.Handled = true;
            }
        };
    }

    private FrameworkElement BuildSection(string title, (string Keys, string Action)[] rows, bool current)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
        var heading = new TextBlock
        {
            Text = current ? title + "  ·  this screen" : title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8),
        };
        heading.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
        if (current) heading.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        panel.Children.Add(heading);

        foreach (var (keys, action) in rows)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition());

            var keyCap = new Border
            {
                Padding = new Thickness(7, 2, 7, 2),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = keys, FontSize = 12, FontFamily = new System.Windows.Media.FontFamily("Segoe UI Semibold") },
            };
            keyCap.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            keyCap.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

            var text = new TextBlock { Text = action, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row.Children.Add(keyCap);
            row.Children.Add(text);
            panel.Children.Add(row);
        }
        return panel;
    }
}
