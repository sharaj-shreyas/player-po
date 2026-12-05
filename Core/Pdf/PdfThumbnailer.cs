using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace PlayerPo.Core.Pdf;

/// <summary>JPEG thumbnail of the top of a PDF's first page, rendered in memory by Windows' own PDF engine.</summary>
public static class PdfThumbnailer
{
    public static byte[]? TryCreate(Func<Stream> open, int width)
    {
        try
        {
            using Stream source = open();
            PdfDocument document = PdfDocument.LoadFromStreamAsync(source.AsRandomAccessStream()).AsTask().GetAwaiter().GetResult();
            if (document.PageCount == 0) return null;

            using PdfPage page = document.GetPage(0);
            double pageWidth = page.Size.Width, pageHeight = page.Size.Height;
            var options = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)width,
                BitmapEncoderId = global::Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId,
                // Top 16:9 slice of the page, which is what the library card shows.
                SourceRect = new global::Windows.Foundation.Rect(0, 0, pageWidth, Math.Min(pageHeight, pageWidth * 9 / 16)),
            };

            using var rendered = new InMemoryRandomAccessStream();
            page.RenderToStreamAsync(rendered, options).AsTask().GetAwaiter().GetResult();
            rendered.Seek(0);

            using var output = new MemoryStream();
            using (Stream jpeg = rendered.AsStreamForRead()) jpeg.CopyTo(output);
            return output.ToArray();
        }
        catch
        {
            return null; // password-protected or damaged PDF: no thumbnail
        }
    }
}
