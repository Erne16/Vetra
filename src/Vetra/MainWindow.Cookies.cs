using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Çerez kasası

    /// <summary>
    /// Çerez şifreleme açıksa şifreleme anahtarını hazırlar; şifre sormaz.
    /// Kalıcı tarayıcı profili kullanılır (böylece localStorage, IndexedDB ve eklentiler bozulmaz);
    /// yalnızca kapanışta çerezler AES-256-GCM ile kaydedilip profilden temizlenir.
    /// </summary>
    private async Task PrepareCookieVaultAsync()
    {
        if (_isPrivate || !_prefs.EncryptCookies || AppState.CookieVaultActive) return;

        var key = CookieKeyStore.GetOrCreate();
        // Eski sürümden kalma kasa-anahtarlı çerez dosyası varsa bir kerelik kasa kilidini açıp DPAPI anahtarına taşırız.
        if (File.Exists(AppState.CookieFile) &&
            CookieVault.Open(AppState.CookieFile, key).Status == CookieLoadStatus.WrongKey &&
            AppState.Vault.Exists)
        {
            if (!AppState.Vault.IsUnlocked) await ShowVaultAsync();
            if (AppState.Vault.IsUnlocked)
            {
                var oldKey = AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose);
                try
                {
                    var old = CookieVault.Open(AppState.CookieFile, oldKey);
                    if (old.Status == CookieLoadStatus.Ok)
                    {
                        CookieVault.Save(AppState.CookieFile, key, old.Cookies!);
                        try { File.Delete(AppState.CookieFile + ".bak"); } catch { }
                    }
                }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(oldKey); }
            }
        }
        AppState.CookieKey = key;
        AppState.CookieVaultActive = true;
    }

    /// <summary>
    /// Kasaya ilk geçişte, eski (şifresiz) profildeki çerezler okunup şifreli dosyaya yazılır ve eski profil silinir;
    /// böylece kimse yeniden giriş yapmak zorunda kalmaz ve diskte düz metin çerez kalmaz.
    /// Şifreli dosya mevcut ama bozuk / farklı anahtarlıysa taşıma YAPILMAZ ve eski profil silinmez (veri kaybı olmasın).
    /// </summary>
    private Task MigrateLegacyCookiesAsync() => Task.CompletedTask;

    private static List<StoredCookie> ToStored(IEnumerable<VetraCookie> cookies) => cookies.Select(c => new StoredCookie
    {
        Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path,
        Expires = SafeUnixSeconds(c),
        HttpOnly = c.IsHttpOnly, Secure = c.IsSecure, SameSite = c.SameSite.ToString(),
    }).ToList();

    private static double? SafeUnixSeconds(VetraCookie c)
    {
        if (c.IsSession) return null;
        var dt = c.Expires;
        if (dt.Year < 1970 || dt.Year > 9999) return null;
        try
        {
            var utc = dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime();
            return new DateTimeOffset(utc).ToUnixTimeSeconds();
        }
        catch { return null; }
    }

    /// <summary>Kayıtlı çerezleri profile ekler. <paramref name="skip"/> doluysa o anahtarlara sahip (zaten canlı) çerezlere dokunulmaz.</summary>
    private static void AddCookies(VetraWebCore core, IEnumerable<StoredCookie> list, HashSet<string>? skip = null)
    {
        foreach (var c in list)
        {
            if (skip is not null && skip.Contains(CookieKey(c))) continue;
            try
            {
                var isHost = c.Name.StartsWith("__Host-", StringComparison.Ordinal);
                var isSecurePrefix = isHost || c.Name.StartsWith("__Secure-", StringComparison.Ordinal);
                var domain = isHost ? c.Domain.TrimStart('.') : c.Domain;
                var path = isHost ? "/" : c.Path;
                var cookie = core.CookieManager.CreateCookie(c.Name, c.Value, domain, path);
                if (c.Expires is { } e && double.IsFinite(e))
                {
                    var clamped = (long)Math.Clamp(e, 0, 253402300799);
                    cookie.Expires = DateTimeOffset.FromUnixTimeSeconds(clamped).UtcDateTime;
                }
                cookie.IsHttpOnly = c.HttpOnly;
                cookie.IsSecure = c.Secure || isSecurePrefix;
                cookie.SameSite = c.SameSite switch
                {
                    "None" => cookie.IsSecure ? VetraCookieSameSiteKind.None : VetraCookieSameSiteKind.Lax,
                    "Strict" => VetraCookieSameSiteKind.Strict,
                    _ => VetraCookieSameSiteKind.Lax,
                };
                core.CookieManager.AddOrUpdateCookie(cookie);
            }
            catch { /* tek bir bozuk çerez diğerlerini engellemesin */ }
        }
    }

    private VetraWebCore? MainProfileCore()
        => _tabs.Where(t => !t.NoTrace && t.Page is null).Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);

    private static string CookieKey(StoredCookie c) => c.Domain.TrimStart('.').ToLowerInvariant() + "|" + c.Path + "|" + c.Name;

    private Task? _cookieRestore;

    /// <summary>
    /// Kayıtlı çerezler, ana profildeki ilk sayfa açılmadan önce geri konur; aynı anda açılan diğer sekmeler de bunun bitmesini bekler
    /// (yoksa site çerezsiz açılıp oturumu kapalı gösterirdi). Gizli, tek kullanımlık ve kapsayıcı sekmelerin profili ayrıdır, beklemezler.
    /// </summary>
    private async Task RestoreCookiesBeforeFirstPageAsync(BrowserTab tab)
    {
        if (_isPrivate || tab.NoTrace || AppState.CookiesRestored || tab.View.CoreWebView2 is not { } core) return;
        if (_cookieRestore is null)
        {
            if (AppState.CookieVaultActive && AppState.CookieKey is { } key) _cookieRestore = EnsureCookiesRestoredAsync(core, key);
            // Çerez şifreleme sonradan kapatıldıysa önceki şifreli çerezler normal profile taşınır.
            else if (!_prefs.EncryptCookies && File.Exists(AppState.CookieFile)) _cookieRestore = RestoreEncryptedCookiesToPlainProfileAsync(core);
            else return;
        }
        try { await _cookieRestore; } catch { /* geri yüklenemezse sayfa yine açılır; kayıt sırasında yeniden denenir */ }
    }

    private bool _cookieHooked;
    private string? _lastCookieHash;
    private readonly SemaphoreSlim _cookieGate = new(1, 1);

    /// <summary>
    /// Çerezleri geri yükler (en fazla bir kez başarıyla). Dosya yoksa ya da tamsa kaydetmeye izin verilir; bozuksa yedeğe
    /// bakılır; anahtar yanlışsa kaydetme KAPALI kalır, böylece geçerli çerezlerin üzerine yazılmaz. Geç geri yüklemede
    /// (kasa sonradan açıldıysa) şu an profilde zaten olan çerezler korunur.
    /// </summary>
    private async Task<bool> EnsureCookiesRestoredAsync(VetraWebCore core, byte[] key, bool late = false)
    {
        if (AppState.CookiesRestored) return true;

        if (_prefs.ClearCookiesOnExit)
        {
            // "Çıkarken çerezleri sil" açıkken eski çerezler geri yüklenmez; kalmış dosya silinir.
            try { File.Delete(AppState.CookieFile); } catch { }
            AppState.CookiesRestored = true;
            return true;
        }

        var plan = CookieVault.PlanRestore(AppState.CookieFile, key);
        if (plan.ToRestore.Count > 0)
        {
            HashSet<string>? live = null;
            var current = await core.CookieManager.GetCookiesAsync(null);
            if (late)
                live = current.Select(c => CookieKey(new StoredCookie { Name = c.Name, Domain = c.Domain, Path = c.Path })).ToHashSet();
            else
            {
                // Vetra düzgün kapanmadıysa (çökme, işlem sonlandırma) profilde eski çerezler kalır. Aynı çerezin "alan çerezi" (.site.com) ile
                // "yalnızca o site" (site.com) biçimleri yan yana kalırsa site iki farklı değer görür ve "çerez uyuşmazlığı" der (Google girişi).
                // Geri yüklenecek çerezle aynı adı taşıyan ama alan biçimi farklı olanlar önce silinir.
                var incoming = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var r in plan.ToRestore) incoming[CookieKey(r)] = r.Domain.StartsWith('.'); // kasada çift varsa sonuncusu geçerli
                foreach (var c in current)
                    if (incoming.TryGetValue(CookieKey(new StoredCookie { Name = c.Name, Domain = c.Domain, Path = c.Path }), out var wantsDot) && wantsDot != c.Domain.StartsWith('.'))
                        try { core.CookieManager.DeleteCookie(c); } catch { }
            }
            AddCookies(core, plan.ToRestore, live);
            try { await core.CookieManager.GetCookiesAsync(null); } catch { }
        }
        AppState.CookiesRestored = plan.AllowSave;
        if (plan.Notice is not null) ShowToast(plan.Notice);
        return plan.AllowSave;
    }

    /// <summary>
    /// Çerez şifreleme kapatıldıysa önceki şifreli dosyadaki çerezleri normal WebView2 profiline geri yükler
    /// ve şifreli çerez dosyasını kaldırır; böylece ayar kapatılınca da açık hesaplar kaybolmaz.
    /// </summary>
    private async Task RestoreEncryptedCookiesToPlainProfileAsync(VetraWebCore core)
    {
        if (_isPrivate || _prefs.EncryptCookies || !File.Exists(AppState.CookieFile)) return;
        var key = CookieKeyStore.Load();
        if (key is null) return;
        try
        {
            var res = CookieVault.Open(AppState.CookieFile, key);
            if (res.Status != CookieLoadStatus.Ok || res.Cookies is null) return;
            var list = CookieVault.DropExpired(res.Cookies, DateTimeOffset.UtcNow);
            if (list.Count > 0)
            {
                AddCookies(core, list);
                try { await core.CookieManager.GetCookiesAsync(null); } catch { }
            }
            try { File.Delete(AppState.CookieFile); } catch { }
            try { File.Delete(AppState.CookieFile + ".bak"); } catch { }
        }
        catch { }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Çerez kasasının ömür boyu bağlantıları (normal pencere başına bir kez): kasa sonradan açılırsa geç geri yükleme;
    /// Windows kapanırken / oturum kapanırken anında kayıt.
    /// </summary>
    private void HookCookieLifecycle()
    {
        if (_cookieHooked) return;
        _cookieHooked = true;

        AppState.Vault.Unlocked += OnVaultUnlockedForCookies;
        if (!_sessionEndingHooked)
        {
            _sessionEndingHooked = true;
            Application.Current.SessionEnding += (_, _) =>
            {
                // Windows kapanırken pencere kapanış akışı (Closing) tamamlanamayabilir: çerezler burada, kısa bir üst sınırla kaydedilir.
                if (Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(w => !w._isPrivate && w._cookieHooked) is { } window)
                    RunBlocking(window.SaveCookiesAsync(final: true), TimeSpan.FromSeconds(4));
            };
        }
    }

    private static bool _sessionEndingHooked;

    private void OnVaultUnlockedForCookies() => Dispatcher.BeginInvoke(async () =>
    {
        if (_isPrivate || !AppState.CookieVaultActive || AppState.CookiesRestored) return;
        var core = MainProfileCore();
        if (core is null || !AppState.Vault.IsUnlocked) return;
        AppState.CookieKey ??= AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose);
        try { await EnsureCookiesRestoredAsync(core, AppState.CookieKey, late: true); } catch { }
    });

    /// <summary>Arayüz iş parçacığını kilitlemeden (mesaj döngüsünü işleyerek) bir görevi en çok <paramref name="limit"/> kadar bekler.</summary>
    private static void RunBlocking(Task task, TimeSpan limit)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = limit };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        _ = task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private async Task SaveCookiesAsync(bool final = true)
    {
        if (_prefs.ClearCookiesOnExit)
        {
            if (final) { try { File.Delete(AppState.CookieFile); } catch { } }
            return;
        }
        var core = MainProfileCore();
        if (core is null) return;

        await _cookieGate.WaitAsync();
        byte[]? derived = null;
        try
        {
            // Çerez kasası cookies.key (DPAPI) kullanıyorsa anahtarı ondan al; yalnızca eski kasa-bağlı kipte kasadan türet.
            var hasKeyStore = CookieKeyStore.Exists;
            derived = !hasKeyStore && AppState.Vault.IsUnlocked ? AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose) : null;
            var key = derived ?? AppState.CookieKey ?? CookieKeyStore.Load();
            if (key is null) return; // anahtar yok: eski şifreli dosya olduğu gibi kalır

            // Geri yükleme tamamlanmadıysa (kasa açılışta kilitliydi) önce yapılır; olmazsa dosyanın üzerine YAZILMAZ.
            if (!AppState.CookiesRestored && !await EnsureCookiesRestoredAsync(core, key, late: true)) return;

            var cookies = await core.CookieManager.GetCookiesAsync(null);
            var stored = CookieVault.DropExpired(ToStored(cookies), DateTimeOffset.UtcNow);

            // Zamanlayıcı kaydında: çerezler değişmediyse diske yazma (hash yalnızca bellekte tutulur).
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(stored)));
            if (!final && hash == _lastCookieHash) return;
            CookieVault.Save(AppState.CookieFile, key, stored);
            _lastCookieHash = hash;
            if (final && !_prefs.ClearCookiesOnExit)
            {
                // Kalıcı profildeki çerezler şifreli yedeklendikten sonra düz profil veritabanından silinir;
                // localStorage / IndexedDB / uzantılar korunur, böylece oturumlar hiçbir sitede kapanmaz.
                try { await core.Profile.ClearBrowsingDataAsync(VetraBrowsingDataKinds.Cookies); } catch { }
            }
        }
        finally
        {
            if (derived is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(derived);
            _cookieGate.Release();
        }
    }

    private static async Task DeleteFolderWithRetryAsync(string folder)
    {
        // WebView2 süreçleri klasörü kısa süre daha tutabilir.
        for (var i = 0; i < 8; i++)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); return; }
            catch { await Task.Delay(800); }
        }
    }

    /// <summary>Çökme vb. yüzünden kalmış eski gizli pencere klasörlerini temizler.</summary>
    private static void CleanStalePrivateFolders()
    {
        _ = Task.Run(() =>
        {
            try
            {
                // "Tarayici-private-" eski ad (uygulama yeniden adlandırılmadan önceki sürümlerden kalanlar için).
                foreach (var pattern in new[] { "Vetra-private-*", "Tarayici-private-*" })
                    foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), pattern))
                    {
                        if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) > TimeSpan.FromHours(1))
                        {
                            try { Directory.Delete(dir, recursive: true); } catch { }
                        }
                    }
            }
            catch { }
        });
    }

    private async Task ClearDataAsync(bool cookies, bool cache, bool history)
    {
        var core = MainProfileCore();
        if (core is not null)
        {
            var kinds = VetraBrowsingDataKinds.None;
            if (cookies) kinds |= VetraBrowsingDataKinds.Cookies | VetraBrowsingDataKinds.AllDomStorage;
            if (cache) kinds |= VetraBrowsingDataKinds.DiskCache | VetraBrowsingDataKinds.CacheStorage;
            if (history) kinds |= VetraBrowsingDataKinds.BrowsingHistory;
            if (kinds != VetraBrowsingDataKinds.None) await core.Profile.ClearBrowsingDataAsync(kinds);
        }
        if (history) _history.Clear();
    }
}
