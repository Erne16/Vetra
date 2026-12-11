using System.IO;
using System.Security.Cryptography;

namespace Vetra;

/// <summary>
/// Tuzak dosyalar: bilgi çalan zararlıların taradığı bilinen tarayıcı yollarına (Chrome, Edge, Brave, Vivaldi, Opera)
/// rastgele içerikli sahte "Login Data" / "Cookies" / "Web Data" dosyaları koyar ve değişirse uyarır.
///
/// Güvenlik kuralları: yalnızca o tarayıcının "User Data" klasörü HİÇ yoksa oluşturulur (gerçek bir tarayıcı verisine
/// asla dokunulmaz); gerçek bir tarayıcı sonradan kurulursa tuzak o klasörden çekilir; yalnızca kendi oluşturduğumuz
/// dosya ve klasörler (bildirim dosyasında kayıtlı) silinir. Dosyalarda gerçek veri yoktur.
///
/// Sınır (kullanıcıya da söylenir): yönetici hakkı olmadan dosyanın yalnızca değiştirilmesi, silinmesi, yeniden
/// adlandırılması görülür; salt okuma/kopyalama görülmez ve hangi programın yaptığı bilinmez.
/// </summary>
public sealed class Honeypot : IDisposable
{
    private readonly string _local, _roaming, _manifest, _log;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _dirs = new();
    private List<string> _roots = new();

    /// <summary>(dosya yolu, olay türü). İş parçacığı havuzundan çağrılır.</summary>
    public event Action<string, string>? Triggered;

    public Honeypot(string localAppData, string roamingAppData, string manifestFile, string logFile)
    {
        _local = localAppData; _roaming = roamingAppData; _manifest = manifestFile; _log = logFile;
    }

    public IReadOnlyCollection<string> Files { get { lock (_gate) return _files.ToList(); } }
    internal int ActiveWatcherCount { get { lock (_gate) return _watchers.Count; } }

    /// <summary>(kök klasör, kökün altındaki tuzak dosyaların göreli yolları) çiftleri.</summary>
    public IEnumerable<(string Root, string[] Files)> Plan()
    {
        yield return (Path.Combine(_local, "Google", "Chrome", "User Data"), new[] { "Local State", @"Default\Login Data", @"Default\Network\Cookies", @"Default\Web Data" });
        yield return (Path.Combine(_local, "Microsoft", "Edge", "User Data"), new[] { "Local State", @"Default\Login Data", @"Default\Network\Cookies", @"Default\Web Data" });
        yield return (Path.Combine(_local, "BraveSoftware", "Brave-Browser", "User Data"), new[] { "Local State", @"Default\Login Data", @"Default\Network\Cookies", @"Default\Web Data" });
        yield return (Path.Combine(_local, "Vivaldi", "User Data"), new[] { "Local State", @"Default\Login Data", @"Default\Network\Cookies", @"Default\Web Data" });
        yield return (Path.Combine(_roaming, "Opera Software", "Opera Stable"), new[] { "Local State", "Login Data", @"Network\Cookies", "Web Data" });
    }

    /// <summary>Tuzakları kurar ve izlemeyi başlatır. Kaç tuzak dosyanın hazır olduğunu döndürür.</summary>
    public int Arm()
    {
        lock (_gate)
        {
            StopWatchers();
            LoadManifest();
            RemoveForeignRoots();
            foreach (var (root, rels) in Plan())
            {
                bool ours = _roots.Contains(root, StringComparer.OrdinalIgnoreCase);
                if (Directory.Exists(root) && !ours) continue; // gerçek tarayıcı verisi: dokunma
                try
                {
                    if (!ours) { MakeDirs(root); _roots.Add(root); }
                    foreach (var rel in rels)
                    {
                        var path = Path.Combine(root, rel);
                        MakeDirs(Path.GetDirectoryName(path)!);
                        if (!File.Exists(path))
                        {
                            var content = rel.Equals("Local State", StringComparison.OrdinalIgnoreCase) ? DecoyLocalState() : Decoy();
                            File.WriteAllBytes(path, content);
                        }
                        _files.Add(path);
                    }
                }
                catch { /* yazılamayan konum atlanır */ }
            }
            SaveManifest();
            foreach (var root in _roots.Where(Directory.Exists)) StartWatcher(root);
            return _files.Count(File.Exists);
        }
    }

    /// <summary>Kendi oluşturduğumuz her şeyi siler ve izlemeyi durdurur.</summary>
    public void Disarm()
    {
        lock (_gate)
        {
            StopWatchers();
            LoadManifest();
            foreach (var f in _files) try { File.Delete(f); } catch { }
            foreach (var d in _dirs.OrderByDescending(x => x.Length))
                try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            _files.Clear(); _dirs.Clear(); _roots.Clear();
            try { File.Delete(_manifest); } catch { }
        }
    }

    public void Dispose() { lock (_gate) StopWatchers(); }

    // ------------------------------------------------------------------ içerik

