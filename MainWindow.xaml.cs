using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PlayerPo.Core;
using PlayerPo.Core.Mpv;
using PlayerPo.UI;

namespace PlayerPo;

public partial class MainWindow : Window
{
    private readonly Vault _vault = Vault.Default();
    private readonly AppSettings _settings = AppSettings.Load();
    private LibraryItem? _nowPlaying;
    private readonly ObservableCollection<LibraryItem> _items = new();
    private readonly ICollectionView _view;

    private MediaKind? _kindFilter;
    private string _search = "";
    private bool _importing;
    private bool _fullscreen;
    private WindowState _windowStateBeforeFullscreen;

    public MainWindow()
    {
        InitializeComponent();

        _view = CollectionViewSource.GetDefaultView(_items);
        _view.Filter = Matches;
        Library.ItemsSource = _view;

        ProtienpoProtocol.VaultRoot = _vault.Root;
        Player.Settings = _settings;
        Player.CloseRequested += (_, _) => ClosePlayer();
        Player.FullscreenToggleRequested += (_, _) => SetFullscreen(!_fullscreen);
        Player.NextRequested += (_, _) => PlayAdjacent(1);
        Player.PreviousRequested += (_, _) => PlayAdjacent(-1);
        Closing += (_, _) =>
        {
            Player.Shutdown();
            _settings.Save();
        };

        Loaded += async (_, _) => await LoadLibraryAsync();
    }

    // ---------- Library ----------

    private async Task LoadLibraryAsync()
    {
        SetStatus("Loading vault…");
        var items = await Task.Run(() => _vault.LoadAll()
            .Select(f => new LibraryItem(f))
            .OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList());

        foreach (var item in items) _items.Add(item);
        RefreshView();
        SetStatus($"{_items.Count} item{(_items.Count == 1 ? "" : "s")} in vault");
    }

    private bool Matches(object obj)
    {
        if (obj is not LibraryItem item) return false;
        if (_kindFilter is { } kind && item.Kind != kind) return false;
        return _search.Length == 0 || item.Title.Contains(_search, StringComparison.CurrentCultureIgnoreCase);
    }

    private void RefreshView()
    {
        _view?.Refresh();
        if (EmptyState is null) return;

        bool vaultEmpty = _items.Count == 0;
        bool nothingShown = _view is null || _view.IsEmpty;
        EmptyState.Visibility = nothingShown ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = vaultEmpty ? "Your vault is empty" : "Nothing matches";
        EmptyHint.Text = vaultEmpty
            ? "Import files or drop them anywhere on this window."
            : "Try a different filter or search.";
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        string tag = (sender as FrameworkElement)?.Tag as string ?? "";
        _kindFilter = Enum.TryParse<MediaKind>(tag, out var kind) ? kind : null;
        RefreshView();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        RefreshView();
    }

    // ---------- Import ----------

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

        int imported = 0, failed = 0;
        for (int i = 0; i < files.Count; i++)
        {
            string path = files[i];
            int index = i;
            SetStatus($"Importing {i + 1} of {files.Count}: {Path.GetFileName(path)}");
            var progress = new Progress<double>(v => ImportProgress.Value = (index + v) / files.Count * 100);

            try
            {
                // Heavy work (thumbnail + scrambling) stays off the UI thread.
                var item = await Task.Run(async () => new LibraryItem(await _vault.ImportAsync(path, progress)));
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

        _importing = false;
        ImportButton.IsEnabled = true;
        ImportProgress.Visibility = Visibility.Collapsed;

        var summary = $"Imported {imported} file{(imported == 1 ? "" : "s")}";
        if (failed > 0) summary += $", {failed} failed";
        if (skipped > 0) summary += $", {skipped} skipped (unsupported)";
        SetStatus(summary + ". Originals were left untouched.");
    }

    // ---------- Open / view ----------

    private void Library_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Library.SelectedItem is LibraryItem item) OpenItem(item);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Player.Visibility == Visibility.Visible)
        {
            if (Player.HandleKey(e.Key)) e.Handled = true;
            return;
        }

        if (Viewer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                CloseViewer();
                e.Handled = true;
            }
            return;
        }

        if (e.Key == Key.Enter && Library.IsKeyboardFocusWithin && Library.SelectedItem is LibraryItem item)
        {
            OpenItem(item);
            e.Handled = true;
        }
    }

    private void OpenItem(LibraryItem item)
    {
        switch (item.Kind)
        {
            case MediaKind.Image:
                _ = ShowImageAsync(item);
                break;
            case MediaKind.Video:
            case MediaKind.Audio:
                _nowPlaying = item;
                _ = Player.OpenAsync(item.Source);
                SetStatus($"Playing {item.Title}");
                break;
            default:
                SetStatus("Opening documents comes in a later step.");
                break;
        }
    }

    private async Task ShowImageAsync(LibraryItem item)
    {
        try
        {
            SetStatus($"Opening {item.Title}…");
            var image = await Task.Run(() =>
            {
                using Stream payload = item.Source.OpenPayload();
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad; // decode fully into RAM, then release the file
                bitmap.StreamSource = payload;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            });

            ViewerImage.Source = image;
            ViewerTitle.Text = item.Title;
            Viewer.Visibility = Visibility.Visible;
            SetStatus($"{item.Title}  ·  {image.PixelWidth}×{image.PixelHeight}");
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't open {item.Title}: {ex.Message}");
        }
    }

    private void Viewer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseViewer();

    private void CloseViewer()
    {
        Viewer.Visibility = Visibility.Collapsed;
        ViewerImage.Source = null;
        Library.Focus();
    }

    // ---------- Player ----------

    private void ClosePlayer()
    {
        SetFullscreen(false);
        Player.Stop();
        Player.Visibility = Visibility.Collapsed;
        _nowPlaying = null;
        Library.Focus();
    }

    /// <summary>Next / previous video or audio in the library, in the order currently shown.</summary>
    private void PlayAdjacent(int direction)
    {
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
        OpenItem(playable[target]);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Player.Visibility != Visibility.Visible || Player.IsFlyoutOpen) return;
        Player.ChangeVolume(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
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

        Player.IsFullscreen = on;
    }

    private void SetStatus(string text) => StatusText.Text = text;
}
