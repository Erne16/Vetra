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
    /// yalnızca kapanışta çerezler AES-256-GCM ile kaydedilip profilden temizlenir (bkz. CookieKeeper).
    /// </summary>
    private async Task PrepareCookieVaultAsync()
    {
        if (_isPrivate) return;
        await CookieKeeper.WaitForFinishAsync();
        if (!_prefs.EncryptCookies || AppState.CookieVaultActive) return;

        var key = CookieKeyStore.GetOrCreate();
        // Eski sürümden kalma kasa-anahtarlı çerez dosyası varsa bir kerelik kasa kilidini açıp DPAPI anahtarına taşırız.
        if (AppState.Vault.Exists && CookieVault.Open(AppState.CookieFile, key).Status == CookieLoadStatus.WrongKey)
        {
            if (!AppState.Vault.IsUnlocked) await ShowVaultAsync();
            MoveCookiesToNewKey(key);
        }
        AppState.CookieKey = key;
        AppState.CookieVaultActive = true;
    }

    private static void MoveCookiesToNewKey(byte[] key)
    {
        if (!AppState.Vault.IsUnlocked) return;
        var oldKey = AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose);
        try
        {
            var old = CookieVault.Open(AppState.CookieFile, oldKey);
            if (old.Status != CookieLoadStatus.Ok) return;
            CookieVault.Save(AppState.CookieFile, key, old.Cookies!, old.SavedAt, old.Closed);
            try { File.Delete(AppState.CookieFile + ".bak"); } catch { }
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(oldKey); }
    }

    private VetraWebCore? MainProfileCore()
        => _tabs.Where(t => !t.NoTrace && t.Page is null).Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);

    /// <summary>
    /// Kayıtlı çerezler, ana profildeki ilk sayfa açılmadan önce geri konur; aynı anda açılan diğer sekmeler de bunun bitmesini bekler
    /// (yoksa site çerezsiz açılıp oturumu kapalı gösterirdi). Gizli, tek kullanımlık ve kapsayıcı sekmelerin profili ayrıdır, beklemezler.
    /// </summary>
    private async Task RestoreCookiesBeforeFirstPageAsync(BrowserTab tab)
    {
        if (_isPrivate || tab.NoTrace) return;
        try { await CookieKeeper.RestoreAsync(); } catch { /* geri yüklenemezse sayfa yine açılır; kayıt sırasında yeniden denenir */ }
        if (CookieKeeper.TakeNotice() is { } notice) ShowToast(notice);
    }

    private bool _cookieHooked;
    private static bool _sessionEndingHooked;

    /// <summary>Çerez kasasının bağlantıları: kasa sonradan açılırsa geç geri yükleme; Windows kapanırken / oturum kapanırken son kayıt.</summary>
    private void HookCookieLifecycle()
    {
        if (_cookieHooked) return;
        _cookieHooked = true;
        AppState.Vault.Unlocked += OnVaultUnlockedForCookies;
        if (_sessionEndingHooked) return;
        _sessionEndingHooked = true;
        // Windows kapanırken pencere kapanış akışı (Closing) tamamlanamayabilir: çerezler burada, kısa bir üst sınırla kaydedilir.
        Application.Current.SessionEnding += (_, _) => RunBlocking(CookieKeeper.FinishAsync(), TimeSpan.FromSeconds(4));
    }

    private void OnVaultUnlockedForCookies() => Dispatcher.BeginInvoke(async () =>
    {
        if (!AppState.CookieVaultActive || AppState.CookiesRestored || AppState.CookieKey is not { } key) return;
        try { MoveCookiesToNewKey(key); await CookieKeeper.RetryRestoreAsync(); } catch { }
    });

    /// <summary>
    /// Bilgisayar zorla kapatılıyor (ör. "shutdown /f"): Windows bu durumda izin sormaz, yalnızca "oturum bitiyor" der ve kısa süre sonra
    /// programı sonlandırır. Sekmeler ve çerezler hemen kaydedilir.
    /// </summary>
    private void OnWindowsSessionEnd()
    {
        if (_isPrivate) return;
        if (!_sessionFrozen && NormalWindows.ToList() is { Count: > 0 } open) SaveSession(open); // birden çok pencere açıksa hepsinin sekmeleri
        _sessionFrozen = true;
        RunBlocking(Task.WhenAll(CookieKeeper.FinishAsync(), VetraCookieManager.MainProfile.FlushAsync(TimeSpan.FromSeconds(2))), TimeSpan.FromSeconds(4));
        Dispatcher.BeginInvoke(() => Application.Current?.Shutdown());
    }

    /// <summary>Arayüz iş parçacığını kilitlemeden (mesaj döngüsünü işleyerek) bir görevi en çok <paramref name="limit"/> kadar bekler.</summary>
    internal static void RunBlocking(Task task, TimeSpan limit)
    {
        if (task.IsCompleted) return;
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = limit };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        _ = task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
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
        var kinds = VetraBrowsingDataKinds.None;
        if (cookies) kinds |= VetraBrowsingDataKinds.Cookies | VetraBrowsingDataKinds.AllDomStorage;
        if (cache) kinds |= VetraBrowsingDataKinds.DiskCache | VetraBrowsingDataKinds.CacheStorage;
        if (kinds != VetraBrowsingDataKinds.None)
        {
            // Açık bir web sayfası yoksa (son sekme kapandı, sekmeler uyuyor ya da yalnızca Ayarlar açık) silme işi için gizli bir görünüm açılır.
            VetraWebView? temporary = null;
            if (MainProfileCore() is null && !_isPrivate && _env is not null)
            {
                temporary = new VetraWebView { Visibility = Visibility.Collapsed };
                ContentHost.Children.Add(temporary);
                await Task.WhenAny(temporary.EnsureCoreAsync(_env), Task.Delay(4000));
            }
            if (cookies && !_isPrivate) CookieKeeper.Trace.UserDeleting(DateTimeOffset.UtcNow);
            if ((temporary?.CoreWebView2 ?? MainProfileCore()) is { } core) await core.Profile.ClearBrowsingDataAsync(kinds);
            if (temporary is not null)
            {
                ContentHost.Children.Remove(temporary);
                temporary.Dispose();
            }
            if (cookies && !_isPrivate) await CookieKeeper.AfterUserClearAsync();
        }
        if (history)
        {
            _history.Clear();
            try { File.Delete(CookieKeeper.LogFile); } catch { }
        }
    }
}
