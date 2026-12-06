using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PlayerPo.Core;
using PlayerPo.Core.Mpv;

namespace PlayerPo.UI;

/// <summary>
/// Several videos at once, each in its own tile with its own libmpv instance.
/// One tile is "active": it has the sound (unless Hear all is on) and the seek bar / volume act on it.
/// Click a tile's title bar (or press 1-9) to make it active.
/// </summary>
public partial class MultiView : UserControl
{
    public const int MaxTiles = 9;
    private static readonly string[] Layouts = { "Grid", "Columns", "Rows", "Focus" };

    private readonly List<Tile> _tiles = new();
    private readonly DispatcherTimer _timer;
    private Tile? _active;
    private string _layout = "Grid";
    private bool _hearAll;
    private bool _dragging;
    private bool _updating;
    private bool _isFullscreen;

    public MultiView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => RefreshUi();
    }

    public event EventHandler? CloseRequested;
    public event EventHandler? FullscreenToggleRequested;
    public event EventHandler? AddRequested;

    public AppSettings Settings { get; set; } = new();
    public int TileCount => _tiles.Count;
    public HashSet<string> ItemIds => _tiles.Select(t => t.Item.Id).ToHashSet();

    public bool IsFullscreen
    {
        get => _isFullscreen;
        set
        {
            _isFullscreen = value;
            Header.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            FullscreenButton.Content = value ? "" : "";
        }
    }

    private sealed class Tile
    {
        public Tile(LibraryItem item) => Item = item;
        public LibraryItem Item { get; }
        public Border Frame { get; set; } = null!;
        public VideoHost Host { get; set; } = null!;
        public TextBlock Number { get; set; } = null!;
        public TextBlock Title { get; set; } = null!;
        public TextBlock Speaker { get; set; } = null!;
        public MpvPlayer? Player { get; set; }
    }

    // =====================================================================
    // Open / add / remove
    // =====================================================================

    public async Task OpenAsync(IEnumerable<LibraryItem> videos)
    {
        CloseAll();
        Visibility = Visibility.Visible;
        foreach (var video in videos.Take(MaxTiles)) await AddAsync(video);
        if (_tiles.Count > 0) SetActive(_tiles[0]);
        _timer.Start();
        Focus();
    }

    public async Task AddAsync(LibraryItem item)
    {
        if (_tiles.Count >= MaxTiles || _tiles.Any(t => t.Item.Id == item.Id)) return;

        var tile = BuildTile(item);
        _tiles.Add(tile);
        Relayout();
        UpdateHeader();

        // The tile's video window must exist before mpv attaches to it.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        if (!_tiles.Contains(tile)) return; // closed meanwhile

        if (tile.Host.VideoHandle == IntPtr.Zero)
        {
            tile.Title.Text = item.Title + "  (video surface not ready)";
            return;
        }

        try
        {
            var player = new MpvPlayer(tile.Host.VideoHandle);
            tile.Player = player;
            player.SetVolume(Math.Min(Settings.Volume, 100));
            player.SetProperty("start", "none");
            player.SetProperty("mute", "yes"); // ApplyAudio decides who's heard
            player.Load(ProtienpoProtocol.UrlFor(item.Source));
            player.SetPause(false);
        }
        catch (Exception ex)
        {
            tile.Title.Text = $"{item.Title}  (couldn't start: {ex.Message})";
        }

        if (_active is null) SetActive(tile);
        ApplyAudio();
    }

    private Tile BuildTile(LibraryItem item)
    {
        var tile = new Tile(item);

        tile.Number = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        tile.Speaker = new TextBlock
        {
            Text = "",
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 12,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        tile.Speaker.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        tile.Title = new TextBlock
        {
            Text = item.Title,
            FontSize = 12,
            Margin = new Thickness(8, 0, 4, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var close = new Button
        {
            Content = "",
            Style = (Style)FindResource("IconButton"),
            FontSize = 10,
            Height = 24,
            MinWidth = 24,
            Padding = new Thickness(0),
            ToolTip = "Close this video (Delete)",
        };
        close.Click += (_, _) => RemoveTile(tile);

        var header = new DockPanel { Height = 28, LastChildFill = true, Cursor = Cursors.Hand, ToolTip = "Click: make active (sound + controls). Double-click: focus layout." };
        header.SetResourceReference(Panel.BackgroundProperty, "SurfaceBrush");
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(tile.Number, Dock.Left);
        DockPanel.SetDock(tile.Speaker, Dock.Left);
        header.Children.Add(close);
        header.Children.Add(tile.Number);
        header.Children.Add(tile.Speaker);
        header.Children.Add(tile.Title);
        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && FindParent<Button>(source) is not null) return;
            SetActive(tile);
            if (e.ClickCount == 2) SetLayout("Focus");
            e.Handled = true;
        };

        tile.Host = new VideoHost();
        var inner = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        inner.Children.Add(header);
        inner.Children.Add(tile.Host);

        tile.Frame = new Border
        {
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Margin = new Thickness(2),
            Child = inner,
        };
        TileGrid.Children.Add(tile.Frame);
        return tile;
    }

    private void RemoveTile(Tile tile)
    {
        tile.Player?.Dispose(); // mpv first, then its window
        tile.Player = null;
        TileGrid.Children.Remove(tile.Frame);
        tile.Host.Dispose();
        int index = _tiles.IndexOf(tile);
        _tiles.Remove(tile);

        if (_tiles.Count == 0)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (ReferenceEquals(_active, tile)) SetActive(_tiles[Math.Min(index, _tiles.Count - 1)]);
        Relayout();
        UpdateHeader();
    }

    /// <summary>Stops every video and frees all players. Call when leaving the view or closing the app.</summary>
    public void CloseAll()
    {
        _timer.Stop();
        foreach (var tile in _tiles)
        {
            tile.Player?.Dispose();
            tile.Player = null;
        }
        TileGrid.Children.Clear();
        foreach (var tile in _tiles) tile.Host.Dispose();
        _tiles.Clear();
        TileGrid.RowDefinitions.Clear();
        TileGrid.ColumnDefinitions.Clear();
        _active = null;
    }

    private void UpdateHeader()
    {
        TitleText.Text = $"Watching {_tiles.Count} together";
        AddButton.IsEnabled = _tiles.Count < MaxTiles;
        for (int i = 0; i < _tiles.Count; i++) _tiles[i].Number.Text = (i + 1).ToString();
    }

    // =====================================================================
    // Active tile, audio, layout
    // =====================================================================

    private void SetActive(Tile tile)
    {
        _active = tile;
        foreach (var t in _tiles)
        {
            if (ReferenceEquals(t, tile)) t.Frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            else t.Frame.BorderBrush = Brushes.Transparent;
        }
        ApplyAudio();
        if (_layout == "Focus") Relayout();

        _updating = true;
        if (tile.Player is { } player) VolumeSlider.Value = Math.Min(player.Volume, 150);
        _updating = false;
    }

    private void ApplyAudio()
    {
        foreach (var t in _tiles)
        {
            bool heard = _hearAll || ReferenceEquals(t, _active);
            t.Player?.SetProperty("mute", heard ? "no" : "yes");
            t.Speaker.Visibility = heard ? Visibility.Visible : Visibility.Collapsed;
        }
        HearAllButton.Content = _hearAll ? "Hear active only" : "Hear all";
    }

    private void SetLayout(string layout)
    {
        // Checking the chip runs Layout_Checked, which relayouts.
        var chip = layout switch { "Columns" => LayoutColumns, "Rows" => LayoutRows, "Focus" => LayoutFocus, _ => LayoutGrid };
        if (chip.IsChecked == true) Relayout();
        else chip.IsChecked = true;
    }

    private void Layout_Checked(object sender, RoutedEventArgs e)
    {
        _layout = (sender as FrameworkElement)?.Tag as string ?? "Grid";
        if (TileGrid is not null) Relayout(); // also fires during InitializeComponent
    }

    private void Relayout()
    {
        TileGrid.RowDefinitions.Clear();
        TileGrid.ColumnDefinitions.Clear();
        int n = _tiles.Count;
        if (n == 0) return;

        void Place(Tile tile, int row, int column, int rowSpan = 1, int columnSpan = 1)
        {
            Grid.SetRow(tile.Frame, row);
            Grid.SetColumn(tile.Frame, column);
            Grid.SetRowSpan(tile.Frame, rowSpan);
            Grid.SetColumnSpan(tile.Frame, columnSpan);
        }
        void Rows(int count) { for (int i = 0; i < count; i++) TileGrid.RowDefinitions.Add(new RowDefinition()); }
        void Columns(int count) { for (int i = 0; i < count; i++) TileGrid.ColumnDefinitions.Add(new ColumnDefinition()); }

        if (_layout == "Columns")
        {
            Rows(1);
            Columns(n);
            for (int i = 0; i < n; i++) Place(_tiles[i], 0, i);
        }
        else if (_layout == "Rows")
        {
            Rows(n);
            Columns(1);
            for (int i = 0; i < n; i++) Place(_tiles[i], i, 0);
        }
        else if (_layout == "Focus" && n > 1)
        {
            // Active video takes three quarters of the width; the others stack on the right.
            var active = _active ?? _tiles[0];
            TileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            TileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Rows(n - 1);
            Place(active, 0, 0, rowSpan: n - 1);
            int row = 0;
            foreach (var tile in _tiles.Where(t => !ReferenceEquals(t, active))) Place(tile, row++, 1);
        }
        else
        {
            // Even grid; the last row's final tile stretches to fill any gap.
            int columns = (int)Math.Ceiling(Math.Sqrt(n));
            int rows = (int)Math.Ceiling(n / (double)columns);
            Rows(rows);
            Columns(columns);
            for (int i = 0; i < n; i++)
            {
                int span = i == n - 1 ? columns - i % columns : 1;
                Place(_tiles[i], i / columns, i % columns, columnSpan: span);
            }
        }
    }

    // =====================================================================
    // Controls
    // =====================================================================

    private void RefreshUi()
    {
        if (_active?.Player is not { } player) return;

        double duration = player.Duration, position = player.TimePos;
        _updating = true;
        SeekSlider.Maximum = duration > 0 ? duration : 1;
        if (!_dragging) SeekSlider.Value = Math.Clamp(position, 0, SeekSlider.Maximum);
        _updating = false;

        if (!_dragging) PositionText.Text = FormatTime(position);
        DurationText.Text = FormatTime(duration);
        PlayPauseButton.Content = player.Paused || player.EofReached ? "" : "";
        PlayAllButton.Content = AnyPlaying() ? "Pause all" : "Play all";
    }

    private bool AnyPlaying() => _tiles.Any(t => t.Player is { Paused: false, EofReached: false });

    private static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    private void ToggleActive()
    {
        if (_active?.Player is not { } player) return;
        if (player.EofReached)
        {
            player.SeekAbsolute(0);
            player.SetPause(false);
        }
        else player.TogglePause();
    }

    private void PlayPauseAll()
    {
        bool pause = AnyPlaying();
        foreach (var tile in _tiles) tile.Player?.SetPause(pause);
        Osd(pause ? "All paused" : "All playing");
    }

    private void SyncToActive()
    {
        if (_active?.Player is not { } source) return;
        double time = source.TimePos;
        foreach (var tile in _tiles.Where(t => !ReferenceEquals(t, _active))) tile.Player?.SeekAbsolute(time);
        Osd($"All synced to {FormatTime(time)}");
    }

    public void Osd(string text) => _active?.Player?.ShowText(text);

    /// <summary>Keyboard shortcuts routed from the main window. Returns true if handled.</summary>
    public bool HandleKey(Key key)
    {
        if ((key >= Key.D1 && key <= Key.D9) || (key >= Key.NumPad1 && key <= Key.NumPad9))
        {
            int index = key >= Key.NumPad1 ? key - Key.NumPad1 : key - Key.D1;
            if (index < _tiles.Count) SetActive(_tiles[index]);
            return true;
        }

        switch (key)
        {
            case Key.Space: ToggleActive(); return true;
            case Key.P: PlayPauseAll(); return true;
            case Key.S: SyncToActive(); return true;
            case Key.H: _hearAll = !_hearAll; ApplyAudio(); return true;
            case Key.L: SetLayout(Layouts[(Array.IndexOf(Layouts, _layout) + 1) % Layouts.Length]); return true;
            case Key.Tab:
                if (_tiles.Count > 0 && _active is not null)
                    SetActive(_tiles[(_tiles.IndexOf(_active) + 1) % _tiles.Count]);
                return true;
            case Key.Left: _active?.Player?.CommandString("osd-msg-bar seek -5"); return true;
            case Key.Right: _active?.Player?.CommandString("osd-msg-bar seek 5"); return true;
            case Key.Up: _active?.Player?.CommandString("osd-msg add volume 5"); return true;
            case Key.Down: _active?.Player?.CommandString("osd-msg add volume -5"); return true;
            case Key.A: AddRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Delete: if (_active is not null) RemoveTile(_active); return true;
            case Key.F: FullscreenToggleRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Escape:
                if (IsFullscreen) FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void Add_Click(object sender, RoutedEventArgs e) => AddRequested?.Invoke(this, EventArgs.Empty);
    private void PlayAll_Click(object sender, RoutedEventArgs e) => PlayPauseAll();
    private void Sync_Click(object sender, RoutedEventArgs e) => SyncToActive();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => ToggleActive();
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);

    private void HearAll_Click(object sender, RoutedEventArgs e)
    {
        _hearAll = !_hearAll;
        ApplyAudio();
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        PositionText.Text = FormatTime(e.NewValue);
        if (!_dragging) _active?.Player?.SeekAbsolute(e.NewValue);
    }

    private void Seek_DragStarted(object sender, DragStartedEventArgs e) => _dragging = true;

    private void Seek_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _dragging = false;
        _active?.Player?.SeekAbsolute(SeekSlider.Value);
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        _active?.Player?.SetVolume(e.NewValue);
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (DependencyObject? current = child; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is T match) return match;
        return null;
    }
}
