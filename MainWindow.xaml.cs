using System.Collections;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PlayerPo.Core;
using PlayerPo.Core.Mpv;
using PlayerPo.UI;

namespace PlayerPo;

public enum LibraryViewKind { All, Continue, Favorites, Collection, Playlist, Private }

public partial class MainWindow : Window
{
    private readonly Vault _vault = Vault.Default();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly LibraryIndex _index;
    private readonly ObservableCollection<LibraryItem> _items = new();
    private readonly ListCollectionView _view;

    private LibraryItem? _nowPlaying;
    private MediaKind? _kindFilter;
    private string _search = "";
    private bool _importing;
    private bool _fullscreen;
    private bool _unlocked;
    private bool _selectMode;

    // Hover previews
    private static readonly double[] PreviewPoints = { 0.1, 0.25, 0.4, 0.55, 0.7, 0.85 };
    private const int PreviewCacheSize = 40;
    private readonly DispatcherTimer _hoverDelay = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DispatcherTimer _hoverCycle = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly Dictionary<string, List<BitmapSource>> _previewCache = new();
    private readonly LinkedList<string> _previewOrder = new(); // most recently used first
    private LibraryItem? _hoverItem;
    private CancellationTokenSource? _hoverCts;
    private int _hoverFrame;
    private readonly SecretCode _secret = new();
    private int _failedPins;
    private DateTime _pinBlockedUntil = DateTime.MinValue;
    private WindowState _windowStateBeforeFullscreen;

    // Current sidebar view
    private LibraryViewKind _viewKind = LibraryViewKind.All;
    private string? _viewName;
    private HashSet<string> _viewSet = new();
    private Dictionary<string, int> _viewOrder = new();

    public MainWindow()
    {
        InitializeComponent();

        // The panic key must work in every window of the app: dialogs, the video overlay, pickers.
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(AnyWindow_PreviewKeyDown), handledEventsToo: true);
        _index = LibraryIndex.Load(_vault.Root);

        _view = (ListCollectionView)CollectionViewSource.GetDefaultView(_items);
        _view.Filter = Matches;
        Library.ItemsSource = _view;

        ProtienpoProtocol.VaultRoot = _vault.Root;

        Player.Settings = _settings;
        Player.CloseRequested += (_, _) => ClosePlayer();
        Player.FullscreenToggleRequested += (_, _) => SetFullscreen(!_fullscreen);
        Player.NextRequested += (_, _) => PlayAdjacent(1);
        Player.PreviousRequested += (_, _) => PlayAdjacent(-1);

        DocView.CloseRequested += (_, _) => CloseDocument();
        DocView.ExportRequested += async (_, file) => await ExportFileAsync(file);

        ImageView.CloseRequested += (_, _) => CloseImageViewer();
        ImageView.FullscreenToggleRequested += (_, _) => SetFullscreen(!_fullscreen);
        ImageView.OpenInPlayerRequested += (_, item) => PlayItem(item, loop: true);

        Multi.CloseRequested += (_, _) => CloseMultiView();
        Multi.FullscreenToggleRequested += (_, _) => SetFullscreen(!_fullscreen);
        Multi.AddRequested += (_, _) => AddToMultiView();

        Closing += (_, _) =>
        {
            Multi.CloseAll();
            Player.Shutdown();
            _settings.Save();
        };

        _hoverDelay.Tick += (_, _) =>
        {
            _hoverDelay.Stop();
            if (_hoverItem is { } item) _ = StartHoverPreviewAsync(item);
        };
        _hoverCycle.Tick += (_, _) => ShowNextPreviewFrame();

