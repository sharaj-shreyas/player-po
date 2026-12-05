using System.Buffers.Binary;
using System.Text;

namespace PlayerPo.Core;

/// <summary>A parsed .protienpo header. The payload is never read until OpenPayload is called.</summary>
public sealed class ProtienpoFile
{
    private ProtienpoFile(string filePath, MediaKind kind, ulong seed, string originalName,
        byte[]? thumbnail, long payloadOffset, long payloadLength)
    {
        FilePath = filePath;
        Kind = kind;
        Seed = seed;
        OriginalName = originalName;
        Thumbnail = thumbnail;
        PayloadOffset = payloadOffset;
        PayloadLength = payloadLength;
    }

    public string FilePath { get; }
    public MediaKind Kind { get; }
    public ulong Seed { get; }
    /// <summary>Original file name including extension, e.g. "holiday.mp4".</summary>
    public string OriginalName { get; }
    public string Title => Path.GetFileNameWithoutExtension(OriginalName);
    /// <summary>Lower-case extension of the original file, e.g. ".pdf".</summary>
    public string Extension => Path.GetExtension(OriginalName).ToLowerInvariant();
    public bool IsPdf => Extension == ".pdf";
    /// <summary>Un-scrambled JPEG thumbnail bytes, or null.</summary>
    public byte[]? Thumbnail { get; }
    public long PayloadOffset { get; }
    public long PayloadLength { get; }

    public static ProtienpoFile Open(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);

        Span<byte> fixedPart = stackalloc byte[ProtienpoFormat.FixedHeaderLength];
        fs.ReadExactly(fixedPart);

        if (!fixedPart[..8].SequenceEqual(ProtienpoFormat.Magic))
            throw new InvalidDataException("Not a .protienpo file.");

        var kind = (MediaKind)fixedPart[8];
        if (!Enum.IsDefined(kind))
            throw new InvalidDataException($"Unknown file type flag 0x{fixedPart[8]:X2}.");

        ulong seed = BinaryPrimitives.ReadUInt64LittleEndian(fixedPart.Slice(9, 8));
        int titleLength = BinaryPrimitives.ReadUInt16LittleEndian(fixedPart.Slice(17, 2));

        var titleBytes = new byte[titleLength];
        fs.ReadExactly(titleBytes);
        SeekableCipher.Transform(SeekableCipher.TitleKey(seed), 0, titleBytes);
        string originalName = Encoding.UTF8.GetString(titleBytes);

        Span<byte> lengthBytes = stackalloc byte[4];
        fs.ReadExactly(lengthBytes);
        uint thumbLength = BinaryPrimitives.ReadUInt32LittleEndian(lengthBytes);
        if (thumbLength > fs.Length - fs.Position)
            throw new InvalidDataException("Thumbnail length exceeds file size.");

        byte[]? thumbnail = null;
        if (thumbLength > 0)
        {
            thumbnail = new byte[thumbLength];
            fs.ReadExactly(thumbnail);
            SeekableCipher.Transform(SeekableCipher.ThumbnailKey(seed), 0, thumbnail);
        }

        long payloadOffset = fs.Position;
        return new ProtienpoFile(path, kind, seed, originalName, thumbnail, payloadOffset, fs.Length - payloadOffset);
    }

    /// <summary>Read-only, seekable stream over the un-scrambled media bytes. Nothing touches disk except the read itself.</summary>
    public Stream OpenPayload()
    {
        var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        return new ProtienpoPayloadStream(fs, PayloadOffset, PayloadLength, SeekableCipher.PayloadKey(Seed));
    }
}
