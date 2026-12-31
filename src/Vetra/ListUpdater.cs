using System.IO;
using System.Net.Http;

namespace Vetra;

/// <summary>
/// Filtre listelerini indirir ve yükler. İndirme ilk açılışta ve haftada bir kendiliğinden (ayarlardan kapatılabilir) ya da kalkandaki "Şimdi güncelle" ile olur;
/// arka planda kendiliğinden bağlantı kurulmaz. Gönderilen tek bilgi standart bir HTTP isteğidir.
/// </summary>
public static class ListUpdater
{
    public static readonly (string File, string Url)[] AllSources =
    {
        ("easylist.txt", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy.txt", "https://easylist.to/easylist/easyprivacy.txt"),
        ("adguard-turkish.txt", "https://filters.adtidy.org/extension/ublock/filters/13.txt"),
        ("cookie-notices.txt", "https://secure.fanboy.co.nz/fanboy-cookiemonster.txt"),
        ("phishing-hosts.txt", "https://phishing.army/download/phishing_army_blocklist.txt"),
    };

    /// <summary>Şu an etkin listeler: ilk ikisi hep, diğerleri ayara göre.</summary>
    public static (string File, string Url)[] Sources
        => AllSources.Where(s => s.File switch
        {
            "adguard-turkish.txt" => AppState.Settings.TurkishList,
            "cookie-notices.txt" => AppState.Settings.CookieNoticeList,
            "phishing-hosts.txt" => AppState.Settings.PhishingProtection,
            _ => true,
        }).ToArray();

    private static string ListsFolder => Path.Combine(AppData.Folder, "lists");
    public static string CustomFile => Path.Combine(AppData.Folder, "custom-filters.txt");
    public const int MaxCustomLines = 2000;

    /// <summary>Kullanıcının kendi kuralları (satır başına bir kural). Sınırlar aşılırsa fazlası atılır.</summary>
    public static string LoadCustom() { try { return File.Exists(CustomFile) ? File.ReadAllText(CustomFile) : ""; } catch { return ""; } }

    public static void SaveCustom(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l.Length <= 500).Take(MaxCustomLines);
        Directory.CreateDirectory(AppData.Folder);
        File.WriteAllText(CustomFile, string.Join("\n", lines));
    }

    /// <summary>Listeler hiç indirilmemiş ya da bir haftadan eskiyse true (otomatik güncelleme için).</summary>
    public static bool NeedsUpdate()
    {
        try
        {
            var files = Sources.Select(s => Path.Combine(ListsFolder, s.File)).ToList();
            if (files.Any(f => !File.Exists(f))) return true;
            return files.Min(File.GetLastWriteTimeUtc) < DateTime.UtcNow.AddDays(-7);
        }
        catch { return true; }
    }

    /// <summary>Etkin listelerin en eskisinin indirildiği zaman; biri eksikse <see cref="DateTime.MinValue"/>.</summary>
    public static DateTime UpdatedUtc()
    {
        try
        {
            var files = Sources.Select(s => Path.Combine(ListsFolder, s.File)).ToList();
            return files.All(File.Exists) ? files.Min(File.GetLastWriteTimeUtc) : DateTime.MinValue;
        }
        catch { return DateTime.MinValue; }
    }

    /// <summary>Yerel dosyaları (varsa) ve yerleşik kuralları okuyup motora yükler.</summary>
    public static void LoadInto(FilterEngine engine, CosmeticFilter cosmetic)
    {
        var lines = new List<string>(BuiltinRules.Text.Split('\n'));
        if (Directory.Exists(ListsFolder))
        {
            var enabled = Sources.Select(s => s.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(ListsFolder, "*.txt"))
            {
                var name = Path.GetFileName(file);
                if (!enabled.Contains(name) || name.Equals("phishing-hosts.txt", StringComparison.OrdinalIgnoreCase)) continue;
                try { lines.AddRange(File.ReadLines(file)); } catch { /* bozuk dosyayı atla */ }
            }
        }
        try { if (File.Exists(CustomFile)) lines.AddRange(File.ReadLines(CustomFile).Take(MaxCustomLines)); } catch { }
        engine.Load(lines);
        cosmetic.Load(lines);
        AppState.Scriptlets.Load(lines);

        var phishingPath = Path.Combine(ListsFolder, "phishing-hosts.txt");
        if (AppState.Settings.PhishingProtection && File.Exists(phishingPath))
        {
            try { AppState.Phishing.Load(File.ReadLines(phishingPath)); }
            catch { AppState.Phishing.Load(Array.Empty<string>()); }
        }
        else
        {
            AppState.Phishing.Load(Array.Empty<string>());
        }
    }

    /// <summary>Tüm listeleri indirir. Bir durum metni ve yenilenemeyen liste sayısını döndürür (kullanıcı başlattıysa iptal edilen sertifikalar listesi de sayılır).</summary>
    public static async Task<(string Text, int Failed)> UpdateAsync(FilterEngine engine, CosmeticFilter cosmetic, bool userInitiated = true)
    {
        Directory.CreateDirectory(ListsFolder);
        using var http = AppNet.CreateClient("Filtre listesi (EasyList/EasyPrivacy)", userInitiated, TimeSpan.FromSeconds(60), "Vetra-ListUpdater/1.0");

        var ok = 0;
        var errors = new List<string>();
        foreach (var (file, url) in Sources)
        {
            try
            {
                var text = await http.GetStringAsync(url);
                // Beklenmeyen içerik (hata sayfası vb.) kural listesinin yerine geçmesin.
                var valid = file == "phishing-hosts.txt"
                    ? text.Replace("\r", "").Split('\n').Count(l => PhishingShield.ParseLine(l) is not null) >= 100
                    : text.TrimStart().StartsWith("[Adblock", StringComparison.OrdinalIgnoreCase) || text.Contains("! Title:", StringComparison.Ordinal);
                if (!valid)
                {
                    errors.Add(Loc.Fmt("{0}: geçerli bir filtre listesi değil", file));
                    continue;
                }
                var path = Path.Combine(ListsFolder, file);
                var tmp = path + ".tmp";
                await File.WriteAllTextAsync(tmp, text);
                File.Move(tmp, path, overwrite: true);
                ok++;
            }
            catch (Exception ex)
            {
                errors.Add($"{file}: {ex.Message}");
            }
        }

        if (userInitiated)
        {
            try { await RevocationList.UpdateAsync(Vetra.Cef.CefRuntimeHost.CacheRoot, userInitiated: true); }
            catch (Exception ex) { errors.Add(Loc.Fmt("İptal edilen sertifikalar listesi: {0}", ex.Message)); }
        }

        await Task.Run(() => LoadInto(engine, cosmetic));
        var status = Loc.Fmt("{0}/{1} liste güncellendi. Etkin kural sayısı: {2:N0} (ağ) + {3:N0} (kozmetik).", ok, Sources.Length, engine.RuleCount, cosmetic.RuleCount);
        return (errors.Count == 0 ? status : status + "\n" + string.Join("\n", errors), errors.Count);
    }
}
