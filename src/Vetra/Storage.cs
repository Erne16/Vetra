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
}

/// <summary>Kullanıcı verisi yalnızca %LOCALAPPDATA%\Vetra altında, düz JSON olarak saklanır.</summary>
public static class AppData
{
    // VETRA_DATA (eski adıyla TARAYICI_DATA) ortam değişkeni verilirse (ör. otomatik testler için)
    // gerçek kullanıcı verisine dokunulmaz.
    public static readonly string Folder = ResolveFolder(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("VETRA_DATA") ?? Environment.GetEnvironmentVariable("TARAYICI_DATA"));

    /// <summary>
    /// Veri klasörünü seçer. Özel klasör verilmediyse "Vetra" kullanılır; uygulamanın eski adıyla ("Tarayici")
    /// kaydedilmiş verisi varsa ilk açılışta tek hamlede yeni klasöre taşınır, böylece geçmiş, yer imleri ve
    /// ayarlar kaybolmaz. Taşıma başarısız olursa (ör. eski sürüm hâlâ açıksa) eski klasör kullanılmaya devam eder.
    /// </summary>
    public static string ResolveFolder(string localAppData, string? custom)
    {
        if (!string.IsNullOrEmpty(custom)) return custom;

        var folder = Path.Combine(localAppData, "Vetra");
        var legacy = Path.Combine(localAppData, "Tarayici");
        if (!Directory.Exists(folder) && Directory.Exists(legacy))
        {
            try
            {
                Directory.Move(legacy, folder);
            }
            catch
            {
                return legacy;
            }
        }
        return folder;
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static T Load<T>(string file) where T : new()
    {
        try
        {
            var path = Path.Combine(Folder, file);
            if (!File.Exists(path)) return new T();
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T();
        }
        catch
        {
            return new T(); // bozuk dosya uygulamayı çökertmesin
        }
    }

    public static void Save<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, file);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
            File.Move(tmp, path, overwrite: true); // yarım yazılmış dosya kalmasın
        }
        catch
        {
            // Disk dolu / izin yok: sessizce geç, tarayıcı çalışmaya devam etsin.
        }
    }
}

/// <summary>"Kaldığım yerden devam et" için son oturumun sekme adresleri (yalnızca yerelde, session.json).</summary>
public sealed class SessionData
{
    public List<string> Urls { get; set; } = new();
    public int Selected { get; set; }
}

public static class SessionStore
{
    private const string FileName = "session.json";

    public static SessionData Load() => AppData.Load<SessionData>(FileName);

    public static void Save(IEnumerable<string> urls, int selected)
        => AppData.Save(FileName, new SessionData { Urls = urls.ToList(), Selected = Math.Max(0, selected) });

    /// <summary>Oturum kaydını siler (ör. çıkışta geçmiş silinecekse hiçbir adres bırakılmaz).</summary>
    public static void Clear() => AppData.Save(FileName, new SessionData());
}

public sealed class BookmarkStore
{
    private const string FileName = "bookmarks.json";
    private readonly List<PageEntry> _items = AppData.Load<List<PageEntry>>(FileName);

    public IReadOnlyList<PageEntry> Items => _items;

    public bool Contains(string url) => _items.Any(b => b.Url == url);

    /// <summary>Varsa kaldırır, yoksa ekler. Eklendiyse true döner.</summary>
    public bool Toggle(string url, string title)
    {
        var existing = _items.FirstOrDefault(b => b.Url == url);
        if (existing is not null)
        {
            _items.Remove(existing);
            AppData.Save(FileName, _items);
            return false;
        }
        _items.Insert(0, new PageEntry { Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title, Time = DateTime.Now });
        AppData.Save(FileName, _items);
        return true;
    }

    public void Remove(PageEntry entry)
    {
        _items.Remove(entry);
        AppData.Save(FileName, _items);
    }

    public void Clear()
    {
        _items.Clear();
        AppData.Save(FileName, _items);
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
