namespace Vetra;

/// <summary>Tüm pencerelerin (normal ve gizli) paylaştığı durum: ayarlar, filtreler, yer imleri, geçmiş.</summary>
public static class AppState
{
    public static readonly Prefs Settings = Prefs.Load();
    public static readonly FilterEngine Filters = new();
    public static readonly CosmeticFilter Cosmetic = new();
    public static readonly BookmarkStore Bookmarks = new();
    public static readonly HistoryStore History = new();

    /// <summary>Bu oturumda engellenen toplam istek ve alan adına göre dağılımı.</summary>
    public static int TotalBlocked;
    public static readonly Dictionary<string, int> BlockedByHost = new(StringComparer.OrdinalIgnoreCase);

    private static bool _filtersStarted;

    /// <summary>Filtre kurallarını (bir kez) arka planda yükler.</summary>
    public static void EnsureFilters()
    {
        if (_filtersStarted) return;
        _filtersStarted = true;
        _ = Task.Run(() => ListUpdater.LoadInto(Filters, Cosmetic));
    }

    public static void RecordBlocked(string host)
    {
        TotalBlocked++;
        // Çok uzun oturumlarda bellek şişmesin: alan adı tablosu sınırlı tutulur.
        if (BlockedByHost.Count >= 2000 && !BlockedByHost.ContainsKey(host)) return;
        BlockedByHost[host] = BlockedByHost.GetValueOrDefault(host) + 1;
    }

    public static IReadOnlyList<KeyValuePair<string, int>> TopBlocked(int count)
        => BlockedByHost.OrderByDescending(kv => kv.Value).Take(count).ToList();
}