        Loaded += async (_, _) => await LoadLibraryAsync();
    }

    // =====================================================================
    // Library loading, filtering, sorting
    // =====================================================================

    private async Task LoadLibraryAsync()
    {
        SetStatus("Loading vault…");
        var items = await Task.Run(() => _vault.LoadAll().Select(f => new LibraryItem(f)).ToList());

        foreach (var item in items)
        {
            item.UpdateProgress(_settings);
            Track(item);
            _items.Add(item);
        }

        // Drop references to items that no longer exist.
        var ids = new HashSet<string>(_items.Select(i => i.Id));
        foreach (var list in _index.Collections.Concat(_index.Playlists)) list.Items.RemoveAll(id => !ids.Contains(id));
        _index.Hidden.RemoveWhere(id => !ids.Contains(id));
        _index.Favorites.RemoveWhere(id => !ids.Contains(id));
        foreach (string gone in _index.Fingerprints.Keys.Where(id => !ids.Contains(id)).ToList()) _index.Fingerprints.Remove(gone);

        SetView(LibraryViewKind.All, null);
        int visible = _items.Count(i => !_index.Hidden.Contains(i.Id));
        SetStatus($"{visible} item{(visible == 1 ? "" : "s")} in vault");
    }

    private bool Matches(object obj)
    {
        if (obj is not LibraryItem item) return false;

        bool hidden = _index.Hidden.Contains(item.Id);
        if (_viewKind == LibraryViewKind.Private)
        {
            if (!_unlocked || !hidden) return false;
        }
        else if (hidden)
        {
            return false; // private items never show outside the private space
        }

        switch (_viewKind)
        {
            case LibraryViewKind.Continue when !_settings.Positions.ContainsKey(item.Id):
            case LibraryViewKind.Favorites when !item.IsFavorite:
            case LibraryViewKind.Collection or LibraryViewKind.Playlist when !_viewSet.Contains(item.Id):
                return false;
        }

        if (_kindFilter is { } kind && item.Kind != kind) return false;
        return _search.Length == 0 || item.Title.Contains(_search, StringComparison.CurrentCultureIgnoreCase);
    }

    private void SetView(LibraryViewKind kind, string? name)
    {
        _viewKind = kind;
        _viewName = name;
        _viewSet = new HashSet<string>();
        _viewOrder = new Dictionary<string, int>();

        ItemList? list = kind switch
        {
            LibraryViewKind.Collection when name is not null => _index.FindCollection(name),
            LibraryViewKind.Playlist when name is not null => _index.FindPlaylist(name),
            _ => null,
        };
        if (list is not null)
        {
            _viewSet = new HashSet<string>(list.Items);
            for (int i = 0; i < list.Items.Count; i++) _viewOrder.TryAdd(list.Items[i], i);
        }
        else if (kind is LibraryViewKind.Collection or LibraryViewKind.Playlist)
        {
            _viewKind = LibraryViewKind.All; // list was deleted
            _viewName = null;
        }

        Library.SelectedItems.Clear();
        ApplySort();
        RebuildViewHeader();
        RebuildSidebar();
        RefreshView();
        if (_view.Count > 0) Library.ScrollIntoView(_view.GetItemAt(0)); // new view starts at the top
    }

    private void ApplySort()
    {
        Comparison<LibraryItem> comparison;
        if (_viewKind == LibraryViewKind.Playlist)
        {
            comparison = (a, b) => _viewOrder.GetValueOrDefault(a.Id, int.MaxValue).CompareTo(_viewOrder.GetValueOrDefault(b.Id, int.MaxValue));
        }
        else if (_viewKind == LibraryViewKind.Continue)
        {
            comparison = (a, b) => _settings.LastPlayed.GetValueOrDefault(b.Id).CompareTo(_settings.LastPlayed.GetValueOrDefault(a.Id));
        }
        else
        {
            var names = StringComparer.CurrentCultureIgnoreCase;
            Comparison<LibraryItem> byMode = _settings.SortMode switch
            {
                "Added" => (a, b) => a.AddedUtc.CompareTo(b.AddedUtc),
                "Size" => (a, b) => a.SizeBytes.CompareTo(b.SizeBytes),
                "Type" => (a, b) =>
                {
                    int c = a.Kind.CompareTo(b.Kind);
                    if (c == 0) c = string.CompareOrdinal(a.Source.Extension, b.Source.Extension);
                    return c != 0 ? c : names.Compare(a.Title, b.Title);
                },
                _ => (a, b) => names.Compare(a.Title, b.Title),
            };
            comparison = _settings.SortDescending ? (a, b) => byMode(b, a) : byMode;
        }

        _view.CustomSort = new ItemComparer(comparison);
        SortButton.Content = SortLabel();
        SortButton.Visibility = _viewKind is LibraryViewKind.Playlist or LibraryViewKind.Continue
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private string SortLabel()
    {
        string mode = _settings.SortMode switch { "Added" => "Date added", "Size" => "Size", "Type" => "Type", _ => "Name" };
        return $"Sort: {mode} {(_settings.SortDescending ? "↓" : "↑")}";
    }

    private void RefreshView()
    {
        _view.Refresh();
        int count = _view.Count;
        ViewSubtitle.Text = $"{count} item{(count == 1 ? "" : "s")}";

        bool vaultEmpty = _items.Count == 0;
        EmptyState.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count > 0) return;

        (string glyph, string title, string hint) = vaultEmpty
            ? ("", "Your vault is empty", "Import files or drop them anywhere on this window.")
            : _kindFilter is not null || _search.Length > 0
                ? ("", "Nothing matches", "Try a different filter or search.")
                : _viewKind switch
                {
                    LibraryViewKind.Favorites => ("\uE734", "No favourites yet", "Click the star on a card (or press S) to add it here."),
                    LibraryViewKind.Continue => ("", "Nothing in progress", "Videos and audio you stop partway through show up here."),
                    LibraryViewKind.Collection => ("", "This collection is empty", "Right-click items in your library and choose Add to collection."),
                    LibraryViewKind.Playlist => ("", "This playlist is empty", "Right-click items in your library and choose Add to playlist."),
                    LibraryViewKind.Private => ("", "Private space is empty", "Select items in your library, right-click and choose Move to private space."),
                    _ => ("", "Nothing here", ""),
                };
        EmptyGlyph.Text = glyph;
        EmptyTitle.Text = title;
        EmptyHint.Text = hint;
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        string tag = (sender as FrameworkElement)?.Tag as string ?? "";
        _kindFilter = Enum.TryParse<MediaKind>(tag, out var kind) ? kind : null;
        if (_view is not null) RefreshView(); // fires once during startup, before the view exists
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        RefreshView();
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SortButton, Placement = PlacementMode.Bottom };
        foreach (var (label, mode) in new[] { ("Name", "Name"), ("Date added", "Added"), ("Size", "Size"), ("Type", "Type") })
        {
            var item = new MenuItem { Header = (_settings.SortMode == mode ? "✓   " : "      ") + label };
            item.Click += (_, _) =>
            {
                _settings.SortMode = mode;
                _settings.Save();
                ApplySort();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach (var (label, descending) in new[] { ("Ascending", false), ("Descending", true) })
        {
            var item = new MenuItem { Header = (_settings.SortDescending == descending ? "✓   " : "      ") + label };
            item.Click += (_, _) =>
            {
                _settings.SortDescending = descending;
                _settings.Save();
                ApplySort();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private sealed class ItemComparer : IComparer
    {
        private readonly Comparison<LibraryItem> _comparison;
        public ItemComparer(Comparison<LibraryItem> comparison) => _comparison = comparison;
        public int Compare(object? x, object? y) =>
            x is LibraryItem a && y is LibraryItem b ? _comparison(a, b) : 0;
    }

    // =====================================================================
    // Sidebar and view header
    // =====================================================================

    private void RebuildSidebar()
    {
        SidebarPanel.Children.Clear();

        AddSidebarHeader("LIBRARY", null);
        AddNav("", "All items", LibraryViewKind.All, null, _items.Count(i => !_index.Hidden.Contains(i.Id)));
        AddNav("", "Continue watching", LibraryViewKind.Continue, null,
            _items.Count(i => _settings.Positions.ContainsKey(i.Id) && !_index.Hidden.Contains(i.Id)));

        AddNav("\uE734", "Favourites", LibraryViewKind.Favorites, null,
            _items.Count(i => i.IsFavorite && !_index.Hidden.Contains(i.Id)));

        AddSidebarHeader("COLLECTIONS", NewCollection);
        foreach (var collection in _index.Collections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            AddNav("", collection.Name, LibraryViewKind.Collection, collection.Name, VisibleCount(collection));
        if (_index.Collections.Count == 0) AddSidebarNote("Group items with + or right-click → Add to collection.");

        AddSidebarHeader("PLAYLISTS", NewPlaylist);
        foreach (var playlist in _index.Playlists.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            AddNav("", playlist.Name, LibraryViewKind.Playlist, playlist.Name, VisibleCount(playlist));
        if (_index.Playlists.Count == 0) AddSidebarNote("Playlists play in your order, one after another.");

        if (_unlocked)
        {
            AddSidebarHeader("PRIVATE", null);
            AddNav("", "Private space", LibraryViewKind.Private, null, _index.Hidden.Count);
            var lockButton = new Button { Content = "Lock private space", Style = (Style)FindResource("PillButton"), Margin = new Thickness(4, 6, 0, 0) };
            lockButton.Click += (_, _) => LockPrivateSpace();
            SidebarPanel.Children.Add(lockButton);
        }
    }

    private int VisibleCount(ItemList list) => list.Items.Count(id => !_index.Hidden.Contains(id));

    private void AddSidebarHeader(string text, Action? onAdd)
    {
        var header = new DockPanel { Margin = new Thickness(10, SidebarPanel.Children.Count == 0 ? 0 : 18, 4, 6), LastChildFill = true };
        if (onAdd is not null)
        {
            var add = new Button
            {
                Content = "",
                Style = (Style)FindResource("IconButton"),
                FontSize = 11,
                Height = 24,
                MinWidth = 24,
                Padding = new Thickness(0),
                ToolTip = "New",
            };
            add.Click += (_, _) => onAdd();
            DockPanel.SetDock(add, Dock.Right);
            header.Children.Add(add);
        }
        var label = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        header.Children.Add(label);
        SidebarPanel.Children.Add(header);
    }

    private void AddSidebarNote(string text)
    {
        var note = new TextBlock { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 4, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        SidebarPanel.Children.Add(note);
    }

    private void AddNav(string glyph, string text, LibraryViewKind kind, string? name, int count)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock { Text = text, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBlock { Text = count > 0 ? count.ToString() : "", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        number.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetColumn(label, 1);
        Grid.SetColumn(number, 2);
        grid.Children.Add(icon);
        grid.Children.Add(label);
        grid.Children.Add(number);

        var nav = new RadioButton
        {
            Style = (Style)FindResource("NavItem"),
            GroupName = "SidebarNav",
            Content = grid,
            IsChecked = _viewKind == kind && string.Equals(_viewName, name, StringComparison.CurrentCultureIgnoreCase),
        };
        nav.Checked += (_, _) =>
        {
            if (_viewKind == kind && string.Equals(_viewName, name, StringComparison.CurrentCultureIgnoreCase)) return;
            Dispatcher.InvokeAsync(() => SetView(kind, name)); // after the click finishes (sidebar gets rebuilt)
        };

        if (kind is LibraryViewKind.Collection or LibraryViewKind.Playlist && name is not null)
        {
            bool isPlaylist = kind == LibraryViewKind.Playlist;
            var rename = new MenuItem { Header = "Rename…" };
            rename.Click += (_, _) => RenameList(isPlaylist, name);
            var delete = new MenuItem { Header = isPlaylist ? "Delete playlist…" : "Delete collection…" };
            delete.Click += (_, _) => DeleteList(isPlaylist, name);
            var menu = new ContextMenu();
            menu.Items.Add(rename);
            menu.Items.Add(delete);
            nav.ContextMenu = menu;
        }

        SidebarPanel.Children.Add(nav);
    }

    private void RebuildViewHeader()
    {
        ViewActions.Children.Clear();
        ViewTitle.Text = _viewKind switch
        {
            LibraryViewKind.Continue => "Continue watching",
            LibraryViewKind.Favorites => "Favourites",
            LibraryViewKind.Collection or LibraryViewKind.Playlist => _viewName ?? "",
            LibraryViewKind.Private => "Private space",
            _ => "All items",
        };

        if (_viewKind is LibraryViewKind.Playlist or LibraryViewKind.Collection or LibraryViewKind.Continue or LibraryViewKind.Favorites or LibraryViewKind.Private)
            AddViewAction("Play all", PlayAll);
        if (_viewKind is LibraryViewKind.Playlist or LibraryViewKind.Collection && _viewName is { } name)
        {
            bool isPlaylist = _viewKind == LibraryViewKind.Playlist;
            AddViewAction("Rename", () => RenameList(isPlaylist, name));
            AddViewAction("Delete", () => DeleteList(isPlaylist, name));
        }
        if (_viewKind == LibraryViewKind.Private)
        {
            AddViewAction("Add from library…", AddFromLibraryToPrivate);
            AddViewAction("Secret code", ChangeSecretCode);
            AddViewAction("Change PIN", ChangePin);
            AddViewAction("Panic key", ChangePanicKey);
            AddViewAction("Lock", LockPrivateSpace);
        }
    }

    private void AddViewAction(string label, Action onClick)
    {
        var button = new Button { Content = label, Style = (Style)FindResource("PillButton"), Margin = new Thickness(8, 0, 0, 0) };
        button.Click += (_, _) => onClick();
        ViewActions.Children.Add(button);
    }

    private void PlayAll()
    {
        var first = _view.Cast<LibraryItem>().FirstOrDefault(i => i.Kind is MediaKind.Video or MediaKind.Audio);
        if (first is null)
        {
            SetStatus("Nothing to play here.");
            return;
        }
        Library.SelectedItem = first;
        PlayItem(first);
    }

    // ---------- Collections and playlists ----------

    private List<ItemList> ListsOf(bool playlists) => playlists ? _index.Playlists : _index.Collections;

    private void NewCollection() => NewList(playlists: false);
    private void NewPlaylist() => NewList(playlists: true);

    private void NewList(bool playlists)
    {
        string what = playlists ? "playlist" : "collection";
        var dialog = new InputDialog(this, $"New {what}", "Name", "", "Create");
        if (dialog.ShowDialog() != true) return;

        ItemList list = _index.Ensure(ListsOf(playlists), dialog.Value);
        SaveIndex();
        SetView(playlists ? LibraryViewKind.Playlist : LibraryViewKind.Collection, list.Name);
    }

    private void RenameList(bool playlists, string name)
    {
        var lists = ListsOf(playlists);
        var list = lists.FirstOrDefault(l => l.Name == name);
        if (list is null) return;

        var dialog = new InputDialog(this, "Rename", "New name", list.Name, "Rename");
        if (dialog.ShowDialog() != true || dialog.Value == list.Name) return;
        if (lists.Any(l => l != list && l.Name.Equals(dialog.Value, StringComparison.CurrentCultureIgnoreCase)))
        {
            SetStatus($"There's already one called {dialog.Value}.");
            return;
        }

        list.Name = dialog.Value;
        SaveIndex();
        if (_viewName == name) SetView(_viewKind, list.Name);
        else RebuildSidebar();
    }

    private void DeleteList(bool playlists, string name)
    {
        string what = playlists ? "playlist" : "collection";
        var answer = MessageBox.Show(this,
            $"Delete the {what} \"{name}\"?\n\nOnly the {what} is removed. The items stay in your library.",
            $"Delete {what}", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        ListsOf(playlists).RemoveAll(l => l.Name == name);
        SaveIndex();
        if (_viewName == name) SetView(LibraryViewKind.All, null);
        else RebuildSidebar();
    }

    private void AddSelectionToList(bool playlists)
    {
        var items = SelectedItems();
        if (items.Count == 0) return;

        string what = playlists ? "playlist" : "collection";
        var dialog = new ChoiceDialog(this, $"Add to {what}",
            $"Add {Describe(items)} to which {what}?",
            ListsOf(playlists).Select(l => l.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase),
            $"Or create a new {what}:");
        if (dialog.ShowDialog() != true || dialog.Choice is not { } name) return;

        ItemList list = _index.Ensure(ListsOf(playlists), name);
        int added = 0;
        foreach (var item in items)
        {
            if (list.Items.Contains(item.Id)) continue;
            list.Items.Add(item.Id);
            added++;
        }
        SaveIndex();
        RebuildSidebar();
        SetStatus($"Added {added} item{(added == 1 ? "" : "s")} to {list.Name}.");
    }

    private void RemoveSelectionFromCurrentList()
    {
        if (_viewName is null) return;
        var list = _viewKind == LibraryViewKind.Playlist ? _index.FindPlaylist(_viewName) : _index.FindCollection(_viewName);
        if (list is null) return;

        var ids = SelectedItems().Select(i => i.Id).ToHashSet();
        list.Items.RemoveAll(ids.Contains);
        SaveIndex();
        SetView(_viewKind, _viewName);
    }

    private void MoveInPlaylist(int direction)
    {
        if (_viewKind != LibraryViewKind.Playlist || _viewName is null || Library.SelectedItem is not LibraryItem item) return;
        var list = _index.FindPlaylist(_viewName);
        if (list is null) return;

        int from = list.Items.IndexOf(item.Id);
        int to = from + direction;
        if (from < 0 || to < 0 || to >= list.Items.Count) return;
        (list.Items[from], list.Items[to]) = (list.Items[to], list.Items[from]);
        SaveIndex();
        SetView(LibraryViewKind.Playlist, _viewName);
        Library.SelectedItem = item;
        Library.ScrollIntoView(item);
    }

    private void SaveIndex()
    {
        try
        {
            _index.Save();
        }
        catch (Exception ex)
        {
            SetStatus("Couldn't save library changes: " + ex.Message);
        }
    }

    // ---------- Private space ----------

    private void TogglePrivateSpace()
    {
        if (_unlocked)
        {
            LockPrivateSpace();
            return;
        }

        if (!_index.HasPin)
        {
            var setup = new PinDialog(this, createNew: true);
            if (setup.ShowDialog() != true) return;
            _index.SetPin(setup.Pin);
            SaveIndex();
        }
        else
        {
            if (DateTime.UtcNow < _pinBlockedUntil) return; // too many wrong tries: stay quiet for a while

            var dialog = new PinDialog(this, createNew: false);
            if (dialog.ShowDialog() != true) return;
            if (!_index.CheckPin(dialog.Pin))
            {
                _failedPins++;
                if (_failedPins >= 3)
                {
                    _failedPins = 0;
                    _pinBlockedUntil = DateTime.UtcNow.AddSeconds(60);
                }
                SetStatus("Wrong PIN.");
                return;
            }
            _failedPins = 0;
        }

        _unlocked = true;
        SetView(LibraryViewKind.Private, null);
        SetStatus("Private space unlocked. It locks when you close Player Po, press Lock, or type the code again.");
    }

    private void ChangeSecretCode()
    {
        string current = _index.HasCustomCode
            ? $"your own code ({_index.CodeLength} keys)"
            : SecretCode.Describe(SecretCode.Default) + " (default)";
        var dialog = new SecretCodeDialog(this, current);
        if (dialog.ShowDialog() != true) return;

        if (dialog.UseDefault) _index.ClearCode();
        else _index.SetCode(dialog.Tokens.ToList());
        SaveIndex();
        SetStatus(dialog.UseDefault
            ? "Secret code reset to the default."
            : "Secret code saved. Type it on the library screen to open the private space.");
    }

    private void ChangePin()
    {
        var dialog = new PinDialog(this, createNew: true);
        if (dialog.ShowDialog() != true) return;
        _index.SetPin(dialog.Pin);
        SaveIndex();
        SetStatus("PIN changed.");
    }

    // ---------- Panic key ----------

    private Key PanicKey => Enum.TryParse(_index.PanicKey, out Key key) ? key : Key.F12;

    private void AnyWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Panic key (choosing a new one isn't panicking).
        if (_index.PanicEnabled && sender is not PanicKeyDialog && key == PanicKey && !e.IsRepeat)
        {
            e.Handled = true;
            Panic();
            return;
        }

        // ? or F1: keyboard cheat sheet, from the main window or the fullscreen video overlay.
        bool wantsHelp = key == Key.F1 || (key == Key.OemQuestion && Keyboard.Modifiers == ModifierKeys.Shift);
        if (wantsHelp && sender is MainWindow or VideoOverlay && Keyboard.FocusedElement is not TextBox && !e.IsRepeat)
        {
            e.Handled = true;
            ShowShortcuts();
        }
    }

    private void Shortcuts_Click(object sender, RoutedEventArgs e) => ShowShortcuts();

    private void ShowShortcuts()
    {
        if (Application.Current.Windows.OfType<ShortcutsDialog>().Any()) return;
        string section =
            Multi.Visibility == Visibility.Visible && Player.Visibility != Visibility.Visible ? ShortcutsDialog.Multi
            : Player.Visibility == Visibility.Visible ? ShortcutsDialog.Player
            : DocView.Visibility == Visibility.Visible ? ShortcutsDialog.Documents
            : ImageView.Visibility == Visibility.Visible ? ShortcutsDialog.Images
            : ShortcutsDialog.Library;
        Player.CloseFlyout();
        new ShortcutsDialog(this, section).ShowDialog();
    }

    /// <summary>
    /// Instantly hide everything: stop all playback, close every viewer and dialog, lock the private space,
    /// clear search and selection, show All items, and (optionally) minimize.
    /// </summary>
    private void Panic()
    {
        StopHoverPreview();
        ClearPreviewCache();
        // Dialogs and pickers first (closing a modal dialog just returns "cancelled" to whoever opened it).
        foreach (Window window in Application.Current.Windows.Cast<Window>().ToList())
        {
            if (ReferenceEquals(window, this) || window is VideoOverlay) continue;
            try { window.Close(); } catch { /* already closing */ }
        }
        Player.CloseFlyout();

        if (Multi.Visibility == Visibility.Visible)
        {
            Multi.CloseAll();
            Multi.Visibility = Visibility.Collapsed;
        }
        if (Player.Visibility == Visibility.Visible)
        {
            Player.IsFullscreen = false;
            Player.Stop();
            Player.Visibility = Visibility.Collapsed;
            _nowPlaying = null;
        }
        if (ImageView.Visibility == Visibility.Visible)
        {
            ImageView.Close();
            ImageView.Visibility = Visibility.Collapsed;
        }
        if (DocView.Visibility == Visibility.Visible)
        {
            DocView.Close();
            DocView.Visibility = Visibility.Collapsed;
        }
        SetFullscreen(false);

        _unlocked = false;
        _secret.Reset();
        SetSelectMode(false);
        SearchBox.Text = "";
        SetView(LibraryViewKind.All, null);
        if (_view.Count > 0) Library.ScrollIntoView(_view.GetItemAt(0));
        SetStatus("");
        _settings.Save();

        if (_index.PanicMinimize) WindowState = WindowState.Minimized;
        else Library.Focus();
    }

    private void ChangePanicKey()
    {
        var dialog = new PanicKeyDialog(this, _index.PanicEnabled, PanicKey, _index.PanicMinimize);
        if (dialog.ShowDialog() != true) return;

        _index.PanicEnabled = dialog.PanicEnabled;
        _index.PanicKey = dialog.PanicKey.ToString();
        _index.PanicMinimize = dialog.Minimize;
        SaveIndex();
        SetStatus(dialog.PanicEnabled
            ? $"Panic key: {PanicKeyDialog.Name(dialog.PanicKey)}{(dialog.Minimize ? " (also minimizes)" : "")}."
            : "Panic key turned off.");
    }

    private void LockPrivateSpace()
    {
        StopHoverPreview();
        ClearPreviewCache(); // private frames shouldn't linger in memory
        _unlocked = false;
        if (_nowPlaying is not null && _index.Hidden.Contains(_nowPlaying.Id)) ClosePlayer();
        if (ImageView.Visibility == Visibility.Visible && ImageView.Current is { } shown && _index.Hidden.Contains(shown.Id))
            CloseImageViewer();
        SetView(LibraryViewKind.All, null);
        SetStatus("Private space locked.");
    }

    private void SetHidden(bool hidden)
    {
        var items = SelectedItems();
        foreach (var item in items)
        {
            if (hidden) _index.Hidden.Add(item.Id);
            else _index.Hidden.Remove(item.Id);
        }
        SaveIndex();
        RebuildSidebar();
        RefreshView();
        SetStatus(hidden
            ? $"Moved {Describe(items)} to the private space."
            : $"Moved {Describe(items)} back to your library.");
    }

    // =====================================================================
    // Selecting several items (tick boxes) and the selection bar
    // =====================================================================

    private void SelectMode_Click(object sender, RoutedEventArgs e) => SetSelectMode(!_selectMode);

    private void SetSelectMode(bool on)
    {
        _selectMode = on;
        Library.Tag = on ? "select" : null; // shows every card's tick box
        SelectButton.Content = on ? "Cancel selecting" : "Select";
        if (!on) Library.SelectedItems.Clear();
        UpdateSelectionBar();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        Library.SelectAll();
        if (!_selectMode) SetSelectMode(true);
    }

    private void SelectDone_Click(object sender, RoutedEventArgs e) => SetSelectMode(false);

    private void Library_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectionBar();

    private void UpdateSelectionBar()
    {
        int count = Library.SelectedItems.Count;
        bool show = count >= 2 || (_selectMode && count >= 1);
        SelectionBar.Visibility = Show(show);
        if (!show) return;

        var selected = SelectedItems();
        int videos = selected.Count(i => i.Kind == MediaKind.Video);
        SelectionText.Text = $"{count} selected";
        BarPlayTogether.Visibility = Show(videos >= 2);
        BarPlayTogether.Content = videos > MultiView.MaxTiles ? $"Play first {MultiView.MaxTiles} together" : $"Play {videos} together";
        BarUnhide.Visibility = Show(_viewKind == LibraryViewKind.Private);
    }

    private void BarPlayTogether_Click(object sender, RoutedEventArgs e)
    {
        var videos = SelectedItems().Where(i => i.Kind == MediaKind.Video).Take(MultiView.MaxTiles).ToList();
        if (videos.Count < 2)
        {
            SetStatus("Pick at least two videos to play together.");
            return;
        }
        _ = OpenMultiViewAsync(videos);
    }

    /// <summary>
    /// Pulls items into the private space. Lives only inside the private space, so nothing
    /// in the normal library ever hints that the private space exists.
    /// </summary>
    private void AddFromLibraryToPrivate()
    {
        if (!_unlocked) return;
        var candidates = _items.Where(i => !_index.Hidden.Contains(i.Id)).ToList();
        if (candidates.Count == 0)
        {
            SetStatus("Your library has nothing left to move.");
            return;
        }

        var picker = new LibraryPickerDialog(this, "Add to private space",
            "Tick the items to move into the private space. They disappear from the library.",
            candidates, "Move to private space");
        if (picker.ShowDialog() != true || picker.Picked.Count == 0) return;

        foreach (var item in picker.Picked) _index.Hidden.Add(item.Id);
        SaveIndex();
        RebuildSidebar();
        RefreshView();
        SetStatus($"Moved {Describe(picker.Picked.ToList())} to the private space.");
    }

    // =====================================================================
    // Multi-view: several videos at once
    // =====================================================================

    private async Task OpenMultiViewAsync(List<LibraryItem> videos)
    {
        SetSelectMode(false);
        Multi.Settings = _settings;
        await Multi.OpenAsync(videos);
        Multi.IsFullscreen = _fullscreen;
        SetStatus($"Watching {videos.Count} videos together");
    }

    private async void AddToMultiView()
    {
        int room = MultiView.MaxTiles - Multi.TileCount;
        if (room <= 0) return;

        var shownIds = Multi.ItemIds;
        var candidates = _view.Cast<LibraryItem>()
            .Where(i => i.Kind == MediaKind.Video && !shownIds.Contains(i.Id))
            .ToList();
        if (candidates.Count == 0)
        {
            Multi.Osd("No other videos in this view");
            return;
        }

        var picker = new LibraryPickerDialog(this, "Add videos",
            $"Pick up to {room} more video{(room == 1 ? "" : "s")}.", candidates, "Add", maxPicks: room);
        if (picker.ShowDialog() != true) return;
        foreach (var item in picker.Picked) await Multi.AddAsync(item);
    }

    private void CloseMultiView()
    {
        SetFullscreen(false);
        Multi.CloseAll();
        Multi.Visibility = Visibility.Collapsed;
        foreach (var item in _items) item.UpdateProgress(_settings);
        RefreshView();
        Library.Focus();
    }

    // =====================================================================
    // Import
    // =====================================================================

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        string patterns = string.Join(";", ProtienpoFormat.SupportedExtensions.Select(x => "*" + x));
        var dialog = new OpenFileDialog
        {
            Title = "Import into vault",
            Multiselect = true,
            Filter = $"Supported files|{patterns}|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            await ImportAsync(dialog.FileNames);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !_importing
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;

        var paths = new List<string>();
        foreach (string p in dropped)
        {
            if (Directory.Exists(p))
                paths.AddRange(Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories));
            else
                paths.Add(p);
        }
        await ImportAsync(paths);
    }

    private async Task ImportAsync(IEnumerable<string> paths)
    {
        if (_importing) return;

        var all = paths.ToList();
        var files = all.Where(p => File.Exists(p) && ProtienpoFormat.TryGetKind(p, out _)).ToList();
        int skipped = all.Count - files.Count;

        if (files.Count == 0)
        {
            SetStatus("No supported files to import.");
            return;
        }

        _importing = true;
        ImportButton.IsEnabled = false;
        ImportProgress.Value = 0;
        ImportProgress.Visibility = Visibility.Visible;

        // Importing while a collection/playlist (or the private space) is open puts the new items there too.
        ItemList? targetList = _viewName is null ? null
            : _viewKind == LibraryViewKind.Collection ? _index.FindCollection(_viewName)
            : _viewKind == LibraryViewKind.Playlist ? _index.FindPlaylist(_viewName)
            : null;
        bool intoPrivate = _viewKind == LibraryViewKind.Private && _unlocked;

        // Fingerprints of what's already in the vault (old items get one the first time it's needed).
        var known = new Dictionary<string, string>(); // fingerprint -> title
        foreach (var existing in _items)
            if (_index.Fingerprints.TryGetValue(existing.Id, out string? fp)) known.TryAdd(fp, existing.Title);
        var unfingerprinted = _items.Where(i => !_index.Fingerprints.ContainsKey(i.Id)).ToList();
        if (unfingerprinted.Count > 0)
        {
            SetStatus($"Checking {unfingerprinted.Count} existing item(s) for duplicates…");
            var computed = await Task.Run(() => unfingerprinted
                .Select(i => (Item: i, Fp: TryFingerprint(() => Fingerprint.OfVaultFile(i.Source))))
                .ToList());
            foreach (var (existing, fp) in computed)
            {
                if (fp is null) continue;
                _index.Fingerprints[existing.Id] = fp;
                known.TryAdd(fp, existing.Title);
            }
        }

        int imported = 0, failed = 0, duplicates = 0;
        string? lastDuplicate = null;
        for (int i = 0; i < files.Count; i++)
        {
            string path = files[i];
            int index = i;
            SetStatus($"Importing {i + 1} of {files.Count}: {Path.GetFileName(path)}");
            var progress = new Progress<double>(v => ImportProgress.Value = (index + v) / files.Count * 100);

            try
            {
                string? fingerprint = await Task.Run(() => TryFingerprint(() => Fingerprint.OfFile(path)));
                if (fingerprint is not null && known.TryGetValue(fingerprint, out string? sameAs))
                {
                    duplicates++;
                    lastDuplicate = $"{Path.GetFileName(path)} is already in the vault as \"{sameAs}\"";
                    continue;
                }

                // Heavy work (thumbnail + scrambling) stays off the UI thread.
                var item = await Task.Run(async () => new LibraryItem(await _vault.ImportAsync(path, progress)));
                if (fingerprint is not null)
                {
                    _index.Fingerprints[item.Id] = fingerprint;
                    known[fingerprint] = item.Title;
                }
                Track(item);
                targetList?.Items.Add(item.Id);
                if (targetList is not null) _viewSet.Add(item.Id);
                if (targetList is not null) _viewOrder[item.Id] = targetList.Items.Count - 1;
                if (intoPrivate) _index.Hidden.Add(item.Id);
                _items.Add(item);
                imported++;
                RefreshView();
            }
            catch (Exception ex)
            {
                failed++;
                System.Diagnostics.Debug.WriteLine($"Import failed for {path}: {ex}");
            }
        }

        SaveIndex();
        RebuildSidebar();

        _importing = false;
        ImportButton.IsEnabled = true;
        ImportProgress.Visibility = Visibility.Collapsed;

        var summary = $"Imported {imported} file{(imported == 1 ? "" : "s")}";
        if (failed > 0) summary += $", {failed} failed";
        if (duplicates > 0) summary += $", {duplicates} skipped as duplicate{(duplicates == 1 ? "" : "s")}";
        if (skipped > 0) summary += $", {skipped} skipped (unsupported)";
        summary += ". Originals were left untouched.";
        if (duplicates == 1 && lastDuplicate is not null) summary += $" ({lastDuplicate})";
        SetStatus(summary);
    }

    // =====================================================================
    // Opening items
    // =====================================================================

    private void Library_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(Library, source) is ListBoxItem { Content: LibraryItem item })
            OpenItem(item);
    }

    private void OpenItem(LibraryItem item)
    {
        StopHoverPreview();
        switch (item.Kind)
        {
            case MediaKind.Image when item.Source.Extension == ".gif":
                PlayItem(item, loop: true); // animated
                break;
            case MediaKind.Image:
                var images = _view.Cast<LibraryItem>().Where(i => i.Kind == MediaKind.Image).ToList();
                ImageView.Open(images, item);
                ImageView.IsFullscreen = _fullscreen;
                SetStatus($"Viewing {item.Title}");
                break;
            case MediaKind.Video:
            case MediaKind.Audio:
                PlayItem(item);
                break;
            default:
                _ = DocView.OpenAsync(item.Source);
                SetStatus($"Opened {item.Title}");
                break;
        }
    }

    private void PlayItem(LibraryItem item, bool loop = false)
    {
        _nowPlaying = item;
        _ = Player.OpenAsync(item.Source, loop);
        Player.IsFullscreen = _fullscreen;
        SetStatus($"Playing {item.Title}");
    }

    /// <summary>Next / previous video or audio in the order currently shown.</summary>
    private void PlayAdjacent(int direction)
    {
        if (_nowPlaying?.Kind == MediaKind.Image)
        {
            // A GIF/WebP opened from the image viewer: step through images instead.
            if (ImageView.Visibility == Visibility.Visible)
            {
                ClosePlayer();
                ImageView.HandleKey(direction > 0 ? Key.Right : Key.Left);
            }
            return;
        }

        var playable = _view.Cast<LibraryItem>()
            .Where(i => i.Kind is MediaKind.Video or MediaKind.Audio)
            .ToList();
        int index = _nowPlaying is null ? -1 : playable.IndexOf(_nowPlaying);
        int target = index + direction;

        if (target < 0 || target >= playable.Count)
        {
            Player.Osd(direction > 0 ? "End of list" : "Start of list");
            return;
        }

        Library.SelectedItem = playable[target];
        PlayItem(playable[target]);
    }

    private void ClosePlayer()
    {
        bool backToImages = ImageView.Visibility == Visibility.Visible;
        if (!backToImages) SetFullscreen(false);
        Player.IsFullscreen = false;
        Player.Stop();
        Player.Visibility = Visibility.Collapsed;
        _nowPlaying = null;

        foreach (var item in _items) item.UpdateProgress(_settings);
        if (_viewKind == LibraryViewKind.Continue) ApplySort();
        RefreshView();
        RebuildSidebar();

        if (backToImages) ImageView.Focus();
        else Library.Focus();
    }

    private void CloseImageViewer()
    {
        SetFullscreen(false);
        if (ImageView.Current is { } last) Library.SelectedItem = last;
        ImageView.Close();
        ImageView.Visibility = Visibility.Collapsed;
        Library.Focus();
    }

    private void CloseDocument()
    {
        DocView.Close();
        DocView.Visibility = Visibility.Collapsed;
        Library.Focus();
    }

    private void SetFullscreen(bool on)
    {
        if (on != _fullscreen)
        {
            _fullscreen = on;
            if (on)
            {
                _windowStateBeforeFullscreen = WindowState;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; // re-maximize to cover the taskbar
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                ResizeMode = ResizeMode.CanResize;
                WindowState = _windowStateBeforeFullscreen;
            }
        }

        Player.IsFullscreen = on && Player.Visibility == Visibility.Visible;
        ImageView.IsFullscreen = on && ImageView.Visibility == Visibility.Visible;
        Multi.IsFullscreen = on && Multi.Visibility == Visibility.Visible;
    }

    // =====================================================================
    // Keyboard and mouse
    // =====================================================================

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Multi.Visibility == Visibility.Visible && Player.Visibility != Visibility.Visible)
        {
            if (Multi.HandleKey(e.Key)) e.Handled = true;
            return;
        }

        if (Player.Visibility == Visibility.Visible)
        {
            if (Player.HandleKey(e.Key)) e.Handled = true;
            return;
        }

        if (DocView.Visibility == Visibility.Visible)
        {
            if (DocView.HandleKey(e.Key)) e.Handled = true;
            return; // other keys scroll the document
        }

        if (ImageView.Visibility == Visibility.Visible)
        {
            if (ImageView.HandleKey(e.Key)) e.Handled = true;
            return;
        }

        // Secret key sequence (default ↑↑↓↓←→←→BA) opens / locks the private space.
        // Nothing in the UI hints at it, and it isn't watched while typing in the search box.
        if (Keyboard.FocusedElement is not TextBox
            && _secret.Push(e.Key) is { } recent
            && _index.MatchesCode(recent, SecretCode.Default))
        {
            _secret.Reset();
            TogglePrivateSpace();
            e.Handled = true;
            return;
        }

        if (!Library.IsKeyboardFocusWithin || Library.SelectedItem is not LibraryItem item) return;
        switch (e.Key)
        {
            case Key.Enter:
                OpenItem(item);
                e.Handled = true;
                break;
            case Key.F2:
                _ = RenameAsync(item);
                e.Handled = true;
                break;
            case Key.S when Keyboard.Modifiers == ModifierKeys.None:
                ToggleFavorites(SelectedItems());
                e.Handled = true;
                break;
            case Key.Delete:
                DeleteItems(SelectedItems());
                e.Handled = true;
                break;
        }
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Player.Visibility != Visibility.Visible || Player.IsFlyoutOpen) return;
        Player.ChangeVolume(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    // =====================================================================
    // Right-click menu on cards
    // =====================================================================

    private List<LibraryItem> SelectedItems() => Library.SelectedItems.Cast<LibraryItem>().ToList();

    private static string Describe(List<LibraryItem> items) =>
        items.Count == 1 ? $"\"{items[0].Title}\"" : $"{items.Count} items";

    private void Library_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Only show the menu when the right-click was on a card.
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(Library, source) is not ListBoxItem container
            || container.Content is not LibraryItem)
        {
            e.Handled = true;
            return;
        }

        // Right-clicking outside the current selection selects just that card.
        if (!container.IsSelected)
        {
            Library.SelectedItems.Clear();
            container.IsSelected = true;
        }

        var selected = SelectedItems();
        bool single = selected.Count == 1;
        bool idle = !_importing;
        bool inPlaylist = _viewKind == LibraryViewKind.Playlist;

        MenuRename.IsEnabled = idle && single;
        MenuExport.IsEnabled = idle;
        MenuExport.Header = single ? "Export original…" : $"Export {selected.Count} originals to a folder…";
        MenuDelete.IsEnabled = idle;
        MenuDelete.Header = single ? "Delete from vault…" : $"Delete {selected.Count} items from vault…";
        MenuThumbnail.IsEnabled = idle && selected.Any(CanHaveThumbnail);

        MenuRemoveCollection.Visibility = Show(_viewKind == LibraryViewKind.Collection);
        MenuRemovePlaylist.Visibility = Show(inPlaylist);
        MenuMoveUp.Visibility = Show(inPlaylist && single);
        MenuMoveDown.Visibility = Show(inPlaylist && single);
        MenuForget.Visibility = Show(_viewKind == LibraryViewKind.Continue);
        MenuFavorite.Header = selected.All(i => i.IsFavorite) ? "Remove from favourites" : "Add to favourites";
        MenuPlayTogether.Visibility = Show(selected.Count(i => i.Kind == MediaKind.Video) >= 2);
        MenuUnhide.Visibility = Show(_viewKind == LibraryViewKind.Private);
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Library.SelectedItem is LibraryItem item) OpenItem(item);
    }

    private async void MenuRename_Click(object sender, RoutedEventArgs e) => await RenameAsync(Library.SelectedItem as LibraryItem);
    private void MenuDelete_Click(object sender, RoutedEventArgs e) => DeleteItems(SelectedItems());
    private void MenuAddCollection_Click(object sender, RoutedEventArgs e) => AddSelectionToList(playlists: false);
    private void MenuAddPlaylist_Click(object sender, RoutedEventArgs e) => AddSelectionToList(playlists: true);
    private void MenuRemoveCollection_Click(object sender, RoutedEventArgs e) => RemoveSelectionFromCurrentList();
    private void MenuRemovePlaylist_Click(object sender, RoutedEventArgs e) => RemoveSelectionFromCurrentList();
    private void MenuMoveUp_Click(object sender, RoutedEventArgs e) => MoveInPlaylist(-1);
    private void MenuMoveDown_Click(object sender, RoutedEventArgs e) => MoveInPlaylist(1);
    private void MenuUnhide_Click(object sender, RoutedEventArgs e) => SetHidden(false);

    private void MenuForget_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in SelectedItems())
        {
            _settings.Positions.Remove(item.Id);
            _settings.Durations.Remove(item.Id);
            item.UpdateProgress(_settings);
        }
        _settings.Save();
        RefreshView();
        RebuildSidebar();
    }

    private async Task RenameAsync(LibraryItem? item)
    {
        if (item is null || _importing) return;

        var dialog = new InputDialog(this, "Rename", "New name", item.Title, "Rename");
        if (dialog.ShowDialog() != true || dialog.Value == item.Title) return;
        string newTitle = dialog.Value;

        await RunBusyAsync("Renaming…", async () =>
        {
            var file = await Task.Run(() => _vault.RenameAsync(item.Source, newTitle));
            ReplaceItem(item, await Task.Run(() => new LibraryItem(file)));
            SetStatus($"Renamed to {newTitle}.");
        });
    }

    private async void MenuExport_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedItems();
        if (items.Count == 1) await ExportFileAsync(items[0].Source);
        else if (items.Count > 1) await ExportManyAsync(items);
    }

    /// <summary>Asks where to save, then writes the original, un-scrambled file there.</summary>
    private async Task ExportFileAsync(ProtienpoFile file)
    {
        if (_importing) return;

        string extension = Path.GetExtension(file.OriginalName);
        var dialog = new SaveFileDialog
        {
            Title = "Export original file",
            FileName = SafeFileName(file.OriginalName),
            Filter = extension.Length > 0 ? $"{extension.TrimStart('.').ToUpperInvariant()} file|*{extension}|All files|*.*" : "All files|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        string destination = dialog.FileName;

        await RunBusyAsync($"Exporting {file.Title}…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            var progress = new Progress<double>(v => ImportProgress.Value = v * 100);
            await Task.Run(() => _vault.ExportAsync(file, destination, progress));
            SetStatus($"Exported to {destination}");
        });
    }

    private async Task ExportManyAsync(List<LibraryItem> items)
    {
        if (_importing) return;

        var dialog = new OpenFolderDialog { Title = $"Export {items.Count} originals to…" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;

        await RunBusyAsync($"Exporting {items.Count} files…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            for (int i = 0; i < items.Count; i++)
            {
                var file = items[i].Source;
                SetStatus($"Exporting {i + 1} of {items.Count}: {file.Title}");
                string destination = UniquePath(folder, SafeFileName(file.OriginalName));
                int done = i;
                var progress = new Progress<double>(v => ImportProgress.Value = (done + v) / items.Count * 100);
                await Task.Run(() => _vault.ExportAsync(file, destination, progress));
            }
            SetStatus($"Exported {items.Count} files to {folder}");
        });
    }

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static string UniquePath(string folder, string fileName)
    {
        string path = Path.Combine(folder, fileName);
        string stem = Path.GetFileNameWithoutExtension(fileName), extension = Path.GetExtension(fileName);
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem} ({n}){extension}");
        return path;
    }

    private async void MenuThumbnail_Click(object sender, RoutedEventArgs e)
    {
        var items = SelectedItems().Where(CanHaveThumbnail).ToList();
        if (items.Count == 0) return;
        await MakeThumbnailsAsync(items);
    }

    private void DeleteItems(List<LibraryItem> items)
    {
        if (items.Count == 0 || _importing) return;

        var answer = MessageBox.Show(this,
            $"Delete {Describe(items)} from the vault?\n\nThe vault copy is removed for good. Your original files, if you still have them, aren't touched.",
            "Delete from vault", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        int deleted = 0;
        foreach (var item in items)
        {
            try
            {
                _vault.Delete(item.Source);
                _index.Forget(item.Id);
                _settings.Positions.Remove(item.Id);
                _settings.Durations.Remove(item.Id);
                _settings.LastPlayed.Remove(item.Id);
                _items.Remove(item);
                deleted++;
            }
            catch (Exception ex)
            {
                SetStatus($"Couldn't delete {item.Title}: {ex.Message}");
            }
        }

        SaveIndex();
        _settings.Save();
        RefreshView();
        RebuildSidebar();
        if (deleted == items.Count) SetStatus($"Deleted {Describe(items)}.");
    }

    // =====================================================================
    // "More" menu
    // =====================================================================

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        MenuHoverPreview.Header = _settings.HoverPreviews ? "Hover previews: on" : "Hover previews: off";
        menu.PlacementTarget = MoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void Themes_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ThemesDialog(this, _settings.Theme, name =>
        {
            _settings.Theme = name;
            _settings.Save();
        });
        dialog.ShowDialog();
    }

    private async void GenerateThumbnails_Click(object sender, RoutedEventArgs e)
    {
        var missing = _items.Where(i => !i.HasThumbnail && CanHaveThumbnail(i)
                                        && (_unlocked || !_index.Hidden.Contains(i.Id))).ToList();
        if (missing.Count == 0)
        {
            SetStatus("Every item already has a thumbnail.");
            return;
        }
        await MakeThumbnailsAsync(missing);
    }

    private async Task MakeThumbnailsAsync(List<LibraryItem> items)
    {
        await RunBusyAsync("Making thumbnails…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            int done = 0, made = 0;
            foreach (var item in items)
            {
                SetStatus($"Making thumbnails {done + 1} of {items.Count}: {item.Title}");
                var file = await Task.Run(() => _vault.RegenerateThumbnailAsync(item.Source));
                if (file is not null)
                {
                    ReplaceItem(item, await Task.Run(() => new LibraryItem(file)));
                    made++;
                }
                done++;
                ImportProgress.Value = done * 100.0 / items.Count;
            }

            string summary = $"Made {made} of {items.Count} thumbnail{(items.Count == 1 ? "" : "s")}.";
            if (made < items.Count) summary += " The rest have no picture (for example audio without cover art).";
            SetStatus(summary);
        });
    }

    private void OpenVaultFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", $"\"{_vault.Root}\"");
        }
        catch (Exception ex)
        {
            SetStatus("Couldn't open the folder: " + ex.Message);
        }
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static bool CanHaveThumbnail(LibraryItem item) =>
        item.Kind != MediaKind.Document || item.Source.IsPdf;

    private void ReplaceItem(LibraryItem oldItem, LibraryItem newItem)
    {
        int index = _items.IndexOf(oldItem);
        if (index < 0) return;
        newItem.UpdateProgress(_settings);
        Track(newItem);
        _items[index] = newItem;
        if (ReferenceEquals(_nowPlaying, oldItem)) _nowPlaying = newItem;
        Library.SelectedItem = newItem;
        RefreshView();
    }

    /// <summary>Runs one long task at a time (shares the lock with import) and reports failures.</summary>
    private async Task RunBusyAsync(string status, Func<Task> work)
    {
        if (_importing) return;
        _importing = true;
        ImportButton.IsEnabled = false;
        SetStatus(status);
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            SetStatus("Something went wrong: " + ex.Message);
        }
        finally
        {
            _importing = false;
            ImportButton.IsEnabled = true;
            ImportProgress.Visibility = Visibility.Collapsed;
        }
    }

    private static string? TryFingerprint(Func<string> compute)
    {
        try { return compute(); }
        catch { return null; } // unreadable file: import it anyway, just without the duplicate check
    }

    // ---------- Favourites ----------

    /// <summary>Sets an item's star from the index and saves whenever the star is clicked.</summary>
    private void Track(LibraryItem item)
    {
        item.IsFavorite = _index.Favorites.Contains(item.Id);
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LibraryItem.IsFavorite)) return;
            bool changed = item.IsFavorite ? _index.Favorites.Add(item.Id) : _index.Favorites.Remove(item.Id);
            if (!changed) return;
            SaveIndex();
            RebuildSidebar();
            if (_viewKind == LibraryViewKind.Favorites) RefreshView();
        };
    }

    private void MenuFavorite_Click(object sender, RoutedEventArgs e) => ToggleFavorites(SelectedItems());

    private void ToggleFavorites(List<LibraryItem> items)
    {
        if (items.Count == 0) return;
        bool makeFavorite = !items.All(i => i.IsFavorite);
        foreach (var item in items) item.IsFavorite = makeFavorite;
        SetStatus(makeFavorite ? $"Added {Describe(items)} to favourites." : $"Removed {Describe(items)} from favourites.");
    }

    // ---------- Hover previews ----------

    private void Library_MouseMove(object sender, MouseEventArgs e)
    {
        LibraryItem? item = e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(Library, source) is ListBoxItem { Content: LibraryItem hovered }
            ? hovered : null;
        if (ReferenceEquals(item, _hoverItem)) return;

        StopHoverPreview();
        if (item is null || item.Kind != MediaKind.Video || !_settings.HoverPreviews) return;
        _hoverItem = item;
        _hoverDelay.Start(); // only preview if the pointer rests on the card for a moment
    }

    private void Library_MouseLeave(object sender, MouseEventArgs e) => StopHoverPreview();

    private async Task StartHoverPreviewAsync(LibraryItem item)
    {
        if (_previewCache.TryGetValue(item.Id, out var cached) && cached.Count > 0)
        {
            TouchPreview(item.Id);
            BeginPreviewCycle(item);
            return;
        }

        _hoverCts?.Cancel();
        var cts = new CancellationTokenSource();
        _hoverCts = cts;
        var frames = new List<BitmapSource>();
        string url = ProtienpoProtocol.UrlFor(item.Source);

        await Task.Run(() => MpvThumbnailer.CaptureFrames(url, PreviewPoints, 320, cts.Token, frame =>
            Dispatcher.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested) return;
                frames.Add(frame);
                if (frames.Count == 1 && ReferenceEquals(_hoverItem, item)) BeginPreviewCycle(item, frames);
            })));

        if (cts.IsCancellationRequested || frames.Count == 0) return;
        _previewCache[item.Id] = frames;
        TouchPreview(item.Id);
    }

    private List<BitmapSource>? _cycleFrames;

    private void BeginPreviewCycle(LibraryItem item, List<BitmapSource>? frames = null)
    {
        _cycleFrames = frames ?? _previewCache.GetValueOrDefault(item.Id);
        if (_cycleFrames is null || _cycleFrames.Count == 0) return;
        _hoverFrame = 0;
        item.PreviewFrame = _cycleFrames[0];
        _hoverCycle.Start();
    }

    private void ShowNextPreviewFrame()
    {
        if (_hoverItem is null || _cycleFrames is null || _cycleFrames.Count == 0)
        {
            _hoverCycle.Stop();
            return;
        }
        _hoverFrame = (_hoverFrame + 1) % _cycleFrames.Count;
        _hoverItem.PreviewFrame = _cycleFrames[_hoverFrame];
    }

    private void StopHoverPreview()
    {
        _hoverDelay.Stop();
        _hoverCycle.Stop();
        _hoverCts?.Cancel();
        _hoverCts = null;
        _cycleFrames = null;
        if (_hoverItem is not null) _hoverItem.PreviewFrame = null;
        _hoverItem = null;
    }

    private void TouchPreview(string id)
    {
        _previewOrder.Remove(id);
        _previewOrder.AddFirst(id);
        while (_previewOrder.Count > PreviewCacheSize)
        {
            _previewCache.Remove(_previewOrder.Last!.Value);
            _previewOrder.RemoveLast();
        }
    }

    private void ClearPreviewCache()
    {
        _previewCache.Clear();
        _previewOrder.Clear();
    }

    private void HoverPreviewToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.HoverPreviews = !_settings.HoverPreviews;
        _settings.Save();
        if (!_settings.HoverPreviews)
        {
            StopHoverPreview();
            ClearPreviewCache();
        }
        SetStatus(_settings.HoverPreviews ? "Hover previews on." : "Hover previews off.");
    }

    // ---------- Backup and restore ----------

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;
        var dialog = new SaveFileDialog
        {
            Title = "Back up vault",
            FileName = $"PlayerPo backup {DateTime.Now:yyyy-MM-dd}{VaultBackup.Extension}",
            Filter = $"Player Po backup|*{VaultBackup.Extension}",
        };
        if (dialog.ShowDialog(this) != true) return;
        string destination = dialog.FileName;
        if (Path.GetDirectoryName(Path.GetFullPath(destination))!.StartsWith(Path.GetFullPath(_vault.Root), StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("Choose a folder outside the vault for the backup.");
            return;
        }

        _settings.Save();
        SaveIndex();
        await RunBusyAsync("Backing up the vault…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            var progress = new Progress<double>(v => ImportProgress.Value = v * 100);
            var result = await Task.Run(() => VaultBackup.Create(_vault.Root, AppSettings.FilePath, destination, progress));
            SetStatus($"Backed up {result.Items} item{(result.Items == 1 ? "" : "s")} ({LibraryItem.FormatSize(result.Bytes)}) to {destination}. Everything inside stays scrambled.");
        });
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;
        var dialog = new OpenFileDialog
        {
            Title = "Restore from backup",
            Filter = $"Player Po backup|*{VaultBackup.Extension}|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;
        string source = dialog.FileName;

        await RunBusyAsync("Restoring from backup…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            var progress = new Progress<double>(v => ImportProgress.Value = v * 100);
            var result = await Task.Run(() => VaultBackup.Restore(source, _vault.Root, progress));

            // Merge collections, playlists, private / favourite marks and fingerprints.
            if (result.IndexBytes is not null && LibraryIndex.FromBytes(result.IndexBytes) is { } restored)
                _index.MergeFrom(restored);
            SaveIndex();

            // Resume points the current settings don't have yet.
            if (result.SettingsJson is not null)
            {
                try
                {
                    var restoredSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(result.SettingsJson);
                    if (restoredSettings is not null)
                    {
                        foreach (var (id, value) in restoredSettings.Positions ?? new()) _settings.Positions.TryAdd(id, value);
                        foreach (var (id, value) in restoredSettings.Durations ?? new()) _settings.Durations.TryAdd(id, value);
                        foreach (var (id, value) in restoredSettings.LastPlayed ?? new()) _settings.LastPlayed.TryAdd(id, value);
                        _settings.Save();
                    }
                }
                catch
                {
                    // Settings are a bonus; the media is what matters.
                }
            }

            _items.Clear();
            await LoadLibraryAsync();
            SetStatus($"Restored {result.Added} item{(result.Added == 1 ? "" : "s")}"
                      + (result.AlreadyThere > 0 ? $", {result.AlreadyThere} already in the vault" : "")
                      + ". Nothing was overwritten.");
        });
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
