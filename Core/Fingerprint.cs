using System.Security.Cryptography;

namespace PlayerPo.Core;

/// <summary>
/// Quick content fingerprint for duplicate detection: file size plus a SHA-256 of three 1 MB samples
/// (start, middle, end). Reads at most 3 MB however big the file is, so a 20 GB movie takes milliseconds.
/// Works the same on a normal file and on a vault payload, because both expose the original bytes.
/// </summary>
public static class Fingerprint
{
    private const int Sample = 1 << 20;

    public static string Of(Stream stream)
    {
        long length = stream.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[Sample];

        foreach (long offset in Offsets(length))
        {
            stream.Seek(offset, SeekOrigin.Begin);
            int total = 0, read;
            int want = (int)Math.Min(Sample, length - offset);
            while (total < want && (read = stream.Read(buffer, total, want - total)) > 0) total += read;
            sha.AppendData(buffer, 0, total);
        }

        return $"{length}:{Convert.ToHexString(sha.GetHashAndReset())}";
    }

    public static string OfFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
        return Of(stream);
    }

    public static string OfVaultFile(ProtienpoFile file)
    {
        using Stream stream = file.OpenPayload();
        return Of(stream);
    }

    private static IEnumerable<long> Offsets(long length)
    {
        if (length <= 3L * Sample)
        {
            yield return 0; // small file: hash it all (in up to three chunks)
            if (length > Sample) yield return Sample;
            if (length > 2L * Sample) yield return 2L * Sample;
            yield break;
        }
        yield return 0;
        yield return length / 2 - Sample / 2;
        yield return length - Sample;
    }
}
