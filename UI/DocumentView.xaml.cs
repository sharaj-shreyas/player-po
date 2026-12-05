using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPo.Core;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace PlayerPo.UI;

/// <summary>
/// In-app document viewer. PDFs are rendered page by page by Windows' built-in PDF engine,
/// reading the un-scrambled bytes straight from the vault file in RAM. Text files are shown as text.
/// Other documents (Word, Excel, PowerPoint) offer an export, since Windows has no offline viewer for them.
/// </summary>
public partial class DocumentView : UserControl
{
    private const double PageGap = 16;
    private const double ScrollPadding = 24;
    private const int MaxTextChars = 3_000_000;

    private readonly ObservableCollection<PdfPageItem> _pages = new();
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private ProtienpoFile? _file;
    private Stream? _stream;
    private PdfDocument? _pdf;
    private double _zoom = 1;
    private int _generation; // bumps on every open/close so stale renders are dropped

    public DocumentView()
    {
        InitializeComponent();
        Pages.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => UpdatePageText()));
    }

    public event EventHandler? CloseRequested;
    public event EventHandler<ProtienpoFile>? ExportRequested;

    // =====================================================================
    // Open / close
    // =====================================================================

    public async Task OpenAsync(ProtienpoFile file)
    {
        Close();
        _file = file;
        int generation = _generation;
        TitleText.Text = file.Title;
        Visibility = Visibility.Visible;

        if (file.IsPdf)
            await OpenPdfAsync(file, generation);
        else if (ProtienpoFormat.TextExtensions.Contains(file.Extension))
            await OpenTextAsync(file, generation);
        else
            ShowUnsupported(
                $"Player Po can't preview {file.Extension.TrimStart('.').ToUpperInvariant()} files",
                "Windows has no built-in offline viewer for this type. Export the original and open it in its own app.");
    }

    /// <summary>Releases the document and its file handle.</summary>
    public void Close()
    {
        _generation++;
        Pages.ItemsSource = null;
        _pages.Clear();
        _pdf = null;
        _stream?.Dispose();
        _stream = null;
        TextContent.Text = "";
        _file = null;
    }

    private void ShowMode(UIElement visible)
    {
        Pages.Visibility = ReferenceEquals(visible, Pages) ? Visibility.Visible : Visibility.Collapsed;
        TextContent.Visibility = ReferenceEquals(visible, TextContent) ? Visibility.Visible : Visibility.Collapsed;
        Unsupported.Visibility = ReferenceEquals(visible, Unsupported) ? Visibility.Visible : Visibility.Collapsed;
        PdfTools.Visibility = ReferenceEquals(visible, Pages) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowUnsupported(string title, string hint)
    {
        UnsupportedTitle.Text = title;
        UnsupportedHint.Text = hint;
        ShowMode(Unsupported);
    }

    // =====================================================================
    // PDF
    // =====================================================================

    private async Task OpenPdfAsync(ProtienpoFile file, int generation)
    {
        ShowMode(Pages);
        PageText.Text = "Opening…";
        try
        {
            var stream = file.OpenPayload();
            PdfDocument pdf = await PdfDocument.LoadFromStreamAsync(stream.AsRandomAccessStream());
            if (generation != _generation)
            {
                stream.Dispose();
                return;
            }
            _stream = stream;
            _pdf = pdf;

            for (uint i = 0; i < pdf.PageCount; i++)
            {
                using PdfPage page = pdf.GetPage(i);
                _pages.Add(new PdfPageItem((int)i, page.Size.Width, page.Size.Height));
            }

            Pages.ItemsSource = _pages;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            FitWidth();
            Scroller?.ScrollToTop();
            Scroller?.Focus(); // arrow keys, Page Up/Down, Home/End scroll the document
        }
        catch (Exception ex)
        {
            if (generation != _generation) return;
            ShowUnsupported("Couldn't open this PDF",
                $"It may be password-protected or damaged. ({ex.Message}) You can still export the original.");
        }
    }

    private ScrollViewer? Scroller => Pages.Template?.FindName("PageScroller", Pages) as ScrollViewer;

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PdfPageItem page) return;
        page.IsRealized = true;
        _ = RenderAsync(page);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PdfPageItem page) return;
        page.IsRealized = false;
        page.Image = null; // free memory for pages that scrolled away
        page.RenderedWidth = 0;
    }

    private async Task RenderAsync(PdfPageItem page)
    {
        int generation = _generation;
        await _renderLock.WaitAsync();
        try
        {
            if (generation != _generation || !page.IsRealized || _pdf is null) return;

            double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            uint targetWidth = (uint)Math.Max(1, Math.Round(page.DisplayWidth * dpiScale));
            if (page.Image is not null && page.RenderedWidth == targetWidth) return;

            using PdfPage pdfPage = _pdf.GetPage((uint)page.Index);
            using var rendered = new InMemoryRandomAccessStream();
            await pdfPage.RenderToStreamAsync(rendered, new PdfPageRenderOptions { DestinationWidth = targetWidth });
            rendered.Seek(0);

            var bitmap = new BitmapImage();
            using (Stream png = rendered.AsStreamForRead())
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = png;
                bitmap.EndInit();
            }
            bitmap.Freeze();

            if (generation != _generation || !page.IsRealized) return;
            page.Image = bitmap;
            page.RenderedWidth = targetWidth;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"PDF page {page.Index + 1} failed: {ex.Message}");
        }
        finally
        {
            _renderLock.Release();
        }
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.25, 5);
        ZoomText.Text = $"{_zoom * 100:0}%";
        foreach (var page in _pages) page.ApplyZoom(_zoom);

        // Re-render what's on screen at the new sharpness. Old bitmaps stay (stretched) until then.
        foreach (var page in _pages.Where(p => p.IsRealized).ToList()) _ = RenderAsync(page);
        UpdatePageText();
    }

    private void FitWidth()
    {
        if (_pages.Count == 0) return;
        double available = (Scroller?.ActualWidth ?? ActualWidth) - ScrollPadding * 2 - SystemParameters.VerticalScrollBarWidth - 4;
        double widest = _pages.Max(p => p.BaseWidth);
        if (available > 50 && widest > 0) SetZoom(Math.Min(available / widest, 3));
        else SetZoom(1);
    }

    private void UpdatePageText()
    {
        if (_pages.Count == 0 || Scroller is not { } scroller) return;

        // Current page = the one covering the upper third of the view.
        double probe = scroller.VerticalOffset + scroller.ViewportHeight / 3;
        double top = 0;
        int current = _pages.Count - 1;
        for (int i = 0; i < _pages.Count; i++)
        {
            top += _pages[i].DisplayHeight + PageGap;
            if (top > probe)
            {
                current = i;
                break;
            }
        }
        PageText.Text = $"Page {current + 1} of {_pages.Count}";
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.2);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.2);
    private void FitWidth_Click(object sender, RoutedEventArgs e) => FitWidth();

    private void Pages_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        SetZoom(e.Delta > 0 ? _zoom * 1.1 : _zoom / 1.1);
        e.Handled = true;
    }

    // =====================================================================
    // Text
    // =====================================================================

    private async Task OpenTextAsync(ProtienpoFile file, int generation)
    {
        ShowMode(TextContent);
        TextContent.Text = "Opening…";
        try
        {
            string text = await Task.Run(() =>
            {
                using Stream stream = file.OpenPayload();
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var buffer = new char[MaxTextChars];
                int read = reader.ReadBlock(buffer, 0, buffer.Length);
                string content = new(buffer, 0, read);
                if (!reader.EndOfStream) content += "\n\n… (file is too long to show completely; export it to see everything)";
                return content;
            });
            if (generation != _generation) return;
            TextContent.Text = text;
            TextContent.ScrollToHome();
            TextContent.Focus();
        }
        catch (Exception ex)
        {
            if (generation != _generation) return;
            ShowUnsupported("Couldn't open this file", ex.Message);
        }
    }

    // =====================================================================
    // Keys and buttons
    // =====================================================================

    /// <summary>Keyboard shortcuts routed from the main window. Unhandled keys go on to the scroller.</summary>
    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Escape:
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            case Key.OemPlus or Key.Add when Pages.Visibility == Visibility.Visible:
                SetZoom(_zoom * 1.2);
                return true;
            case Key.OemMinus or Key.Subtract when Pages.Visibility == Visibility.Visible:
                SetZoom(_zoom / 1.2);
                return true;
            case Key.D0 or Key.NumPad0 when Pages.Visibility == Visibility.Visible:
                FitWidth();
                return true;
            default:
                return false;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_file is not null) ExportRequested?.Invoke(this, _file);
    }
}
