using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace PlayerPo.UI;

/// <summary>
/// A big dialog showing library cards with tick boxes. Used to pull items into the private space
/// (from inside it) and to add videos to the multi-view.
/// </summary>
public sealed class LibraryPickerDialog : Window
{
    private readonly ListBox _list;
    private readonly Button _ok;
    private readonly TextBlock _count;
    private readonly string _okText;
    private readonly int _maxPicks;
    private string _search = "";

    public LibraryPickerDialog(Window owner, string title, string prompt, IEnumerable<LibraryItem> items,
        string okText, int maxPicks = int.MaxValue)
    {
        Owner = owner;
        Title = title;
        _okText = okText;
        _maxPicks = maxPicks;
        Width = Math.Min(1100, owner.ActualWidth * 0.9);
        Height = Math.Min(760, owner.ActualHeight * 0.9);
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(FontFamilyProperty, "UiFont");
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(ForegroundProperty, "TextBrush");

        var view = new ListCollectionView(items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
        view.Filter = o => _search.Length == 0 || ((LibraryItem)o).Title.Contains(_search, StringComparison.CurrentCultureIgnoreCase);

        _list = new ListBox
        {
            Style = (Style)FindResource("LibraryList"),
            SelectionMode = SelectionMode.Multiple, // a click ticks / unticks
            Tag = "select",                         // tick boxes always visible
            ItemsSource = view,
        };
        _list.SelectionChanged += (_, _) => Refresh();

        var heading = new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };

        var search = new TextBox { Style = (Style)FindResource("SearchBox"), HorizontalAlignment = HorizontalAlignment.Left };
        search.TextChanged += (_, _) =>
        {
            _search = search.Text.Trim();
            view.Refresh();
        };

        var selectAll = new Button { Content = "Select all", Style = (Style)FindResource("PillButton"), Margin = new Thickness(10, 0, 0, 0) };
        selectAll.Click += (_, _) =>
        {
            foreach (object item in view)
            {
                if (_list.SelectedItems.Count >= _maxPicks) break;
                if (!_list.SelectedItems.Contains(item)) _list.SelectedItems.Add(item);
            }
        };
        var clear = new Button { Content = "Clear", Style = (Style)FindResource("PillButton"), Margin = new Thickness(6, 0, 0, 0) };
        clear.Click += (_, _) => _list.SelectedItems.Clear();

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        tools.Children.Add(search);
        tools.Children.Add(selectAll);
        tools.Children.Add(clear);

        _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        _count.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        var cancel = new Button { Content = "Cancel", Style = (Style)FindResource("PillButton"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        _ok = new Button { Style = (Style)FindResource("AccentButton"), IsDefault = true };
        _ok.Click += (_, _) => DialogResult = true;
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(cancel);
        right.Children.Add(_ok);
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(right, Dock.Right);
        footer.Children.Add(right);
        footer.Children.Add(_count);

        var root = new DockPanel { Margin = new Thickness(22) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(heading);
        root.Children.Add(tools);
        root.Children.Add(footer);
        root.Children.Add(_list);
        Content = root;

        Refresh();
    }

    public IReadOnlyList<LibraryItem> Picked => _list.SelectedItems.Cast<LibraryItem>().ToList();

    private void Refresh()
    {
        // Enforce the limit (e.g. multi-view has room for only a few more videos).
        while (_list.SelectedItems.Count > _maxPicks) _list.SelectedItems.RemoveAt(_list.SelectedItems.Count - 1);

        int count = _list.SelectedItems.Count;
        _count.Text = _maxPicks == int.MaxValue ? $"{count} ticked" : $"{count} of {_maxPicks} ticked";
        _ok.Content = count > 0 ? $"{_okText} ({count})" : _okText;
        _ok.IsEnabled = count > 0;
    }
}
