namespace PlayerPo.Core;

/// <summary>File type flag stored in byte 8 of every .protienpo file.</summary>
public enum MediaKind : byte
{
    Video = 0x01,
    Image = 0x02,
    Audio = 0x03,
    Document = 0x04,
}

/// <summary>
/// Binary layout (all integers little-endian):
///   [8]  magic "PROTIENP"
///   [1]  MediaKind
///   [8]  seed (uint64)
///   [2]  title length in bytes (uint16)
///   [n]  scrambled UTF-8 title (original file name, with extension)
///   [4]  thumbnail length in bytes (uint32, 0 = none)
///   [n]  scrambled thumbnail (JPEG)
///   [..] scrambled media payload (rest of file)
/// </summary>
public static class ProtienpoFormat
{
    public const string Extension = ".protienpo";
    public const int FixedHeaderLength = 8 + 1 + 8 + 2; // magic + kind + seed + title length
    public const int MaxTitleBytes = ushort.MaxValue;

    public static ReadOnlySpan<byte> Magic => "PROTIENP"u8;

    private static readonly Dictionary<string, MediaKind> KindByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        [".mp4"] = MediaKind.Video, [".m4v"] = MediaKind.Video, [".mkv"] = MediaKind.Video,
        [".webm"] = MediaKind.Video, [".avi"] = MediaKind.Video, [".mov"] = MediaKind.Video,
        [".wmv"] = MediaKind.Video, [".flv"] = MediaKind.Video, [".ts"] = MediaKind.Video,
        [".m2ts"] = MediaKind.Video, [".mpg"] = MediaKind.Video, [".mpeg"] = MediaKind.Video,
        [".3gp"] = MediaKind.Video,

        // Image
        [".jpg"] = MediaKind.Image, [".jpeg"] = MediaKind.Image, [".png"] = MediaKind.Image,
        [".gif"] = MediaKind.Image, [".bmp"] = MediaKind.Image, [".webp"] = MediaKind.Image,
        [".tif"] = MediaKind.Image, [".tiff"] = MediaKind.Image, [".heic"] = MediaKind.Image,
        [".ico"] = MediaKind.Image,

        // Audio
        [".mp3"] = MediaKind.Audio, [".flac"] = MediaKind.Audio, [".wav"] = MediaKind.Audio,
        [".m4a"] = MediaKind.Audio, [".aac"] = MediaKind.Audio, [".ogg"] = MediaKind.Audio,
        [".opus"] = MediaKind.Audio, [".wma"] = MediaKind.Audio,

        // Document
        [".pdf"] = MediaKind.Document, [".txt"] = MediaKind.Document, [".md"] = MediaKind.Document,
        [".csv"] = MediaKind.Document, [".json"] = MediaKind.Document, [".log"] = MediaKind.Document,
        [".docx"] = MediaKind.Document, [".xlsx"] = MediaKind.Document, [".pptx"] = MediaKind.Document,
    };

    public static IEnumerable<string> SupportedExtensions => KindByExtension.Keys;

    /// <summary>Documents Player Po shows as plain text.</summary>
    public static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv", ".json", ".log",
    };

    public static bool TryGetKind(string path, out MediaKind kind) =>
        KindByExtension.TryGetValue(Path.GetExtension(path), out kind);
}
