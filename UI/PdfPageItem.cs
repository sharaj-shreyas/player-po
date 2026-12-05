using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PlayerPo.UI;

/// <summary>One page in the PDF viewer. The bitmap is rendered only while the page is on screen.</summary>
public sealed class PdfPageItem : INotifyPropertyChanged
{
    private double _displayWidth;
    private double _displayHeight;
    private ImageSource? _image;

    public PdfPageItem(int index, double width, double height)
    {
        Index = index;
        BaseWidth = width;
        BaseHeight = height;
    }

    public int Index { get; }
    /// <summary>Page size at 100% zoom, in WPF units (1/96 inch).</summary>
    public double BaseWidth { get; }
    public double BaseHeight { get; }

    public bool IsRealized { get; set; }
    public uint RenderedWidth { get; set; }

    public double DisplayWidth
    {
        get => _displayWidth;
        private set => Set(ref _displayWidth, value);
    }

    public double DisplayHeight
    {
        get => _displayHeight;
        private set => Set(ref _displayHeight, value);
    }

    public ImageSource? Image
    {
        get => _image;
        set => Set(ref _image, value);
    }

    public void ApplyZoom(double zoom)
    {
        DisplayWidth = Math.Round(BaseWidth * zoom);
        DisplayHeight = Math.Round(BaseHeight * zoom);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