    /// <summary>SQLite başlığı + rastgele bayt: sıradan bir veritabanı gibi görünür, içinde gerçek veri yoktur.</summary>
    private static byte[] Decoy()
    {
        var size = 24 * 1024 + RandomNumberGenerator.GetInt32(0, 24 * 1024);
        var data = RandomNumberGenerator.GetBytes(size);
        var header = System.Text.Encoding.ASCII.GetBytes("SQLite format 3\0");
        Array.Copy(header, data, header.Length);
        return data;
    }

    /// <summary>Chromium'un Local State yapısını taklit eden rastgele anahtar dosyası; gerçek şifre içermez.</summary>
    private static byte[] DecoyLocalState()
    {
        var keyBytes = new byte[5 + 48];
        System.Text.Encoding.ASCII.GetBytes("DPAPI").CopyTo(keyBytes, 0);
        RandomNumberGenerator.Fill(keyBytes.AsSpan(5));
        var json = System.Text.Json.JsonSerializer.Serialize(new { os_crypt = new { encrypted_key = Convert.ToBase64String(keyBytes) } });
        return System.Text.Encoding.UTF8.GetBytes(json);
    }

    private void MakeDirs(string dir)
    {
        var missing = new Stack<string>();
        for (var d = dir; !string.IsNullOrEmpty(d) && !Directory.Exists(d); d = Path.GetDirectoryName(d)) missing.Push(d);
        while (missing.Count > 0)
        {
            var d = missing.Pop();
            Directory.CreateDirectory(d);
            if (!_dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) _dirs.Add(d);
        }
    }

    // ------------------------------------------------------------------ bildirim dosyası

    private void LoadManifest()
    {
        _files = new(StringComparer.OrdinalIgnoreCase); _dirs = new(); _roots = new();
        try
        {
            if (!File.Exists(_manifest)) return;
            foreach (var line in File.ReadAllLines(_manifest))
            {
                if (line.Length < 3 || line[1] != '|') continue;
                var p = line[2..];
                if (line[0] == 'F') _files.Add(p);
                else if (line[0] == 'D') _dirs.Add(p);
                else if (line[0] == 'R') _roots.Add(p);
            }
        }
        catch { }
    }

    private void SaveManifest()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_manifest)!);
            var lines = _roots.Select(r => "R|" + r).Concat(_dirs.Select(d => "D|" + d)).Concat(_files.Select(f => "F|" + f));
            var temp = _manifest + ".tmp";
            File.WriteAllLines(temp, lines);
            File.Move(temp, _manifest, overwrite: true);
        }
        catch { }
    }

    /// <summary>Kökün altında bizim olmayan bir dosya varsa gerçek bir tarayıcı kurulmuştur: tuzağı o kökten çek.</summary>
    private void RemoveForeignRoots()
    {
        foreach (var root in _roots.ToList())
        {
            if (!Directory.Exists(root)) { StopWatcher(root); _roots.Remove(root); continue; }
            bool foreign;
            try { foreign = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any(f => !_files.Contains(f)); }
            catch { foreign = true; }
            if (!foreign) continue;
            StopWatcher(root);
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var f in _files.Where(f => string.Equals(f, root, StringComparison.OrdinalIgnoreCase) || f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                try { File.Delete(f); } catch { }
                _files.Remove(f);
            }
            _dirs.RemoveAll(d => string.Equals(d, root, StringComparison.OrdinalIgnoreCase) || d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            _roots.Remove(root);
        }
    }

    // ------------------------------------------------------------------ izleme

    private void StartWatcher(string root)
    {
        StopWatcher(root);
        try
        {
            var w = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = false,
            };
            w.Changed += (_, e) => OnEvent(root, e.FullPath, "değiştirildi");
            w.Deleted += (_, e) => OnEvent(root, e.FullPath, "silindi");
            w.Renamed += (_, e) => OnEvent(root, e.OldFullPath, "yeniden adlandırıldı");
            w.Created += (_, e) => OnEvent(root, e.FullPath, "oluşturuldu");
            w.EnableRaisingEvents = true;
            _watchers[root] = w;
        }
        catch { }
    }

    private void StopWatcher(string root)
    {
        if (_watchers.Remove(root, out var w))
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
        }
    }

    private void StopWatchers()
    {
        foreach (var w in _watchers.Values) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch { } }
        _watchers.Clear();
    }

    private void OnEvent(string root, string path, string kind)
    {
        bool known;
        lock (_gate)
        {
            known = _files.Contains(path);
            if (!known)
            {
                // Bizim olmayan bir yol: ya bir klasör olayı ya da gerçek bir tarayıcı kuruldu. Alarm verme; dosyaları çek.
                if (kind == "oluşturuldu" && !Directory.Exists(path)) { /* yeni dosya */ } else return;
                try { RemoveForeignRoots(); SaveManifest(); } catch { }
                return;
            }
            var now = DateTime.UtcNow;
            if (_recent.TryGetValue(path + "|" + kind, out var last) && now - last < TimeSpan.FromSeconds(3)) return;
            _recent[path + "|" + kind] = now;
        }
        try { File.AppendAllText(_log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{kind}\t{path}{Environment.NewLine}"); } catch { }
        Triggered?.Invoke(path, kind);
    }
}
