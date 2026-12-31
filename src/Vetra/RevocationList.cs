using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Chrome'un da kullandığı "geçerliliği iptal edilmiş sertifikalar" listesi (CRLSet). Motorun kendi güncelleyicisi bu listeyle birlikte yirmiden fazla
/// bileşen için Google'a bağlanırdı; bu yüzden listeyi Vetra indirir (ağ günlüğünde görünür, Sessizlik Modu'na uyar), Google'ın imzasını
/// denetler ve motorun açılışta okuduğu klasöre koyar. Yeni liste bir sonraki açılışta geçerli olur.
/// </summary>
public static class RevocationList
{
    private const string Url = "https://clients2.google.com/service/update2/crx?response=redirect&acceptformat=crx3&prodversion=158.0&x=id%3Dhfnkpimlhhgieaddgfemjhofmfblmnib%26uc";
    private const int MaxSize = 8 * 1024 * 1024;

    /// <summary>Listeyi imzalayan anahtarın SHA-256 özeti; Chromium'un kaynak kodundaki değerin aynısı (crl_set_component_installer.cc).</summary>
    public const string SignerSha256 = "75daf8cb77684033654c97e5c51bcd817b1eeb112ce1a4338cf5725eedb84397";

    private static string FolderIn(string cacheRoot) => Path.Combine(cacheRoot, "CertificateRevocation");
    private static string CheckedFile(string cacheRoot) => Path.Combine(FolderIn(cacheRoot), "vetra-son-denetim");

    /// <summary>Kurulu en yeni listenin sürümü; yoksa null.</summary>
    public static Version? Installed(string cacheRoot)
    {
        try
        {
            return new DirectoryInfo(FolderIn(cacheRoot)).EnumerateDirectories()
                .Where(d => File.Exists(Path.Combine(d.FullName, "crl-set")) && File.Exists(Path.Combine(d.FullName, "manifest.json")))
                .Select(d => ParseVersion(d.Name)).Where(v => v is not null).Max();
        }
        catch { return null; }
    }

    /// <summary>En son başarıyla bakılan zaman; hiç bakılmadıysa 1601.</summary>
    public static DateTime CheckedUtc(string cacheRoot) { try { return File.GetLastWriteTimeUtc(CheckedFile(cacheRoot)); } catch { return DateTime.MinValue; } }

