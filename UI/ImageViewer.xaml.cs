using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPo.Core;

namespace PlayerPo.UI;

/// <summary>
/// Full-screen image viewer: decodes from the vault file in RAM, steps through the images of the
/// current library view, zooms at the pointer, pans, rotates and runs a slideshow.
/// Formats WPF can't show (GIF animation, WebP, HEIC) are handed to the mpv player instead.
/// </summary>
public partial class ImageViewer : UserControl
{
    private const double MinScale = 1;   // 1 = fit to screen
    private const double MaxScale = 40;

    private readonly DispatcherTimer _slideshow = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<LibraryItem> _items = new();
    private int _index;
    private int _loadVersion;
    private BitmapSource? _bitmap;
    private bool _panning;
    private Point _panStart;
    private Point _panOrigin;
    private bool _isFullscreen;

    public ImageViewer()
    {
        InitializeComponent();
        _slideshow.Tick += (_, _) => Step(1, wrap: true);
    }

    public event EventHandler? CloseRequested;
    public event EventHandler? FullscreenToggleRequested;
    /// <summary>Raised for images that should play in mpv (animated GIFs, WebP/HEIC that WPF can't decode).</summary>
    public event EventHandler<LibraryItem>? OpenInPlayerRequested;

    public LibraryItem? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;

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

    // =====================================================================
    // Open / navigate
    // =====================================================================

    /// <param name="images">The images of the current library view, in order.</param>
    public void Open(List<LibraryItem> images, LibraryItem start)
    {
        _items = images;
        _index = Math.Max(0, images.IndexOf(start));
        Visibility = Visibility.Visible;
        Focus();
        _ = ShowCurrentAsync();
    }

    public void Close()
    {
        StopSlideshow();
        _loadVersion++;
        Picture.Source = null;
        _bitmap = null;
        _items = new List<LibraryItem>();
    }

    private void Step(int direction, bool wrap = false)
    {
        if (_items.Count == 0) return;
        int next = _index + direction;
        if (wrap) next = (next % _items.Count + _items.Count) % _items.Count;
        if (next < 0 || next >= _items.Count) return;
        _index = next;
        _ = ShowCurrentAsync();
    }

    private async Task ShowCurrentAsync()
    {
        if (Current is not { } item) return;
        int version = ++_loadVersion;

        TitleText.Text = item.Title;
        MessageText.Text = "";
        Rotation.Angle = 0;
        ResetView();

        // Animated GIFs only animate in mpv; WPF would show the first frame.
        if (item.Source.Extension == ".gif" && !_slideshow.IsEnabled)
        {
            OpenInPlayerRequested?.Invoke(this, item);
            return;
        }

        BitmapSource? bitmap = await Task.Run(() => Decode(item.Source));
        if (version != _loadVersion) return; // user already moved on

        if (bitmap is null)
        {
            if (_slideshow.IsEnabled)
            {
                Picture.Source = null;
                MessageText.Text = $"{item.Title} can't be shown here.";
                return;
            }
            OpenInPlayerRequested?.Invoke(this, item); // WebP / HEIC etc. via mpv
            return;
        }

        _bitmap = bitmap;
        Picture.Source = bitmap;
        InfoText.Text = $"{_index + 1} / {_items.Count}   ·   {bitmap.PixelWidth} × {bitmap.PixelHeight}   ·   {item.SizeLabel}";
        UpdateZoomText();
    }

