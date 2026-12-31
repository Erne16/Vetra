using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;

namespace Vetra;

/// <summary>
/// Şifre listesindeki site simgeleri. Gezilen sitelerin simgesi zaten <see cref="SiteIcons"/>'tadır; eksikler, kullanıcı basınca sitenin
/// kendisinden istenir. Bunlar "vault.icons" dosyasında şifrelerin anahtarıyla kilitli durur: açık dursalardı klasöre bakan biri hangi
/// sitelerde hesap olduğunu görürdü. Dosya kaybolursa ya da anahtar değişirse yalnızca simgeler yeniden istenir.
/// </summary>
public sealed class VaultIcons
{
    public const string KeyPurpose = "site-simgeleri";
    private const int NonceSize = 12, TagSize = 16;
    private readonly PasswordVault _vault;
    private readonly string _path;
    private readonly object _gate = new();
    private Dictionary<string, string>? _icons; // site → PNG (base64); boş değer: istendi, simge bulunamadı
    private readonly Dictionary<string, ImageSource?> _images = new(StringComparer.OrdinalIgnoreCase);

    public VaultIcons(PasswordVault vault, string path)
    {
        _vault = vault; _path = path;
        vault.Locked += () => { lock (_gate) { _icons = null; _images.Clear(); } };
        vault.KeyRotated += (_, _) => { lock (_gate) { _icons = null; _images.Clear(); try { File.Delete(_path); } catch { } } };
    }

    private static string HostOf(string origin) => Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.Host.ToLowerInvariant() : "";

    public ImageSource? ImageFor(string origin)
    {
        if (SiteIcons.ImageFor(origin) is { } known) return known;
        var host = HostOf(origin);
        if (host.Length == 0 || !_vault.IsUnlocked) return null;
        lock (_gate)
        {
            if (_images.TryGetValue(host, out var image)) return image;
            return _images[host] = Load().TryGetValue(host, out var png) && png.Length > 0 ? SiteIcons.Decode(Convert.FromBase64String(png)) : null;
        }
    }

    /// <summary>Simgesi olmayan ve daha önce istenmemiş siteler, her biri bir kez. <paramref name="again"/>: bulunamayanlar da yeniden denensin.</summary>
    public List<string> Missing(IEnumerable<string> origins, bool again = false)
    {
        if (!_vault.IsUnlocked) return new();
        lock (_gate)
        {
            var icons = Load();
            return origins.Where(o => HostOf(o).Length > 0).DistinctBy(HostOf)
                .Where(o => !(icons.TryGetValue(HostOf(o), out var png) && (png.Length > 0 || !again)) && SiteIcons.ImageFor(o) is null).ToList();
        }
    }

    /// <summary>Simgeleri sitelerden ister (en çok dördü birlikte). Kasa bu arada kilitlenirse gelenler atılır.</summary>
    /// <param name="download">Site adresinden PNG; bulunamazsa null. Bağlantı hiç kurulamadıysa istisna atar: o site sonra yeniden denenir.</param>
    public async Task FetchAsync(IReadOnlyList<string> origins, Func<string, Task<byte[]?>> download, Action<int>? progress = null)
    {
        using var slots = new SemaphoreSlim(4);
        var done = 0;
        await Task.WhenAll(origins.Select(async origin =>
        {
            await slots.WaitAsync();
            try
            {
                if (!_vault.IsUnlocked) return;
                var png = await download(origin);
                lock (_gate)
                {
                    if (!_vault.IsUnlocked) return;
                    Load()[HostOf(origin)] = png is null ? "" : Convert.ToBase64String(png);
                    _images.Remove(HostOf(origin));
                }
            }
            catch { /* bağlanılamadı: "bulunamadı" sayılmaz */ }
            finally { slots.Release(); progress?.Invoke(Interlocked.Increment(ref done)); }
        }));
        lock (_gate) Save();
    }

    private Dictionary<string, string> Load()
    {
        if (_icons is not null) return _icons;
        _icons = new(StringComparer.OrdinalIgnoreCase);
        byte[]? key = null;
        try
        {
            if (!File.Exists(_path)) return _icons;
            var file = File.ReadAllBytes(_path);
            key = _vault.DeriveSubKey(KeyPurpose);
            var plain = new byte[file.Length - NonceSize - TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(file.AsSpan(0, NonceSize), file.AsSpan(NonceSize + TagSize), file.AsSpan(NonceSize, TagSize), plain);
            foreach (var (host, png) in JsonSerializer.Deserialize<Dictionary<string, string>>(plain)!) _icons[host] = png;
        }
        catch { /* bozuk ya da başka anahtarla yazılmış: simgeler yeniden istenir */ }
        finally { if (key is not null) CryptographicOperations.ZeroMemory(key); }
        return _icons;
    }

    private void Save()
    {
        if (_icons is null || !_vault.IsUnlocked) return;
        var key = _vault.DeriveSubKey(KeyPurpose);
        try
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(_icons);
            var file = new byte[NonceSize + TagSize + plain.Length];
            RandomNumberGenerator.Fill(file.AsSpan(0, NonceSize));
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(file.AsSpan(0, NonceSize), plain, file.AsSpan(NonceSize + TagSize), file.AsSpan(NonceSize, TagSize));
            File.WriteAllBytes(_path + ".tmp", file);
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch { /* disk dolu: simgeler bu oturumda bellekte kalır */ }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
