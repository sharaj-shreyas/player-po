using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPo.Core;

namespace PlayerPo.UI;

/// <summary>One card in the library grid. The thumbnail is decoded straight from the in-memory bytes.</summary>
public sealed class LibraryItem
{
    public LibraryItem(ProtienpoFile source)
    {
        Source = source;
        Thumbnail = CreateImage(source.Thumbnail);
    }

    public ProtienpoFile Source { get; }
    public string Title => Source.Title;
    public MediaKind Kind => Source.Kind;
    public ImageSource? Thumbnail { get; }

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
