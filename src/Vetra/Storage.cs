using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Vetra;

/// <summary>Yer imi ve geçmiş kaydı: bir adres, başlık ve zaman.</summary>
public sealed class PageEntry
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;

    /// <summary>Yalnızca yer imlerinde: klasör adı (boşsa kök, yani yer imleri çubuğu).</summary>
    public string? Folder { get; set; }
}

/// <summary>Kullanıcı verisi yalnızca %LOCALAPPDATA%\Vetra altında, düz JSON olarak saklanır.</summary>
public static class AppData
{
    // VETRA_DATA (eski adıyla TARAYICI_DATA) ortam değişkeni verilirse (ör. otomatik testler için)
    // gerçek kullanıcı verisine dokunulmaz.
    public static readonly string RootFolder = ResolveFolder(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("VETRA_DATA") ?? Environment.GetEnvironmentVariable("TARAYICI_DATA"));

    public static readonly string CurrentProfileId = ResolveProfileId(RootFolder, Environment.GetCommandLineArgs());

    public static readonly string Folder = ProfileStore.DataFolderFor(RootFolder, CurrentProfileId);

    public static string ResolveProfileId(string rootFolder, string[] args)
    {
        var id = ProfileStore.ParseProfileArg(args);
        if (id is null || id == ProfileStore.DefaultId) return ProfileStore.DefaultId;
        var dir = ProfileStore.DataFolderFor(rootFolder, id);
        if (Directory.Exists(dir) || ProfileStore.Load(rootFolder).Any(p => p.Id == id))
            return id;
        return ProfileStore.DefaultId;
    }

    /// <summary>
    /// Ana veri klasörünü seçer: %LOCALAPPDATA%\Vetra kullanılır; henüz yoksa eski VetraCef ya da Tarayici
    /// klasörü varsa ilk açılışta tek hamlede taşınır, taşıma olmazsa mevcut eski klasör kullanılmaya devam eder.
    /// </summary>
    public static string ResolveFolder(string localAppData, string? custom)
    {
        if (!string.IsNullOrEmpty(custom)) return custom;

        var folder = Path.Combine(localAppData, "Vetra");
        if (!Directory.Exists(folder))
        {
            foreach (var oldName in new[] { "VetraCef", "Tarayici" })
            {
                var legacy = Path.Combine(localAppData, oldName);
                if (!Directory.Exists(legacy)) continue;
                try
                {
                    Directory.Move(legacy, folder);
                    break;
                }
                catch
                {
                    return legacy;
                }
            }
        }
        return folder;
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static T Load<T>(string file) where T : new()
    {
        var path = Path.Combine(Folder, file);
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return new T();
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 30)
            {
                Thread.Sleep(100); // virüs taraması ya da yedekleme dosyayı bir an tutuyor olabilir
            }
            catch
            {
                // Uygulama boş ayarla da açılsın; ama bu dosyanın üzerine yazılmadan önce kopyası saklanır (bkz. Save). Yoksa bir an okunamayan
                // ayarlar, yer imleri ya da geçmiş, ilk kayıtta kalıcı olarak siliniyordu.
                Unread[path] = true;
                return new T();
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Unread = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Okunamamış dosyanın kopyası: "yer-imleri.json.kurtarma". Önceki kopya varsa korunur, yenisine sıra numarası verilir.</summary>
    private static void KeepUnread(string path)
    {
        if (!Unread.ContainsKey(path)) return;
        if (File.Exists(path))
        {
            var copy = path + ".kurtarma";
            for (var i = 2; File.Exists(copy) && i < 100; i++) copy = path + ".kurtarma" + i;
            File.Copy(path, copy, overwrite: true); // kopyalanamazsa hata verir ve asıl dosyaya dokunulmaz
        }
        Unread.TryRemove(path, out _);
    }

    public static void Save<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, file);
            KeepUnread(path);
            var tmp = path + ".tmp";
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(flushToDisk: true); // elektrik kesilirse yeni ad altında boş dosya kalmasın
            }
            File.Move(tmp, path, overwrite: true); // yarım yazılmış dosya kalmasın
        }
        catch
        {
            // Disk dolu / izin yok: sessizce geç, tarayıcı çalışmaya devam etsin.
        }
    }
}

/// <summary>"Kaldığım yerden devam et" için tek bir sekmenin kayıtlı durumu.</summary>
public sealed class SessionTab
{
    public string Url { get; set; } = "";
    public string? GroupName { get; set; }
    public string? GroupColor { get; set; }
    public bool Pinned { get; set; }
    public string? Title { get; set; }
    public string? Workspace { get; set; }
}

/// <summary>"Kaldığım yerden devam et" için son oturumun sekme adresleri (yalnızca yerelde, session.json).</summary>
public sealed class SessionData
{
    public List<string> Urls { get; set; } = new();
    public List<SessionTab>? Tabs { get; set; }
    public int Selected { get; set; }
}

