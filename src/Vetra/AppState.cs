using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Vetra;

/// <summary>Tüm pencerelerin (normal ve gizli) paylaştığı durum: ayarlar, filtreler, yer imleri, geçmiş, şifre kasası.</summary>
public static class AppState
{
    public static readonly Prefs Settings = Prefs.Load();
    public static readonly FilterEngine Filters = new();
    public static readonly CosmeticFilter Cosmetic = new();
    public static readonly ScriptletRules Scriptlets = new();
    public static readonly PhishingShield Phishing = new();
    public static readonly BookmarkStore Bookmarks = new();
    public static readonly HistoryStore History = new();
    public static readonly ReadingListStore ReadingList = new();
    public static readonly NotesStore Notes = new();
    public static readonly TodoStore Todos = new();

    /// <summary>Şifre kasası: ana parola olmadan açılamayan, yalnızca bu bilgisayardaki tek dosya.</summary>
    public static readonly PasswordVault Vault = new(Path.Combine(AppData.Folder, "vault.vetra"));
    /// <summary>Şifre listesindeki site simgeleri; şifrelerle birlikte kilitlenir.</summary>
    public static readonly VaultIcons VaultIcons = new(Vault, Path.Combine(AppData.Folder, "vault.icons"));

    // ------------------------------------------------------------------ Tuzak dosyalar

    public static Honeypot? Decoys { get; private set; }
    private static readonly SemaphoreSlim _decoyGate = new(1, 1);
    private static bool _decoysDesired;

