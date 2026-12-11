using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPo.Core;

namespace PlayerPo.UI;

/// <summary>One card in the library grid. The thumbnail is decoded straight from the in-memory bytes.</summary>
public sealed class LibraryItem : INotifyPropertyChanged
{
    public const double CardWidth = 248;

    private double _progress;
    private bool _isFavorite;

    /// <summary>Bound two-way to the star on the card; the main window saves changes.</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
        }
    }

    public LibraryItem(ProtienpoFile source)
    {
        Source = source;
        Id = LibraryIndex.IdOf(source);
        try { AddedUtc = File.GetCreationTimeUtc(source.FilePath); }
        catch { AddedUtc = DateTime.MinValue; }
    }

    public ProtienpoFile Source { get; }
    /// <summary>Vault id: the random file name without extension.</summary>
    public string Id { get; }
    public string Title => Source.Title;
    public MediaKind Kind => Source.Kind;
    private WeakReference<ImageSource>? _thumbnail;

    /// <summary>
    /// Decoded only when a card actually shows it, at card size, and only weakly kept: cards that scroll
    /// away let the picture be freed. The JPEG bytes stay in memory, so re-decoding is quick.
    /// </summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!HasThumbnail) return null;
            if (_thumbnail?.TryGetTarget(out ImageSource? cached) == true) return cached;
            ImageSource? image = CreateImage(Source.Thumbnail);
            if (image is not null) _thumbnail = new WeakReference<ImageSource>(image);
            return image;
        }
    }

    public bool HasThumbnail => Source.Thumbnail is { Length: > 0 };

    private ImageSource? _previewFrame;

    /// <summary>Hover preview: the frame currently shown over the thumbnail (null = show the thumbnail).</summary>
    public ImageSource? PreviewFrame
    {
        get => _previewFrame;
        set
        {
            if (ReferenceEquals(_previewFrame, value)) return;
            _previewFrame = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewFrame)));
        }
    }
    public DateTime AddedUtc { get; }
    public long SizeBytes => Source.PayloadLength;

    public string KindLabel => Kind switch
    {
        MediaKind.Video => "VIDEO",
        MediaKind.Image => "IMAGE",
        MediaKind.Audio => "AUDIO",
        _ => Source.Extension.Length > 1 ? Source.Extension.TrimStart('.').ToUpperInvariant() : "DOC",
    };

    // Segoe Fluent Icons / Segoe MDL2 Assets glyphs (ship with Windows 10/11)
    public string Glyph => Kind switch
    {
        MediaKind.Video => "",
        MediaKind.Image => "",
        MediaKind.Audio => "",
        _ => "",
    };

    public string SizeLabel => FormatSize(Source.PayloadLength);

    /// <summary>0..1 of how far this was watched, 0 when not started or finished.</summary>
    public double Progress
    {
        get => _progress;
        private set
        {
            if (Math.Abs(_progress - value) < 0.001) return;
            _progress = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Progress)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasProgress)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ProgressWidth)));
        }
    }

    public bool HasProgress => _progress > 0;
    public double ProgressWidth => Math.Round(CardWidth * _progress);

    public void UpdateProgress(AppSettings settings)
    {
        if (settings.Positions.TryGetValue(Id, out double position)
            && settings.Durations.TryGetValue(Id, out double duration) && duration > 0)
            Progress = Math.Clamp(position / duration, 0.02, 1);
        else
            Progress = 0;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    private static ImageSource? CreateImage(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 320; // cards are 248 wide; a bit extra for high-DPI screens
            bitmap.StreamSource = new MemoryStream(bytes, writable: false);
            bitmap.EndInit();
            bitmap.Freeze(); // safe to build on a background thread and hand to the UI
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