    private static BitmapSource? Decode(ProtienpoFile file)
    {
        try
        {
            using Stream payload = file.OpenPayload();
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // decode fully into RAM, then release the file
            bitmap.StreamSource = payload;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    // =====================================================================
    // Zoom / pan / rotate
    // =====================================================================

    private double CurrentScale => Scale.ScaleX;

    private void ResetView()
    {
        Scale.ScaleX = Scale.ScaleY = 1;
        Pan.X = Pan.Y = 0;
        UpdateZoomText();
    }

    /// <summary>Zooms so the point under <paramref name="anchor"/> (in picture coordinates) stays put.</summary>
    private void ZoomAt(double newScale, Point anchor)
    {
        newScale = Math.Clamp(newScale, MinScale, MaxScale);
        double old = CurrentScale;
        Pan.X += anchor.X * (old - newScale);
        Pan.Y += anchor.Y * (old - newScale);
        Scale.ScaleX = Scale.ScaleY = newScale;
        if (newScale <= MinScale + 0.0001) ResetView();
        UpdateZoomText();
    }

    private void ZoomAtCenter(double factor) =>
        ZoomAt(CurrentScale * factor, new Point(Picture.ActualWidth / 2, Picture.ActualHeight / 2));

    /// <summary>Scale at which one image pixel is one screen pixel.</summary>
    private double ActualPixelsScale()
    {
        if (_bitmap is null || Picture.ActualWidth <= 0) return 1;
        double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return _bitmap.PixelWidth / dpiScale / Picture.ActualWidth;
    }

    private void UpdateZoomText()
    {
        if (CurrentScale <= MinScale + 0.0001)
        {
            ZoomText.Text = "Fit";
            return;
        }
        double percent = CurrentScale / ActualPixelsScale() * 100;
        ZoomText.Text = $"{percent:0}%";
    }

    private void Stage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        ZoomAt(CurrentScale * (e.Delta > 0 ? 1.2 : 1 / 1.2), e.GetPosition(Picture));
        e.Handled = true;
    }

    private void Stage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            // Double-click: fit <-> 100% at the pointer
            if (CurrentScale > MinScale + 0.0001) ResetView();
            else ZoomAt(Math.Max(ActualPixelsScale(), 2), e.GetPosition(Picture));
            return;
        }
        if (CurrentScale <= MinScale + 0.0001) return;

        _panning = true;
        _panStart = e.GetPosition(Stage);
        _panOrigin = new Point(Pan.X, Pan.Y);
        Stage.CaptureMouse();
        Stage.Cursor = Cursors.SizeAll;
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        Point now = e.GetPosition(Stage);
        Pan.X = _panOrigin.X + (now.X - _panStart.X);
        Pan.Y = _panOrigin.Y + (now.Y - _panStart.Y);
    }

    private void Stage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        Stage.ReleaseMouseCapture();
        Stage.Cursor = null;
    }

    private void Stage_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateZoomText();

    private void Rotate()
    {
        Rotation.Angle = (Rotation.Angle + 90) % 360;
        ResetView();
    }

    // =====================================================================
    // Slideshow
    // =====================================================================

    private void ToggleSlideshow()
    {
        if (_slideshow.IsEnabled) StopSlideshow();
        else
        {
            _slideshow.Start();
            SlideshowButton.Content = "";
        }
    }

    private void StopSlideshow()
    {
        _slideshow.Stop();
        SlideshowButton.Content = "";
    }

    // =====================================================================
    // Keys and buttons
    // =====================================================================

    /// <summary>Keyboard shortcuts routed from the main window. Returns true if handled.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Left or Key.PageUp: StopSlideshow(); Step(-1); return true;
            case Key.Right or Key.PageDown: StopSlideshow(); Step(1); return true;
            case Key.Home: _index = 0; _ = ShowCurrentAsync(); return true;
            case Key.End: _index = Math.Max(0, _items.Count - 1); _ = ShowCurrentAsync(); return true;
            case Key.OemPlus or Key.Add: ZoomAtCenter(1.25); return true;
            case Key.OemMinus or Key.Subtract: ZoomAtCenter(1 / 1.25); return true;
            case Key.D0 or Key.NumPad0: ResetView(); return true;
            case Key.D1 or Key.NumPad1:
                ZoomAt(ActualPixelsScale(), new Point(Picture.ActualWidth / 2, Picture.ActualHeight / 2));
                return true;
            case Key.R: Rotate(); return true;
            case Key.Space: ToggleSlideshow(); return true;
            case Key.F: FullscreenToggleRequested?.Invoke(this, EventArgs.Empty); return true;
            case Key.Escape:
                if (_slideshow.IsEnabled) StopSlideshow();
                else if (IsFullscreen) FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);
    private void Previous_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Step(1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomAtCenter(1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomAtCenter(1 / 1.25);
    private void Fit_Click(object sender, RoutedEventArgs e) => ResetView();
    private void Rotate_Click(object sender, RoutedEventArgs e) => Rotate();
    private void Slideshow_Click(object sender, RoutedEventArgs e) => ToggleSlideshow();
    private void Fullscreen_Click(object sender, RoutedEventArgs e) => FullscreenToggleRequested?.Invoke(this, EventArgs.Empty);
}
