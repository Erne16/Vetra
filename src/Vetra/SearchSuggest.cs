using System.Net.Http;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Adres çubuğunda yazarken seçili arama motorundan öneri alır (Google, DuckDuckGo, Bing). Yazdıklarınız o motora gider;
/// bu yüzden ayarlardan kapatılabilir ve gizli pencerede hiç kullanılmaz.
/// </summary>
public static class SearchSuggest
{
    // Yazarken kendiliğinden gider: kullanıcı bir düğmeye basmadığı için Mutlak Sessizlik Modu'nda gönderilmez.
    private static readonly HttpClient Http = AppNet.CreateClient("Arama önerisi", userInitiated: false, TimeSpan.FromSeconds(3));

    private static string? EndpointFor(string engine, string query)
    {
        var q = Uri.EscapeDataString(query);
        return engine switch
        {
            "google" => $"https://suggestqueries.google.com/complete/search?client=firefox&hl=tr&q={q}",
            "duckduckgo" => $"https://duckduckgo.com/ac/?type=list&kl=tr-tr&q={q}",
            "bing" => $"https://api.bing.com/osjson.aspx?query={q}",
            _ => null, // Startpage ve özel motorlar için öneri yok
        };
    }

    /// <summary>OpenSearch biçimindeki ["sorgu", ["öneri1", ...]] yanıtından öneriler; hata olursa boş.</summary>
    public static async Task<IReadOnlyList<string>> GetAsync(string engine, string query, CancellationToken token)
    {
        var url = EndpointFor(engine, query);
        if (url is null || query.Length is 0 or > 200) return Array.Empty<string>();
        try
        {
            var text = await Http.GetStringAsync(url, token);
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 2) return Array.Empty<string>();
            return doc.RootElement[1].EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .Where(s => s.Length > 0)
                .Take(6).ToList();
        }
        catch { return Array.Empty<string>(); }
    }
}