    /// <summary>Tuzak dosyaları sıraya alarak açar/kapatır; hızlı aç-kapa işlemlerinde yarış oluşmaz.</summary>
    public static void SetDecoys(bool on)
    {
        _decoysDesired = on;
        _ = Task.Run(async () =>
        {
            await _decoyGate.WaitAsync();
            try
            {
                var want = _decoysDesired;
                if (!want)
                {
                    var old = Decoys;
                    Decoys = null;
                    if (old is not null) { old.Disarm(); old.Dispose(); }
                    else MakeDecoys().Disarm();
                    return;
                }
                if (Decoys is not null) return;
                var h = MakeDecoys();
                h.Triggered += (path, kind) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var w = System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault(x => x.IsActive)
                            ?? System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
                    w?.ShowDecoyAlert(path, kind);
                }));
                try
                {
                    h.Arm();
                    if (!_decoysDesired) { h.Disarm(); h.Dispose(); return; }
                    Decoys = h;
                }
                catch { h.Dispose(); }
            }
            finally { _decoyGate.Release(); }
        });
    }

    public static void DisarmDecoysSync()
    {
        _decoysDesired = false;
        var old = Decoys;
        Decoys = null;
        if (old is not null) { old.Disarm(); old.Dispose(); }
        else MakeDecoys().Disarm();
    }

    private static Honeypot MakeDecoys() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Path.Combine(AppData.Folder, "decoys.txt"), DecoyLogFile);

    public static string DecoyLogFile => Path.Combine(AppData.Folder, "decoy-alerts.log");

    // ------------------------------------------------------------------ Çerez kasası

    public static string CookieFile => Path.Combine(AppData.Folder, "cookies.vetra");

    /// <summary>Çerez kasası modunda bu oturumun geçici profil klasörü (eski sürüm artığı temizlikleri için).</summary>
    public static string? CookieSessionFolder { get; private set; }

    /// <summary>Çerez şifreleme bu oturumda etkin (kapanışta çerezler şifreli kaydedilip profilden silinir).</summary>
    public static bool CookieVaultActive { get; set; }

    /// <summary>Çerez dosyasını açan/kaydeden anahtar; kasa kilitlenince bile oturum boyunca bellekte kalır (çerezler zaten tarayıcı belleğinde).</summary>
    public static byte[]? CookieKey { get; set; }

    public static bool CookiesRestored { get; set; }

    private static FileStream? _cookieLock;

    /// <summary>
    /// Geçici profil klasörünü oluşturur. Klasöre süreç boyunca açık kalan bir kilit dosyası konur; böylece
    /// çökmeden kalan eski klasörler, çalışan başka bir örneğe dokunmadan güvenle silinebilir.
    /// </summary>
    public static string StartCookieSession()
    {
        if (CookieSessionFolder is not null) return CookieSessionFolder;
        var folder = Path.Combine(Path.GetTempPath(), "Vetra-session-" + Guid.NewGuid().ToString("N"));
        CreateRestrictedDirectory(folder);
        _cookieLock = new FileStream(Path.Combine(folder, "alive.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        CookieSessionFolder = folder;
        return folder;
    }

    /// <summary>
    /// Geçici oturum klasörünü, izinleri yalnızca geçerli Windows kullanıcısına verilmiş olarak TEK ADIMDA oluşturur
    /// (önce oluşturup sonra kısıtlamak, arada başkalarının okuyabileceği kısa bir aralık bırakırdı).
    /// </summary>
    private static void CreateRestrictedDirectory(string folder)
    {
        try
        {
            if (WindowsIdentity.GetCurrent().User is { } sid)
            {
                var acl = new DirectorySecurity();
                acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                acl.AddAccessRule(new FileSystemAccessRule(
                    sid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                new DirectoryInfo(folder).Create(acl);
                return;
            }
        }
        catch { /* NTFS dışındaki dosya sistemlerinde açılışı durdurma: aşağıda normal oluşturulur */ }
        Directory.CreateDirectory(folder);
    }

    public static void EndCookieSession()
    {
        CookieKeeper.End();
        var folder = CookieSessionFolder;
        CookieSessionFolder = null;
        try { _cookieLock?.Dispose(); } catch { }
        _cookieLock = null;
        if (folder is null) return;
        try
        {
            // Uygulama kapanırken WebView2 süreçleri dosyaları hâlâ tutabilir ve bu süreç silmeyi bitiremeden sona erebilir:
            // bu yüzden ayrı, görünmez bir komut birkaç saniye bekleyip klasörü siler.
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c ping -n 6 127.0.0.1 >nul & rmdir /s /q \"{folder}\"")
            { CreateNoWindow = true, UseShellExecute = false, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden };
            System.Diagnostics.Process.Start(psi);
        }
        catch { /* olmazsa bir sonraki açılışta CleanStaleCookieSessions siler */ }
    }

    /// <summary>Çökme vb. yüzünden kalmış, kilidi bırakılmış eski oturum klasörlerini (içlerinde düz metin çerez olabilir) siler.</summary>
    public static void CleanStaleCookieSessions()
    {
        _ = Task.Run(() =>
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), "Vetra-session-*"))
                {
                    try
                    {
                        // Kilit dosyası açılabiliyorsa sahibi çalışmıyordur.
                        using (new FileStream(Path.Combine(dir, "alive.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) { }
                        Directory.Delete(dir, recursive: true);
                    }
                    catch { }
                }
            }
            catch { }
        });
    }

    /// <summary>Bu oturumda engellenen toplam istek ve alan adına göre dağılımı.</summary>
    public static int TotalBlocked;
    public static readonly Dictionary<string, int> BlockedByHost = new(StringComparer.OrdinalIgnoreCase);

    private static bool _filtersStarted;

    /// <summary>Kayıtlı filtre kurallarının yüklenmesi; ilk sayfa korumasız açılmasın diye beklenir.</summary>
    public static Task FiltersLoaded { get; private set; } = Task.CompletedTask;
    private static DispatcherTimer? _lockTimer;
    private static bool _vaultHooked;

    /// <summary>İlk açılıştaki "Mutlak sessizlik modu ister misiniz?" sorusu henüz yanıtlanmadı: yanıt gelene kadar mod açıkmış gibi davranılır.</summary>
    public static bool AskingSilence { get; set; }

    public static void ApplySilence() => AppNet.SilentMode = Settings.SilentMode || AskingSilence;

    /// <summary>Soru yanıtlandı (null: yanıtlanmadan geçildi, ayar olduğu gibi kalır). Bekletilen liste güncellemesi, mod kapalıysa şimdi yapılır.</summary>
    public static void AnswerSilence(bool? silent)
    {
        var waiting = AskingSilence;
        AskingSilence = false;
        if (silent is { } value) Settings.SilentMode = value;
        Settings.FirstRunDone = true;
        if (waiting) StartCustomize.HideNew(Settings); // ilk kez kullanan kişi için her şey yenidir: "Yeni" etiketi anlamsız olur
        try { Settings.Save(); } catch { }
        ApplySilence();
        if (waiting && _filtersStarted) _ = Task.Run(UpdateInBackgroundAsync);
    }

    /// <summary>Filtre kurallarını (bir kez) arka planda yükler.</summary>
    public static void EnsureFilters()
    {
        if (_filtersStarted) return;
        _filtersStarted = true;
        Scriptlets.Changed += () => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            foreach (var window in Application.Current.Windows.OfType<MainWindow>()) window.RefreshPageProtection();
        });
        FiltersLoaded = Task.Run(() =>
        {
            ListUpdater.LoadInto(Filters, Cosmetic);
            DebugTrace.Mark("filtre kuralları yüklendi");
        });
        if (!AskingSilence) _ = Task.Run(UpdateInBackgroundAsync);
    }

    private static async Task UpdateInBackgroundAsync()
    {
        try { await FiltersLoaded; } catch { /* yerel listeler okunamadı: aşağıda yeniden indirilebilir */ }
        // İlk açılışta ve haftada bir: EasyList / EasyPrivacy easylist.to'dan arka planda indirilir (ayarlardan kapatılabilir).
        if (Settings.AutoUpdateLists && !AppNet.SilentMode && ListUpdater.NeedsUpdate())
        {
            try { await ListUpdater.UpdateAsync(Filters, Cosmetic, userInitiated: false); } catch { /* çevrimdışı: bir sonraki açılışta yeniden denenir */ }
        }
        if (Settings.AutoUpdateLists && !AppNet.SilentMode && RevocationList.NeedsUpdate(Vetra.Cef.CefRuntimeHost.CacheRoot))
        {
            try { await RevocationList.UpdateAsync(Vetra.Cef.CefRuntimeHost.CacheRoot, userInitiated: false); } catch { /* bir sonraki açılışta yeniden denenir */ }
        }
        if (Settings.DrmEnabled && !AppNet.SilentMode && WidevineModule.NeedsUpdate(Vetra.Cef.CefRuntimeHost.CacheRoot))
        {
            try { await WidevineModule.UpdateAsync(Vetra.Cef.CefRuntimeHost.CacheRoot, userInitiated: false); } catch { /* bir sonraki açılışta yeniden denenir */ }
        }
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

    // ------------------------------------------------------------------ Şifre kasası: otomatik kilit

    /// <summary>
    /// Kasanın otomatik kilit düzenini kurar (bir kez): boşta kalma süresi, Windows oturumu kilitlenince ve bilgisayar uykuya geçince kilitlenir.
    /// UI iş parçacığından çağrılmalıdır.
    /// </summary>
    public static void HookVault()
    {
        if (_vaultHooked) return;
        _vaultHooked = true;

        _lockTimer = new DispatcherTimer();
        _lockTimer.Tick += (_, _) => Vault.Lock();
        Vault.Locked += () =>
        {
            _lockTimer?.Stop();
            SecretClipboard.ClearNow();
        };
        // Eski biçimden taşınırken ya da ana parola değişirken kasa anahtarı yenilenir: Windows ile açma kaydı ve çerez kasası yeni anahtara aktarılır.
        Vault.KeyRotated += (oldKey, newKey) =>
        {
            QuickUnlock.OnKeyRotated(newKey);
            if (CookieKeyStore.Exists) return;
            if (CookieKey is not null)
            {
                CryptographicOperations.ZeroMemory(CookieKey);
                CookieKey = PasswordVault.SubKey(newKey, CookieVault.KeyPurpose);
            }
            try
            {
                var oldCookieKey = PasswordVault.SubKey(oldKey, CookieVault.KeyPurpose);
                var newCookieKey = PasswordVault.SubKey(newKey, CookieVault.KeyPurpose);
                try
                {
                    var cookies = CookieVault.Load(CookieFile, oldCookieKey);
                    if (cookies is not null)
                    {
                        CookieVault.Save(CookieFile, newCookieKey, cookies);
                        try { File.Delete(CookieFile + ".bak"); } catch { }
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(oldCookieKey);
                    CryptographicOperations.ZeroMemory(newCookieKey);
                }
            }
            catch { }
        };

        var dispatcher = Dispatcher.CurrentDispatcher;
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                dispatcher.BeginInvoke(() => Vault.Lock());
        };
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Suspend) dispatcher.BeginInvoke(() => Vault.Lock());
        };
    }

    /// <summary>Kasa kullanıldı: boşta kalma sayacını sıfırlar. Kasa açılınca ve her işlemde çağrılır.</summary>
    public static void TouchVault()
    {
        if (_lockTimer is null || !Vault.IsUnlocked) return;
        _lockTimer.Stop();
        var minutes = Settings.VaultAutoLockMinutes;
        if (minutes <= 0) return;
        _lockTimer.Interval = TimeSpan.FromMinutes(minutes);
        _lockTimer.Start();
    }

    private static readonly UnlockThrottle _unlockThrottle = new();

    public static TimeSpan UnlockRetryRemaining(DateTime? nowUtc = null) => _unlockThrottle.RetryRemaining(nowUtc);
    public static void RecordUnlockFailure(DateTime? nowUtc = null) => _unlockThrottle.RecordFailure(nowUtc);
    public static void ResetUnlockFailures() => _unlockThrottle.Reset();
}