    /// <summary>Listenin geçerliliği birkaç gündür; günde bir yenilenir.</summary>
    public static bool NeedsUpdate(string cacheRoot)
    {
        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(CheckedFile(cacheRoot)); // dosya yoksa 1601 döner
            return age > TimeSpan.FromHours(24) || age < TimeSpan.Zero;
        }
        catch { return true; }
    }

    public static async Task UpdateAsync(string cacheRoot, bool userInitiated)
    {
        using var http = AppNet.CreateClient("İptal edilen sertifikalar listesi (Google)", userInitiated, TimeSpan.FromSeconds(30));
        http.MaxResponseContentBufferSize = MaxSize;
        var package = await http.GetByteArrayAsync(Url).ConfigureAwait(false);
        await Task.Run(() => Install(package, cacheRoot, SignerSha256)).ConfigureAwait(false);
        File.WriteAllText(CheckedFile(cacheRoot), "");
    }

    /// <summary>İmzası doğrulanmış paketi sürüm klasörüne açar. Kurulu olandan eski liste (geri alma saldırısı) kabul edilmez.</summary>
    public static void Install(byte[] package, string cacheRoot, string signerSha256)
    {
        var start = VerifyCrx3(package, signerSha256);
        using var zip = new ZipArchive(new MemoryStream(package, start, package.Length - start), ZipArchiveMode.Read);
        var manifest = ReadEntry(zip, "manifest.json");
        var list = ReadEntry(zip, "crl-set");
        using var doc = JsonDocument.Parse(manifest);
        var name = doc.RootElement.GetProperty("version").GetString();
        var version = ParseVersion(name) ?? throw new InvalidDataException("Listenin sürümü okunamadı.");
        var folder = FolderIn(cacheRoot);
        Directory.CreateDirectory(folder);
        if (Installed(cacheRoot) is { } current && current >= version) return;

        // Önce adı sürüm olmayan bir klasöre yazılır: motor yarım kalmış listeyi görmez.
        var temp = Path.Combine(folder, "hazirlanan");
        var target = Path.Combine(folder, name!);
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        File.WriteAllBytes(Path.Combine(temp, "crl-set"), list);
        File.WriteAllBytes(Path.Combine(temp, "manifest.json"), manifest);
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true); // eksik kalmış eski deneme
        Directory.Move(temp, target);
    }

    private static byte[] ReadEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Pakette " + name + " yok.");
        if (entry.Length > MaxSize) throw new InvalidDataException("Liste beklenenden büyük.");
        using var stream = entry.Open();
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Chromium sürümleri tek sayı da olabilir ("11017"); <see cref="Version"/> en az iki bölüm ister.</summary>
    private static Version? ParseVersion(string? text)
        => text is { Length: > 0 and < 40 } && text.All(c => char.IsAsciiDigit(c) || c == '.') && Version.TryParse(text.Contains('.') ? text : text + ".0", out var v) ? v : null;

    /// <summary>
    /// CRX3 paketini doğrular: imzalayan anahtar beklenen anahtar olmalı ve imza paketin tamamını kapsamalı.
    /// İçindeki zip'in başladığı yeri döndürür; doğrulanamazsa InvalidDataException.
    /// </summary>
    public static int VerifyCrx3(byte[] crx, string signerSha256) => VerifyCrx3(crx, key => key.Equals(signerSha256, StringComparison.OrdinalIgnoreCase));

    /// <summary>Mağaza uzantısı: kimliği, imzalayan anahtarın özetinin ilk 16 baytıdır (0-f yerine a-p). Paket o anahtarla imzalanmış olmalı.</summary>
    public static int VerifyExtension(byte[] crx, string id)
    {
        if (id.Length != 32 || id.Any(c => c is < 'a' or > 'p')) throw new InvalidDataException("Uzantı kimliği geçersiz.");
        var prefix = string.Concat(id.Select(c => (c - 'a').ToString("X")));
        return VerifyCrx3(crx, key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private static int VerifyCrx3(byte[] crx, Func<string, bool> isSigner)
    {
        try
        {
            if (crx.Length < 16 || Encoding.ASCII.GetString(crx, 0, 4) != "Cr24" || BitConverter.ToUInt32(crx, 4) != 3) throw new InvalidDataException("Bu bir CRX3 paketi değil.");
            var headerSize = BitConverter.ToUInt32(crx, 8);
            if (headerSize > 1024 * 1024 || 12 + headerSize >= crx.Length) throw new InvalidDataException("Paket bozuk.");
            var start = 12 + (int)headerSize;
            var proofs = new List<(byte[] Key, byte[] Signature)>();
            var signedHeader = Array.Empty<byte>();
            foreach (var (field, value) in Fields(crx.AsSpan(12, (int)headerSize).ToArray()))
            {
                if (field == 10000) signedHeader = value;
                if (field != 2) continue; // 2: RSA + SHA-256 imzaları (liste bununla imzalanır)
                byte[] key = Array.Empty<byte>(), signature = Array.Empty<byte>();
                foreach (var (f, v) in Fields(value)) { if (f == 1) key = v; else if (f == 2) signature = v; }
                proofs.Add((key, signature));
            }
            var proof = proofs.FirstOrDefault(p => isSigner(Convert.ToHexString(SHA256.HashData(p.Key))));
            if (proof.Key is null) throw new InvalidDataException("Paketi beklenen anahtar imzalamamış.");

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("CRX3 SignedData\0"u8);
            hash.AppendData(BitConverter.GetBytes(signedHeader.Length));
            hash.AppendData(signedHeader);
            hash.AppendData(crx, start, crx.Length - start);
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(proof.Key, out _);
            if (!rsa.VerifyHash(hash.GetHashAndReset(), proof.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw new InvalidDataException("Paketin imzası geçersiz.");
            return start;
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or CryptographicException or OverflowException) { throw new InvalidDataException("Paket okunamadı.", ex); }
    }

    /// <summary>Protobuf iletisindeki uzunluklu alanlar; paket başlığında yalnızca bunlar bulunur.</summary>
    private static List<(int Field, byte[] Value)> Fields(byte[] m)
    {
        var found = new List<(int, byte[])>();
        var at = 0;
        int Number()
        {
            long value = 0;
            for (var shift = 0; shift < 35; shift += 7)
            {
                var b = m[at++];
                value |= (long)(b & 0x7F) << shift;
                if (b < 0x80) return checked((int)value);
            }
            throw new InvalidDataException("Paket başlığı bozuk.");
        }
        while (at < m.Length)
        {
            var tag = Number();
            if ((tag & 7) != 2) throw new InvalidDataException("Paket başlığı bozuk.");
            var length = Number();
            found.Add((tag >> 3, m.AsSpan(at, length).ToArray()));
            at += length;
        }
        return found;
    }
}
