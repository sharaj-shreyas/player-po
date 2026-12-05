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
        DocView.CloseRequested += (_, _) => CloseDocument();
        DocView.ExportRequested += async (_, file) => await ExportFileAsync(file);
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

        if (DocView.Visibility == Visibility.Visible)
        {
            if (DocView.HandleKey(e.Key)) e.Handled = true;
            return; // other keys scroll the document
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
            case Key.Delete:
                DeleteItem(item);
                e.Handled = true;
                break;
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
                _ = DocView.OpenAsync(item.Source);
                SetStatus($"Opened {item.Title}");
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

    // ---------- Item actions (right-click menu) ----------

    private LibraryItem? Selected => Library.SelectedItem as LibraryItem;

    private void Library_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // Only show the menu when the right-click was on a card.
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(Library, source) is not ListBoxItem container
            || container.Content is not LibraryItem item)
        {
            e.Handled = true;
            return;
        }

        container.IsSelected = true;
        MenuRename.IsEnabled = !_importing;
        MenuExport.IsEnabled = !_importing;
        MenuDelete.IsEnabled = !_importing;
        MenuThumbnail.IsEnabled = !_importing && CanHaveThumbnail(item);
    }

    private void MenuOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } item) OpenItem(item);
    }

    private async void MenuRename_Click(object sender, RoutedEventArgs e) => await RenameAsync(Selected);
    private void MenuDelete_Click(object sender, RoutedEventArgs e) => DeleteItem(Selected);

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
        if (Selected is { } item) await ExportFileAsync(item.Source);
    }

    /// <summary>Asks where to save, then writes the original, un-scrambled file there.</summary>
    private async Task ExportFileAsync(ProtienpoFile file)
    {
        if (_importing) return;

        string name = file.OriginalName;
        string extension = Path.GetExtension(name);
        string safeName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = "Export original file",
            FileName = safeName,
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

    private async void MenuThumbnail_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item || !CanHaveThumbnail(item)) return;

        await RunBusyAsync($"Making a thumbnail for {item.Title}…", async () =>
        {
            var file = await Task.Run(() => _vault.RegenerateThumbnailAsync(item.Source));
            if (file is null)
            {
                SetStatus("Couldn't make a thumbnail for this file (no picture in it, or libmpv-2.dll missing).");
                return;
            }
            ReplaceItem(item, await Task.Run(() => new LibraryItem(file)));
            SetStatus("Thumbnail updated.");
        });
    }

    private void DeleteItem(LibraryItem? item)
    {
        if (item is null || _importing) return;

        var answer = MessageBox.Show(this,
            $"Delete \"{item.Title}\" from the vault?\n\nThe vault copy is removed for good. Your original file, if you still have it, isn't touched.",
            "Delete from vault", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _vault.Delete(item.Source);
            _settings.Positions.Remove(Path.GetFileNameWithoutExtension(item.Source.FilePath));
            _items.Remove(item);
            RefreshView();
            SetStatus($"Deleted {item.Title}.");
        }
        catch (Exception ex)
        {
            SetStatus($"Couldn't delete {item.Title}: {ex.Message}");
        }
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private async void GenerateThumbnails_Click(object sender, RoutedEventArgs e)
    {
        var missing = _items.Where(i => i.Thumbnail is null && CanHaveThumbnail(i)).ToList();
        if (missing.Count == 0)
        {
            SetStatus("Every item already has a thumbnail.");
            return;
        }

        await RunBusyAsync("Making thumbnails…", async () =>
        {
            ImportProgress.Value = 0;
            ImportProgress.Visibility = Visibility.Visible;
            int done = 0, made = 0;
            foreach (var item in missing)
            {
                SetStatus($"Making thumbnails {done + 1} of {missing.Count}: {item.Title}");
                var file = await Task.Run(() => _vault.RegenerateThumbnailAsync(item.Source));
                if (file is not null)
                {
                    ReplaceItem(item, await Task.Run(() => new LibraryItem(file)));
                    made++;
                }
                done++;
                ImportProgress.Value = done * 100.0 / missing.Count;
            }

            string summary = $"Made {made} of {missing.Count} thumbnails.";
            if (made < missing.Count) summary += " The rest have no picture (for example audio without cover art).";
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

    private static bool CanHaveThumbnail(LibraryItem item) =>
        item.Kind != MediaKind.Document || item.Source.IsPdf;

    private void CloseDocument()
    {
        DocView.Close();
        DocView.Visibility = Visibility.Collapsed;
        Library.Focus();
    }

    private void ReplaceItem(LibraryItem oldItem, LibraryItem newItem)
    {
        int index = _items.IndexOf(oldItem);
        if (index < 0) return;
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

    private void SetStatus(string text) => StatusText.Text = text;
}