public static class SessionStore
{
    private const string FileName = "session.json";

    public static SessionData Load() => AppData.Load<SessionData>(FileName);

    public static void Save(IEnumerable<string> urls, int selected)
        => AppData.Save(FileName, new SessionData { Urls = urls.ToList(), Selected = Math.Max(0, selected) });

    public static void Save(IEnumerable<SessionTab> tabs, int selected) => Write(DataOf(tabs, selected), Interlocked.Increment(ref _stamp));

    /// <summary>Değiştiyse arka planda kaydeder; arayüzü bekletmez. Sıradaki eski bir kayıt, kapanışın son kaydının üzerine yazmaz.</summary>
    public static Task SaveLater(IEnumerable<SessionTab> tabs, int selected)
    {
        var data = DataOf(tabs, selected);
        var key = System.Text.Json.JsonSerializer.Serialize(data);
        if (key == _lastSaved) return Task.CompletedTask;
        _lastSaved = key;
        var stamp = Interlocked.Increment(ref _stamp);
        return Task.Run(() => Write(data, stamp));
    }

    private static readonly object Gate = new();
    private static long _stamp;
    private static string? _lastSaved;

    private static void Write(SessionData data, long stamp)
    {
        lock (Gate) if (stamp == Interlocked.Read(ref _stamp)) AppData.Save(FileName, data);
    }

    private static SessionData DataOf(IEnumerable<SessionTab> tabs, int selected)
    {
        var list = tabs.ToList();
        return new SessionData { Urls = list.Select(t => t.Url).ToList(), Tabs = list, Selected = Math.Max(0, selected) };
    }

    /// <summary>Oturum kaydını siler (ör. çıkışta geçmiş silinecekse hiçbir adres bırakılmaz).</summary>
    public static void Clear()
    {
        _lastSaved = null;
        Write(new SessionData(), Interlocked.Increment(ref _stamp));
    }
}

public sealed class BookmarkStore
{
    private const string FileName = "bookmarks.json";
    private readonly List<PageEntry> _items = AppData.Load<List<PageEntry>>(FileName);

    public IReadOnlyList<PageEntry> Items => _items;

    /// <summary>Yer imleri değişti (ekleme, silme, klasöre taşıma, içe aktarma): yer imleri çubuğu yenilenir.</summary>
    public event Action? Changed;

    private void Save()
    {
        AppData.Save(FileName, _items);
        Changed?.Invoke();
    }

    public bool Contains(string url) => _items.Any(b => b.Url == url);

    public PageEntry? Find(string url) => _items.FirstOrDefault(b => b.Url == url);

    public void Update(PageEntry entry, string title, string? folder)
    {
        var t = (title ?? "").Trim();
        entry.Title = t.Length > 0 ? t : entry.Url;
        entry.Folder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        Save();
    }

    /// <summary>Kullanılan klasör adları (alfabetik).</summary>
    public IReadOnlyList<string> Folders
        => _items.Select(b => b.Folder).Where(f => !string.IsNullOrEmpty(f)).Select(f => f!)
                 .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Varsa kaldırır, yoksa ekler. Eklendiyse true döner.</summary>
    public bool Toggle(string url, string title)
    {
        var existing = _items.FirstOrDefault(b => b.Url == url);
        if (existing is not null)
        {
            Remove(existing);
            return false;
        }
        _items.Insert(0, new PageEntry { Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title, Time = DateTime.Now });
        Save();
        return true;
    }

    public void Remove(PageEntry entry)
    {
        _items.Remove(entry);
        Save();
        SyncDeletes.Record(new[] { SyncDeletes.Bookmark(entry.Url) });
    }

    public void Clear()
    {
        var gone = _items.Select(i => SyncDeletes.Bookmark(i.Url)).ToList();
        _items.Clear();
        Save();
        SyncDeletes.Record(gone);
    }

    /// <summary>Başka bilgisayarda silinmiş yer imlerini kaldırır (eşitleme).</summary>
    public int RemoveDeleted(Dictionary<string, DateTime> deleted)
    {
        var n = _items.RemoveAll(i => SyncDeletes.IsDeleted(deleted, SyncDeletes.Bookmark(i.Url), i.Time));
        if (n > 0) Save();
        return n;
    }

    /// <summary>Yer imini bir klasöre taşır; <paramref name="folder"/> boş/null ise köke (yer imleri çubuğuna) alır.</summary>
    public void SetFolder(PageEntry entry, string? folder)
    {
        entry.Folder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        Save();
    }

