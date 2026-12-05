using System.Windows.Media.Imaging;

namespace PlayerPo.Core;

/// <summary>
/// Makes a small JPEG thumbnail in memory during import.
/// Phase 1: images only, via WPF's built-in decoders (JPEG, PNG, GIF, BMP, TIFF, ICO).
/// Phase 2 moves video/audio (and any format WPF can't decode) to libmpv screenshots.
/// </summary>
public static class Thumbnailer
{
    public const int Width = 480;

    public static byte[]? TryCreate(string sourcePath, MediaKind kind)
    {
        if (kind != MediaKind.Image) return null;

        try
        {
            using var input = File.OpenRead(sourcePath);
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
            return null; // No thumbnail is fine; the grid shows a type icon instead.
        }
    }
}
