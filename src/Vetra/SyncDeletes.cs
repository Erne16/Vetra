using System.Security.Cryptography;
using System.Text;

namespace Vetra;

/// <summary>
/// Silinen yer imi ve şifrelerin kaydı. Eşitleme klasöründe hâlâ duran bir kayıt, silindiği bilinmezse "yeni" sanılıp geri gelirdi.
/// Yer iminin adresi değil yalnızca özeti, şifrenin de yalnızca kayıt kimliği tutulur. Eşitleme kullanılmıyorsa hiçbir şey yazılmaz.
/// </summary>
public static class SyncDeletes
{
    private const string FileName = "sync-deleted.json";
    private const int KeepDays = 400, MaxItems = 20000;

    /// <summary>Eşitleme klasörü seçili mi?</summary>
    public static bool Enabled { get; set; }

    public static string Bookmark(string url) => "b:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)));
    public static string Password(string id) => "p:" + id;

    public static Dictionary<string, DateTime> Load() => AppData.Load<Dictionary<string, DateTime>>(FileName);

    public static void Record(IEnumerable<string> keys)
    {
        if (!Enabled) return;
        var all = Load();
        foreach (var key in keys) all[key] = DateTime.UtcNow;
        Save(all);
    }

    public static void Save(Dictionary<string, DateTime> all)
        => AppData.Save(FileName, all.Where(p => p.Value > DateTime.UtcNow.AddDays(-KeepDays)).OrderByDescending(p => p.Value).Take(MaxItems).ToDictionary(p => p.Key, p => p.Value));

    /// <summary>İki bilgisayarın kayıtları birleşir; aynı kayıtta geç olan silme geçerlidir.</summary>
    public static Dictionary<string, DateTime> Merge(Dictionary<string, DateTime> a, Dictionary<string, DateTime> b)
    {
        var all = new Dictionary<string, DateTime>(a);
        foreach (var (key, time) in b)
            if (!all.TryGetValue(key, out var mine) || time > mine) all[key] = time;
        return all;
    }

    /// <summary>Kayıt silinmiş mi? Silindikten sonra yeniden eklendiyse ya da değiştirildiyse silinmiş sayılmaz.</summary>
    public static bool IsDeleted(Dictionary<string, DateTime> all, string key, DateTime? changed)
        => all.TryGetValue(key, out var when) && (changed is not { } c || c.ToUniversalTime() <= when.ToUniversalTime());
}