    /// <summary>
    /// İçe aktarılan yer imlerini ekler; aynı adres zaten varsa atlanır. (eklenen, atlanan) döner.
    /// Toplam yer imi sayısı 20.000'i geçmez.
    /// </summary>
    public (int Added, int Skipped) Import(IEnumerable<BookmarkHtml.Item> items)
    {
        int added = 0, skipped = 0;
        var known = new HashSet<string>(_items.Select(i => i.Url), StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (_items.Count >= BookmarkHtml.MaxItems || !known.Add(item.Url)) { skipped++; continue; }
            _items.Add(new PageEntry { Url = item.Url, Title = item.Title, Folder = item.Folder, Time = item.Added ?? DateTime.Now });
            added++;
        }
        if (added > 0) Save();
        return (added, skipped);
    }
}

public sealed class HistoryStore
{
    private const string FileName = "history.json";
    private const int MaxEntries = 5000;

    private readonly List<PageEntry> _items = AppData.Load<List<PageEntry>>(FileName); // en yeni başta
    private readonly DispatcherTimer _saveTimer;

    public HistoryStore()
    {
        // Her gezinmede diske yazmak yerine kısa bir gecikmeyle topluca yaz.
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick += (_, _) => Flush();
    }

    public IReadOnlyList<PageEntry> Items => _items;

    public void Add(string url, string title)
    {
        if (_items.Count > 0 && _items[0].Url == url)
        {
            _items[0].Time = DateTime.Now;
            if (!string.IsNullOrWhiteSpace(title)) _items[0].Title = title;
        }
        else
        {
            _items.Insert(0, new PageEntry { Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title, Time = DateTime.Now });
            if (_items.Count > MaxEntries) _items.RemoveRange(MaxEntries, _items.Count - MaxEntries);
        }
        ScheduleSave();
    }

    /// <summary>Başka tarayıcıdan alınan geçmişi ekler; eklenen kayıt sayısını döndürür.</summary>
    public int Import(IEnumerable<PageEntry> imported)
    {
        var (merged, added) = BrowserImporter.MergeHistory(_items, imported, MaxEntries);
        if (added == 0) return 0;
        _items.Clear();
        _items.AddRange(merged);
        Flush();
        return added;
    }

    /// <summary>Sayfa başlığı geç gelirse son kaydın başlığını günceller.</summary>
    public void UpdateTitle(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        if (_items.Count > 0 && _items[0].Url == url)
        {
            _items[0].Title = title;
            ScheduleSave();
        }
    }

    public void Remove(PageEntry entry)
    {
        _items.Remove(entry);
        ScheduleSave();
    }

    public void Clear()
    {
        _items.Clear();
        Flush();
    }

    public void Flush()
    {
        _saveTimer.Stop();
        AppData.Save(FileName, _items);
    }

    private void ScheduleSave()
    {
        if (!_saveTimer.IsEnabled) _saveTimer.Start();
    }
}

/// <summary>Okuma listesi ve çevrimdışı sayfa arşivi kaydı.</summary>
public sealed class ReadingItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Note { get; set; } = "";
    public bool IsRead { get; set; }
    public bool HasOfflineCopy { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
}

/// <summary>Okuma listesi + yerel çevrimdışı HTML kopyaları (clips/*.html).</summary>
public sealed class ReadingListStore
{
    private const string FileName = "reading-list.json";
    private readonly List<ReadingItem> _items = AppData.Load<List<ReadingItem>>(FileName);

    public IReadOnlyList<ReadingItem> Items => _items;
    public event Action? Changed;

    private static string ClipsFolder => Path.Combine(AppData.Folder, "clips");

    public string OfflinePath(string id) => Path.Combine(ClipsFolder, id + ".html");

    private void Save()
    {
        AppData.Save(FileName, _items);
        Changed?.Invoke();
    }

    public ReadingItem Add(string url, string title, string note = "")
    {
        var existing = _items.FirstOrDefault(i => string.Equals(i.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(title)) existing.Title = title;
            if (!string.IsNullOrWhiteSpace(note)) existing.Note = note;
            Save();
            return existing;
        }
        var item = new ReadingItem
        {
            Url = url,
            Title = string.IsNullOrWhiteSpace(title) ? url : title,
            Note = note,
            Added = DateTime.Now,
        };
        _items.Insert(0, item);
        Save();
        return item;
    }

    public void SaveOfflineHtml(ReadingItem item, string html)
    {
        try
        {
            Directory.CreateDirectory(ClipsFolder);
            var path = OfflinePath(item.Id);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, html);
            File.Move(tmp, path, overwrite: true);
            item.HasOfflineCopy = true;
            Save();
        }
        catch { }
    }

    public string? ReadOfflineHtml(ReadingItem item)
    {
        try
        {
            var path = OfflinePath(item.Id);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch { return null; }
    }

    public void ToggleRead(ReadingItem item)
    {
        item.IsRead = !item.IsRead;
        Save();
    }

    public void UpdateNote(ReadingItem item, string note)
    {
        item.Note = note ?? "";
        Save();
    }

    public void Remove(ReadingItem item)
    {
        _items.Remove(item);
        try
        {
            var path = OfflinePath(item.Id);
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
        Save();
    }
}
