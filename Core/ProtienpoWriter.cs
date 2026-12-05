using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PlayerPo.Core;

/// <summary>Converts an ordinary file into a .protienpo file with a random name.</summary>
public static class ProtienpoWriter
{
    private const int ChunkSize = 1 << 20; // 1 MB

    public static async Task<string> PackAsync(
        string sourcePath,
        MediaKind kind,
        string vaultDirectory,
        byte[]? thumbnail,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(vaultDirectory);

        ulong seed = BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8));
        byte[] header = BuildHeader(kind, seed, Path.GetFileName(sourcePath), thumbnail);
        string outputPath = CreateRandomPath(vaultDirectory);

        try
        {
            await using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1 << 16, FileOptions.Asynchronous);

            await output.WriteAsync(header, ct).ConfigureAwait(false);

            ulong key = SeekableCipher.PayloadKey(seed);
            long total = input.Length;
            long position = 0;
            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, ChunkSize), ct).ConfigureAwait(false)) > 0)
                {
                    SeekableCipher.Transform(key, position, buffer.AsSpan(0, read));
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    position += read;
                    progress?.Report(total == 0 ? 1.0 : (double)position / total);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch
        {
            TryDelete(outputPath);
            throw;
        }

        progress?.Report(1.0);
        return outputPath;
    }

    /// <summary>
    /// Replaces the title and/or thumbnail of a vault file. The payload keystream depends only on the
    /// position inside the payload, so the scrambled payload bytes are copied as-is (no re-scrambling).
    /// The vault file keeps its random name.
    /// </summary>
    public static async Task RewriteHeaderAsync(ProtienpoFile file, string originalName, byte[]? thumbnail,
        CancellationToken ct = default)
    {
        byte[] header = BuildHeader(file.Kind, file.Seed, originalName, thumbnail);
        string temp = file.FilePath + ".tmp";
        try
        {
            await using (var input = new FileStream(file.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                             1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None,
                             1 << 16, FileOptions.Asynchronous))
            {
                await output.WriteAsync(header, ct).ConfigureAwait(false);
                input.Position = file.PayloadOffset;
                await input.CopyToAsync(output, ChunkSize, ct).ConfigureAwait(false);
            }
            File.Move(temp, file.FilePath, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Writes the original, un-scrambled file to <paramref name="destinationPath"/>.</summary>
    public static async Task ExportAsync(ProtienpoFile file, string destinationPath,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        try
        {
            await using Stream input = file.OpenPayload();
            await using var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None,
                1 << 16, FileOptions.Asynchronous);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
            try
            {
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, ChunkSize), ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    progress?.Report(input.Length == 0 ? 1.0 : (double)done / input.Length);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch
        {
            TryDelete(destinationPath);
            throw;
        }
    }

    private static byte[] BuildHeader(MediaKind kind, ulong seed, string title, byte[]? thumbnail)
    {
        byte[] titleBytes = EncodeTitle(title);
        int thumbLength = thumbnail?.Length ?? 0;
        var header = new byte[ProtienpoFormat.FixedHeaderLength + titleBytes.Length + 4 + thumbLength];
        Span<byte> span = header;

        ProtienpoFormat.Magic.CopyTo(span);
        span[8] = (byte)kind;
        BinaryPrimitives.WriteUInt64LittleEndian(span.Slice(9, 8), seed);
        BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(17, 2), (ushort)titleBytes.Length);

        int p = ProtienpoFormat.FixedHeaderLength;
        Span<byte> titleSpan = span.Slice(p, titleBytes.Length);
        titleBytes.CopyTo(titleSpan);
        SeekableCipher.Transform(SeekableCipher.TitleKey(seed), 0, titleSpan);
        p += titleBytes.Length;

        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(p, 4), (uint)thumbLength);
        p += 4;

        if (thumbLength > 0)
        {
            Span<byte> thumbSpan = span.Slice(p, thumbLength);
            thumbnail!.CopyTo(thumbSpan);
            SeekableCipher.Transform(SeekableCipher.ThumbnailKey(seed), 0, thumbSpan);
        }

        return header;
    }

    private static byte[] EncodeTitle(string title)
    {
        while (Encoding.UTF8.GetByteCount(title) > ProtienpoFormat.MaxTitleBytes)
            title = title[..^1];
        return Encoding.UTF8.GetBytes(title);
    }

    private static string CreateRandomPath(string directory)
    {
        while (true)
        {
            string name = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            string path = Path.Combine(directory, name + ProtienpoFormat.Extension);
            if (!File.Exists(path)) return path;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
