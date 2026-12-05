namespace PlayerPo.Core;

/// <summary>The folder of .protienpo files. Lives next to the .exe so the whole thing stays portable.</summary>
public sealed class Vault
{
    public Vault(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
    }

    public string Root { get; }

    public static Vault Default() => new(Path.Combine(AppContext.BaseDirectory, "Vault"));

    /// <summary>Reads every header in the vault. Damaged or foreign files are skipped.</summary>
    public List<ProtienpoFile> LoadAll()
    {
        var files = new List<ProtienpoFile>();
        foreach (string path in Directory.EnumerateFiles(Root, "*" + ProtienpoFormat.Extension))
        {
            try
            {
                files.Add(ProtienpoFile.Open(path));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or EndOfStreamException)
            {
                System.Diagnostics.Debug.WriteLine($"Skipping {path}: {ex.Message}");
            }
        }
        return files;
    }

    /// <summary>Converts one file into the vault. The original file is left untouched.</summary>
    public async Task<ProtienpoFile> ImportAsync(string sourcePath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!ProtienpoFormat.TryGetKind(sourcePath, out var kind))
            throw new NotSupportedException($"Unsupported file type: {Path.GetExtension(sourcePath)}");

        byte[]? thumbnail = Thumbnailer.TryCreate(sourcePath, kind);
        string packed = await ProtienpoWriter.PackAsync(sourcePath, kind, Root, thumbnail, progress, ct).ConfigureAwait(false);
        return ProtienpoFile.Open(packed);
    }
}
