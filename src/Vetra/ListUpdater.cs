using System.IO;
using System.Net.Http;

namespace Vetra;

/// <summary>
/// Filtre listelerini indirir ve yükler. İndirme ilk açılışta ve haftada bir kendiliğinden (ayarlardan kapatılabilir) ya da "Listeleri güncelle" ile olur;
/// arka planda kendiliğinden bağlantı kurulmaz. Gönderilen tek bilgi standart bir HTTP isteğidir.
/// </summary>
public static class ListUpdater
{
    public static readonly (string File, string Url)[] Sources =
    {
        ("easylist.txt", "https://easylist.to/easylist/easylist.txt"),
        ("easyprivacy.txt", "https://easylist.to/easylist/easyprivacy.txt"),
    };

    private static string ListsFolder => Path.Combine(AppData.Folder, "lists");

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

    /// <summary>Yerel dosyaları (varsa) ve yerleşik kuralları okuyup motora yükler.</summary>
    public static void LoadInto(FilterEngine engine, CosmeticFilter cosmetic)
    {
        var lines = new List<string>(BuiltinRules.Text.Split('\n'));
        if (Directory.Exists(ListsFolder))
        {
            foreach (var file in Directory.EnumerateFiles(ListsFolder, "*.txt"))
            {
                try { lines.AddRange(File.ReadLines(file)); } catch { /* bozuk dosyayı atla */ }
            }
        }
        engine.Load(lines);
        cosmetic.Load(lines);
    }

    /// <summary>Tüm listeleri indirir. Başarılı olanların sayısını ve bir durum metni döndürür.</summary>
    public static async Task<string> UpdateAsync(FilterEngine engine, CosmeticFilter cosmetic)
    {
        Directory.CreateDirectory(ListsFolder);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Vetra-ListUpdater/1.0");

        var ok = 0;
        var errors = new List<string>();
        foreach (var (file, url) in Sources)
        {
            try
            {
                var text = await http.GetStringAsync(url);
                // Beklenmeyen içerik (hata sayfası vb.) kural listesinin yerine geçmesin.
                if (!text.TrimStart().StartsWith("[Adblock", StringComparison.OrdinalIgnoreCase) &&
                    !text.Contains("! Title:", StringComparison.Ordinal))
                {
                    errors.Add($"{file}: geçerli bir filtre listesi değil");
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

        await Task.Run(() => LoadInto(engine, cosmetic));
        var status = $"{ok}/{Sources.Length} liste güncellendi. Etkin kural sayısı: {engine.RuleCount:N0} (ağ) + {cosmetic.RuleCount:N0} (kozmetik).";
        return errors.Count == 0 ? status : status + "\n" + string.Join("\n", errors);
    }
}
