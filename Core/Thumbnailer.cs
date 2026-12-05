using System.Windows.Media.Imaging;
using PlayerPo.Core.Mpv;
using PlayerPo.Core.Pdf;

namespace PlayerPo.Core;

/// <summary>
/// Makes a small JPEG thumbnail in memory.
/// Images: WPF's built-in decoders first (fast), libmpv as fallback (WebP, HEIC, ...).
/// Videos and audio (album art): a frame grabbed with libmpv.
/// </summary>
public static class Thumbnailer
{
    public const int Width = 480;

    /// <param name="source">A normal file path or a protienpo:// url.</param>
    /// <param name="plainFilePath">The same file as a normal path if available (lets WPF decode images directly).</param>
    public static byte[]? TryCreate(string source, MediaKind kind, string? plainFilePath = null)
    {
        switch (kind)
        {
            case MediaKind.Image:
                return (plainFilePath is not null ? TryWpf(() => File.OpenRead(plainFilePath)) : null)
                       ?? MpvThumbnailer.TryCapture(source, seekIntoVideo: false, Width);
            case MediaKind.Video:
                return MpvThumbnailer.TryCapture(source, seekIntoVideo: true, Width);
            case MediaKind.Audio:
                return MpvThumbnailer.TryCapture(source, seekIntoVideo: false, Width, timeoutMs: 4000);
            case MediaKind.Document when plainFilePath is not null
                                         && Path.GetExtension(plainFilePath).Equals(".pdf", StringComparison.OrdinalIgnoreCase):
                return PdfThumbnailer.TryCreate(() => File.OpenRead(plainFilePath), Width);
            default:
                return null;
        }
    }

    /// <summary>Thumbnail for a file already in the vault, decoded in RAM.</summary>
    public static byte[]? TryCreate(ProtienpoFile file)
    {
        if (file.Kind == MediaKind.Document)
            return file.IsPdf ? PdfThumbnailer.TryCreate(file.OpenPayload, Width) : null;
        if (file.Kind == MediaKind.Image && TryWpf(file.OpenPayload) is { } fromWpf)
            return fromWpf;
        return TryCreate(ProtienpoProtocol.UrlFor(file), file.Kind);
    }

    private static byte[]? TryWpf(Func<Stream> open)
    {
        try
        {
            using Stream input = open();
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = Width;
            bitmap.StreamSource = input;
            bitmap.EndInit();
            bitmap.Freeze();

            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
