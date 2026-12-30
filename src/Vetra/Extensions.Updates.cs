using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vetra;

/// <summary>
/// Uzantı güncellemenin ağsız kısmı. Yeni sürüm "extensions\.yeni\kimlik" klasöründe bekler, Vetra'nın bir sonraki açılışında motor
/// başlamadan önce eskisinin yerine konur: çalışan uzantının dosyaları değişmez. Klasörün yolu aynı kaldığı için uzantının kimliği ve ayarları korunur.
/// </summary>
public static partial class Extensions
{
    private const string ReadyMark = ".vetra-hazir";

    public static string StagingRoot(string root) => Path.Combine(root, ".yeni");

    /// <summary>Mağazanın "yeni sürüm var mı" yanıtı: varsa sürümü, yoksa null.</summary>
    public static string? ParseUpdateCheck(string? xml)
    {
        var m = Regex.Match(xml ?? "", @"<updatecheck\b[^>]*>", RegexOptions.IgnoreCase);
        if (!m.Success || !Regex.IsMatch(m.Value, "\\sstatus=[\"']ok[\"']", RegexOptions.IgnoreCase)) return null;
        var v = Regex.Match(m.Value, "\\sversion=[\"']([0-9.]{1,40})[\"']", RegexOptions.IgnoreCase);
        return v.Success ? v.Groups[1].Value : null;
    }

    /// <summary>Chrome'un sürüm karşılaştırması: noktayla ayrılmış en çok dört sayı, eksik olan sıfırdır.</summary>
    public static bool IsNewerVersion(string? candidate, string? current)
    {
        static int[]? Parts(string? v)
        {
            var p = (v ?? "").Split('.');
            if (p.Length is 0 or > 4) return null;
            var n = new int[4];
            for (var i = 0; i < p.Length; i++) if (!int.TryParse(p[i], System.Globalization.NumberStyles.None, null, out n[i])) return null;
            return n;
        }
        if (Parts(candidate) is not { } a || Parts(current) is not { } b) return false;
        for (var i = 0; i < 4; i++) if (a[i] != b[i]) return a[i] > b[i];
        return false;
    }

    public static string? VersionOf(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            return doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch { return null; }
    }

    /// <summary>Uzantının ulaşabildiği her şey: izinler, siteler ve betiğinin çalıştığı sayfalar. Okunamazsa null.</summary>
    private static HashSet<string>? AccessOf(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var all = new HashSet<string>(StringComparer.Ordinal);
            void Add(JsonElement e, string prop)
            {
                if (e.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
                    foreach (var x in arr.EnumerateArray()) all.Add(x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText());
            }
            Add(doc.RootElement, "permissions");
            Add(doc.RootElement, "host_permissions");
            if (doc.RootElement.TryGetProperty("content_scripts", out var scripts) && scripts.ValueKind == JsonValueKind.Array)
                foreach (var s in scripts.EnumerateArray()) Add(s, "matches");
            return all;
        }
        catch { return null; }
    }

    /// <summary>Yeni sürüm eskisinden fazla izin istiyor mu? Anlaşılamıyorsa "evet" sayılır; o zaman kullanıcıya sorulur.</summary>
    public static bool AsksForMore(string oldFolder, string newFolder)
        => AccessOf(oldFolder) is not { } old || AccessOf(newFolder) is not { } fresh || !fresh.IsSubsetOf(old);

    public static void MarkReady(string stagedFolder) => File.WriteAllText(Path.Combine(stagedFolder, ReadyMark), "");

    /// <summary>Bekleyen güncellemeleri yerine koyar (motor başlamadan önce). Bir şey ters giderse eski sürüm yerinde kalır. Güncellenen sayısı döner.</summary>
    public static int ApplyPending(string root, IReadOnlyCollection<string> installedFolders)
    {
        root = Path.GetFullPath(root); // ayardaki yol başka biçimde yazılmış olabilir (eğik çizgi)
        var installed = installedFolders.Select(f => { try { return Path.GetFullPath(f); } catch { return ""; } }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var staging = StagingRoot(root);
        if (!Directory.Exists(staging)) return 0;
        var done = 0;
        foreach (var fresh in Directory.GetDirectories(staging))
        {
            var id = Path.GetFileName(fresh);
            if (id.EndsWith(".eski", StringComparison.Ordinal)) continue;
            var target = Path.Combine(root, id);
            var old = Path.Combine(staging, id + ".eski");
            try
            {
                var wanted = installed.Contains(target);
                if (!wanted || !File.Exists(Path.Combine(fresh, ReadyMark)) || !Directory.Exists(target) || !IsNewerVersion(VersionOf(fresh), VersionOf(target)))
                {
                    Directory.Delete(fresh, recursive: true);
                    continue;
                }
                if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
                File.Delete(Path.Combine(fresh, ReadyMark));
                Directory.Move(target, old);
                try { Directory.Move(fresh, target); done++; }
                catch { Directory.Move(old, target); throw; }
            }
            catch { /* dosya kullanımda: bir sonraki denetimde yeniden denenir */ }
        }
        // Yarıda kesilmiş bir değiştirmede eski sürüm geri konur, yoksa silinir.
        foreach (var old in Directory.GetDirectories(staging, "*.eski"))
        {
            var target = Path.Combine(root, Path.GetFileName(old)[..^5]);
            try { if (Directory.Exists(target)) Directory.Delete(old, recursive: true); else Directory.Move(old, target); } catch { }
        }
        return done;
    }

    /// <summary>Günde bir kez; sessizlik modunda, gizli pencerede ya da ayar kapalıyken hiç bakılmaz.</summary>
    public static bool ShouldCheckUpdates(bool enabled, bool silentMode, bool isPrivate, DateTime lastUtc, DateTime nowUtc)
        => enabled && !silentMode && !isPrivate && (lastUtc > nowUtc.AddHours(1) || nowUtc - lastUtc >= TimeSpan.FromHours(24));
}
