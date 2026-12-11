using System.IO.Compression;
using System.Text.Json;

namespace PlayerPo.Core;

/// <summary>
/// Whole-vault backup as one .ppbackup file: a ZIP (stored, not compressed: media doesn't shrink) holding
/// the vault files exactly as they are on disk, so everything inside stays scrambled, plus library.idx and
/// the settings file. Restoring merges into the current vault and never overwrites or deletes anything.
/// </summary>
public static class VaultBackup
{
    public const string Extension = ".ppbackup";
    private const string VaultFolder = "Vault/";
    private const string SettingsEntry = "PlayerPo.settings.json";
    private const string ManifestEntry = "backup.json";
    private const string IndexName = "library.idx";

    public sealed record Result(int Items, long Bytes);

    public sealed record RestoreResult(int Added, int AlreadyThere, byte[]? IndexBytes, string? SettingsJson);

    /// <summary>Writes the backup. Runs synchronously: call it from a background task.</summary>
    public static Result Create(string vaultRoot, string settingsPath, string destination,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var media = Directory.EnumerateFiles(vaultRoot, "*" + ProtienpoFormat.Extension)
            .Select(path => new FileInfo(path))
            .ToList();
        var index = new FileInfo(Path.Combine(vaultRoot, IndexName));
        long total = media.Sum(f => f.Length) + (index.Exists ? index.Length : 0);
        long done = 0;

        string temp = destination + ".partial";
        try
        {
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (FileInfo item in media)
                {
                    ct.ThrowIfCancellationRequested();
                    Add(zip, item, VaultFolder + item.Name, ref done, total, progress, ct);
                }
                if (index.Exists) Add(zip, index, VaultFolder + IndexName, ref done, total, progress, ct);

                if (File.Exists(settingsPath))
                {
                    var entry = zip.CreateEntry(SettingsEntry, CompressionLevel.Optimal);
                    using var output = entry.Open();
                    using var input = File.OpenRead(settingsPath);
                    input.CopyTo(output);
                }

                var manifest = zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal);
                using (var writer = new StreamWriter(manifest.Open()))
                {
                    writer.Write(JsonSerializer.Serialize(new
                    {
                        App = "Player Po",
                        Format = 1,
                        CreatedUtc = DateTime.UtcNow,
                        Items = media.Count,
                        Bytes = total,
                    }));
                }
            }

            File.Move(temp, destination, overwrite: true);
            return new Result(media.Count, total);
        }
        catch
        {
            try { File.Delete(temp); } catch { /* ignore */ }
            throw;
        }
    }

    private static void Add(ZipArchive zip, FileInfo source, string entryName, ref long done, long total,
        IProgress<double>? progress, CancellationToken ct)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression);
        entry.LastWriteTime = source.LastWriteTime;
        using var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        using var output = entry.Open();

        var buffer = new byte[1 << 20];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            done += read;
            progress?.Report(total == 0 ? 1 : (double)done / total);
        }
    }

    /// <summary>
    /// Copies vault files from a backup into <paramref name="vaultRoot"/>, skipping ones already there.
    /// Returns the backup's index and settings for the caller to merge. Runs synchronously.
    /// </summary>
    public static RestoreResult Restore(string backupPath, string vaultRoot,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        using ZipArchive zip = ZipFile.OpenRead(backupPath);

        var media = zip.Entries
            .Where(e => e.FullName.StartsWith(VaultFolder, StringComparison.Ordinal)
                        && e.Name.EndsWith(ProtienpoFormat.Extension, StringComparison.OrdinalIgnoreCase)
                        && IsSafeVaultName(e.Name))
            .ToList();
        ZipArchiveEntry? index = zip.GetEntry(VaultFolder + IndexName);
        if (media.Count == 0 && index is null)
            throw new InvalidDataException("This file isn't a Player Po backup.");

        Directory.CreateDirectory(vaultRoot);
        long total = media.Sum(e => e.Length), done = 0;
        int added = 0, existing = 0;

        foreach (ZipArchiveEntry entry in media)
        {
            ct.ThrowIfCancellationRequested();
            string destination = Path.Combine(vaultRoot, entry.Name);
            if (File.Exists(destination))
            {
                existing++;
                done += entry.Length;
                progress?.Report(total == 0 ? 1 : (double)done / total);
                continue;
            }

            string temp = destination + ".tmp";
            try
            {
                using (var input = entry.Open())
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    var buffer = new byte[1 << 20];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        done += read;
                        progress?.Report(total == 0 ? 1 : (double)done / total);
                    }
                }
                File.Move(temp, destination);
                added++;
            }
            catch
            {
                try { File.Delete(temp); } catch { /* ignore */ }
                throw;
            }
        }

        byte[]? indexBytes = null;
        if (index is not null)
        {
            using var stream = index.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            indexBytes = memory.ToArray();
        }

        string? settings = null;
        if (zip.GetEntry(SettingsEntry) is { } settingsEntry)
        {
            using var reader = new StreamReader(settingsEntry.Open());
            settings = reader.ReadToEnd();
        }

        return new RestoreResult(added, existing, indexBytes, settings);
    }

    /// <summary>Only plain hex vault names: nothing in a backup can write outside the vault folder.</summary>
    private static bool IsSafeVaultName(string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        return name == Path.GetFileName(name) && stem.Length is > 0 and <= 64 && stem.All(Uri.IsHexDigit);
    }
}
