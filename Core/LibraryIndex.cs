using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPo.Core;

/// <summary>A named group of vault items. Collections ignore order; playlists keep it.</summary>
public sealed class ItemList
{
    public string Name { get; set; } = "";
    public List<string> Items { get; set; } = new();
}

/// <summary>
/// Collections, playlists and the private space, stored in the vault as "library.idx".
/// Items are referenced by vault id (the random file name). The file is scrambled with the same
/// seekable cipher as everything else, so names of collections don't show up in plain text.
/// </summary>
public sealed class LibraryIndex
{
    private const string FileName = "library.idx";
    private const ulong IndexSeed = 0x5049_4E44_4558_2E31UL; // "PINDEX.1"
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private string _path = "";

    public List<ItemList> Collections { get; set; } = new();
    public List<ItemList> Playlists { get; set; } = new();
    /// <summary>Vault ids in the private space.</summary>
    public HashSet<string> Hidden { get; set; } = new();
    public string? PinSalt { get; set; }
    public string? PinHash { get; set; }

    public static LibraryIndex Load(string vaultRoot)
    {
        string path = Path.Combine(vaultRoot, FileName);
        LibraryIndex index = new();
        try
        {
            if (File.Exists(path))
            {
                byte[] data = File.ReadAllBytes(path);
                SeekableCipher.Transform(SeekableCipher.PayloadKey(IndexSeed), 0, data);
                index = JsonSerializer.Deserialize<LibraryIndex>(data) ?? new LibraryIndex();
            }
        }
        catch
        {
            // Damaged index: start fresh rather than refuse to open. The old file is kept aside.
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { /* ignore */ }
            index = new LibraryIndex();
        }

        index._path = path;
        index.Collections ??= new();
        index.Playlists ??= new();
        index.Hidden ??= new();
        return index;
    }

    public void Save()
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);
        SeekableCipher.Transform(SeekableCipher.PayloadKey(IndexSeed), 0, data);
        string temp = _path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, _path, overwrite: true);
    }

    public static string IdOf(ProtienpoFile file) => Path.GetFileNameWithoutExtension(file.FilePath);

    public ItemList? FindCollection(string name) =>
        Collections.FirstOrDefault(c => c.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    public ItemList? FindPlaylist(string name) =>
        Playlists.FirstOrDefault(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Gets or creates a collection / playlist by name.</summary>
    public ItemList Ensure(List<ItemList> lists, string name)
    {
        var existing = lists.FirstOrDefault(l => l.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null) return existing;
        var created = new ItemList { Name = name.Trim() };
        lists.Add(created);
        return created;
    }

    /// <summary>Forget a deleted vault item everywhere.</summary>
    public void Forget(string id)
    {
        foreach (var list in Collections.Concat(Playlists)) list.Items.RemoveAll(i => i == id);
        Hidden.Remove(id);
    }

    // ---------- PIN for the private space ----------

    [JsonIgnore]
    public bool HasPin => PinHash is not null && PinSalt is not null;

    public void SetPin(string pin)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        PinSalt = Convert.ToBase64String(salt);
        PinHash = Convert.ToBase64String(HashPin(pin, salt));
    }

    public bool CheckPin(string pin)
    {
        if (!HasPin) return false;
        byte[] expected = Convert.FromBase64String(PinHash!);
        byte[] actual = HashPin(pin, Convert.FromBase64String(PinSalt!));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static byte[] HashPin(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 200_000, HashAlgorithmName.SHA256, 32);
}
