using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Sayfa içi çevirinin Vetra tarafı: sayfadan gelen metin gruplarını Google Çeviri'nin herkese açık uç noktasına gönderir
/// (çevrilecek metin ve hedef dil dışında bir şey gitmez; adres, çerez ya da kimlik gitmez) ve sonucu döndürür.
/// Yalnızca kullanıcı "çevir" dediğinde çalışır; Mutlak Sessizlik Modu'nda, kullanıcı bastıysa bile ağ günlüğüne yazılır.
/// </summary>
public static class PageTranslator
{
    public const int MaxTexts = 60;
    public const int MaxChars = 12000;
    private static readonly SemaphoreSlim Gate = new(2); // aynı anda en çok iki istek

    /// <summary>Uç nokta yanıtını ayrıştırır: [["çeviri","en"], ...]. Sayı beklenenle uyuşmazsa null.</summary>
    public static string[]? ParseResponse(string json, int expected)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != expected) return null;
            var result = new string[expected];
            var i = 0;
            foreach (var item in root.EnumerateArray())
            {
                // Çok metinde her öğe [çeviri, dil]; tek metinde bazı yanıtlar doğrudan dize olabilir.
                result[i++] = item.ValueKind switch
                {
                    JsonValueKind.Array when item.GetArrayLength() > 0 && item[0].ValueKind == JsonValueKind.String => item[0].GetString() ?? "",
                    JsonValueKind.String => item.GetString() ?? "",
                    _ => "",
                };
            }
            return result;
        }
        catch { return null; }
    }

    /// <summary>Metinleri hedef dile çevirir; başarısızsa null.</summary>
    public static async Task<string[]?> TranslateAsync(IReadOnlyList<string> texts, string target)
    {
        if (texts.Count == 0 || texts.Count > MaxTexts) return null;
        if (texts.Sum(t => t.Length) > MaxChars) return null;
        if (target.Length < 2 || target.Length > 8 || !target.All(c => char.IsAsciiLetter(c) || c == '-')) return null;
        await Gate.WaitAsync();
        try
        {
            using var http = AppNet.CreateClient("Sayfa çevirisi (Google Çeviri)", userInitiated: true, TimeSpan.FromSeconds(20));
            var form = new StringBuilder();
            foreach (var t in texts) form.Append("q=").Append(Uri.EscapeDataString(t)).Append('&');
            using var content = new StringContent(form.ToString().TrimEnd('&'), Encoding.UTF8, "application/x-www-form-urlencoded");
            var url = $"https://translate.googleapis.com/translate_a/t?client=gtx&sl=auto&tl={target}&dt=t&format=text";
            using var response = await http.PostAsync(url, content);
            if (!response.IsSuccessStatusCode) return null;
            return ParseResponse(await response.Content.ReadAsStringAsync(), texts.Count);
        }
        catch { return null; }
        finally { Gate.Release(); }
    }
}
