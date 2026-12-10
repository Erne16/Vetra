namespace Vetra;

/// <summary>Gizlilik ayarları. Hepsi yerelde, settings.json içinde saklanır.</summary>
public sealed class Prefs
{
    public bool BlockAds { get; set; } = true;
    /// <summary>Engellenen reklamların bıraktığı boş kutuları gizle (kozmetik filtreleme). BlockAds açıkken geçerlidir.</summary>
    public bool HideAdPlaceholders { get; set; } = true;
    public bool UpgradeToHttps { get; set; } = true;
    public bool StripTrackingParams { get; set; } = true;
    public bool StrictTrackingPrevention { get; set; } = true;

    /// <summary>"google", "duckduckgo", "bing", "startpage" ya da "custom".</summary>
    public string SearchEngine { get; set; } = "google";
    public string CustomSearchTemplate { get; set; } = "";

    // Vetra'dan çıkarken silinecekler (kapalıysa hiçbir şey silinmez).
    public bool ClearCookiesOnExit { get; set; }
    public bool ClearCacheOnExit { get; set; }
    public bool ClearHistoryOnExit { get; set; }

    /// <summary>Koruması kullanıcı tarafından kapatılmış siteler (ana bilgisayar adı).</summary>
    public List<string> DisabledHosts { get; set; } = new();

    private const string FileName = "settings.json";

    public static Prefs Load() => AppData.Load<Prefs>(FileName);
    public void Save() => AppData.Save(FileName, this);

    public bool IsDisabledFor(string? host)
        => host is not null && DisabledHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    public void SetDisabledFor(string host, bool disabled)
    {
        DisabledHosts.RemoveAll(h => h.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (disabled) DisabledHosts.Add(host.ToLowerInvariant());
    }
}
