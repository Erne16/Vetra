using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Vetra.Cef;

namespace Vetra;

/// <summary>
/// Çerez şifreleme açıkken ana profilin çerezlerini "cookies.vetra" ile eş tutar. Hiçbir pencereye ya da sekmeye bağlı değildir ve arayüz
/// iş parçacığını kullanmaz: son sekme kapandıktan sonra da, Windows kapanırken de kaydedebilir.
/// </summary>
internal static class CookieKeeper
{
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EngineLimit = TimeSpan.FromSeconds(2);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly object Sync = new();
    private static readonly ConcurrentDictionary<int, (long Since, int Count)> Changes = new();

    private static long _processStart = Now();
    private static Task? _restore, _finish;
    private static Timer? _timer, _soon;
    private static int _soonArmed;
    private static long _lastQuickSave;
    private static string? _lastHash, _notice;
    private static int _lastCount, _emptyReads;

    /// <summary>Google oturumunun izi: ne zaman, neden kapandı (yalnızca ana profil).</summary>
    public static readonly SessionTrace Trace = new();
    private static IReadOnlySet<string> _bound = new HashSet<string>();

    public static string LogFile => Path.Combine(AppData.Folder, "cookies.log");

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Motor başlamadan hemen önce çağrılır: bundan sonra oluşan çerezler bu açılışa aittir.</summary>
    public static void MarkStart() => _processStart = Now();

    // ------------------------------------------------------------------ Geri yükleme

    /// <summary>Kayıtlı çerezleri bir kez profile geri koyar. Bütün pencereler ve sekmeler ilk sayfadan önce aynı görevi bekler.</summary>
    public static Task RestoreAsync()
    {
        lock (Sync)
        {
            if (AppState.CookiesRestored) return Task.CompletedTask;
            if (_restore is not null) return _restore;
            if (AppState.CookieVaultActive) return _restore = Task.Run(() => RestoreAsync(late: false));
            // Çerez şifreleme sonradan kapatıldıysa önceki şifreli çerezler normal profile taşınır; açık hesaplar kaybolmaz.
            if (!AppState.Settings.EncryptCookies && File.Exists(AppState.CookieFile)) return _restore = Task.Run(MoveBackToProfileAsync);
            return Task.CompletedTask;
        }
    }

    /// <summary>Dosya açılışta okunamadıysa (kilitliydi ya da anahtarı eskiydi) sayfalar açıkken yeniden dener.</summary>
    public static Task RetryRestoreAsync() => Task.Run(() => RestoreAsync(late: true));

    private static async Task RestoreAsync(bool late)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        var key = CopyKey();
        try
        {
            if (key is null || _finish is not null || !await RestoreLockedAsync(key, late).ConfigureAwait(false)) return;
            // Geri yüklenen çerezler yeni sayılır: dosya da hemen yenilenir ki bir sonraki açılış hangisinin güncel olduğunu bilsin.
            await WriteLockedAsync(key, closed: false).ConfigureAwait(false);
        }
        catch (Exception ex) { Note("geri yükleme hatası: " + ex.GetType().Name); }
        finally { Release(key); }
    }

    private static async Task<bool> RestoreLockedAsync(byte[] key, bool late)
    {
        if (AppState.CookiesRestored) return true;
        if (AppState.Settings.ClearCookiesOnExit) DeleteFiles(); // "çıkarken çerezleri sil" açıkken eski çerezler geri yüklenmez
        else
        {
            var plan = CookieVault.PlanRestore(AppState.CookieFile, key);
            _notice ??= plan.Notice;
            if (!plan.AllowSave) return false; // geçerli çerezlerin üzerine yazılmasın
            if (!await ApplyAsync(plan, late).ConfigureAwait(false)) return false; // motor yanıt vermedi: kayıt sırasında yeniden denenir
        }
        return AppState.CookiesRestored = true;
    }

    /// <summary>false: motor çerezleri okuyamadı ve profilde kasadan yenileri olabilir; hiçbir şeye dokunulmadı.</summary>
    private static async Task<bool> ApplyAsync(CookieRestorePlan plan, bool late)
    {
        var manager = VetraCookieManager.MainProfile;
        var live = await manager.TryGetAllAsync(EngineLimit).ConfigureAwait(false) ?? await manager.TryGetAllAsync(EngineLimit).ConfigureAwait(false);
        if (live is null && plan.SavedAt is not null && !plan.Closed)
        {
            // Yarım kapanıştan sonra "okunamadı", "profil boş" sayılmaz: kasadaki eski değerler profildeki yenilerin üzerine yazılırdı.
            live = await manager.TryGetAllAsync(EngineLimit * 4).ConfigureAwait(false);
            if (live is null) { Note("açılış: motor çerezleri okuyamadı, birazdan yeniden denenecek"); return false; }
        }
        if (live is not null) live = await manager.DropPartitionedTwinsAsync(live, EngineLimit).ConfigureAwait(false);
        var merge = CookieVault.Merge(plan, ToStored(live ?? new()), _processStart, late);
        Trace.Restoring(plan.Closed ? plan.ToRestore : merge.ToSet);
        foreach (var c in merge.ToDelete) TryDo(() => manager.Expire(ToEngine(c)));
        foreach (var c in merge.ToSet) TryDo(() => manager.AddOrUpdateCookie(ToEngine(c))); // tek bir bozuk çerez diğerlerini engellemesin
        if (merge.ToSet.Count + merge.ToDelete.Count > 0) await manager.TryGetAllAsync(EngineLimit).ConfigureAwait(false); // yazılanlar bitsin
        _lastCount = Math.Max(plan.ToRestore.Count, live?.Count ?? 0);
        if (plan.SavedAt is { } savedAt)
            Note($"açılış: önceki kapanış {(plan.Closed ? "düzgün" : "yarım")}, son kayıt {DateTimeOffset.FromUnixTimeMilliseconds(savedAt).LocalDateTime:dd.MM HH:mm:ss}; dosyada {plan.ToRestore.Count}, profilde {live?.Count.ToString() ?? "?"}; " +
                 $"geri konan {merge.ToSet.Count}, profilde daha yeni olduğu için korunan {merge.KeptNewer}, silinen {merge.ToDelete.Count}");
        return true;
    }

    private static async Task MoveBackToProfileAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        var key = CookieKeyStore.Load();
        try
        {
            if (key is null || CookieVault.PlanRestore(AppState.CookieFile, key) is not { AllowSave: true } plan) return;
            if (await ApplyAsync(plan, late: false).ConfigureAwait(false)) DeleteFiles();
        }
        catch (Exception ex) { Note("geri yükleme hatası: " + ex.GetType().Name); }
        finally { Release(key); }
    }

    /// <summary>Kullanıcıya bir kez gösterilecek not (dosya bozuktu vb.).</summary>
    public static string? TakeNotice() => Interlocked.Exchange(ref _notice, null);

    // ------------------------------------------------------------------ Kayıt

    /// <summary>Kaydı başlatır: yarım dakikada bir ve bir oturum çerezi değişince.</summary>
    public static void Start()
    {
        lock (Sync)
        {
            if (_timer is not null || _finish is not null) return;
            _soon = new Timer(_ => { _soonArmed = 0; _lastQuickSave = Environment.TickCount64; _ = SaveAsync(); }, null, Timeout.Infinite, Timeout.Infinite);
            _timer = new Timer(_ => _ = SaveAsync(), null, Period, Period);
        }
    }

    /// <summary>
    /// Ana profilde bir site, betiklerden gizli (HttpOnly) bir çerez koydu: giriş ya da oturum anahtarının yenilenmesi olabilir, yaklaşık bir
    /// saniye içinde kaydedilir. Sürekli değişen çerezler (10 dakikada 8'den fazla) diski yormasın diye yarım dakikalık kaydı bekler.
    /// Motorun iş parçacığından, çok sık çağrılır.
    /// </summary>
    public static void Touch(string domain, string name)
    {
        if (_soon is not { } timer) return;
        var now = Environment.TickCount64;
        if (Changes.Count > 4000) Changes.Clear();
        var change = Changes.AddOrUpdate(HashCode.Combine(domain, name), (now, 1), (_, old) => now - old.Since > 600_000 ? (now, 1) : (old.Since, old.Count + 1));
        if (change.Count > 8 || Interlocked.Exchange(ref _soonArmed, 1) == 1) return;
        try { timer.Change(Math.Clamp(_lastQuickSave + 5000 - now, 1200, 5000), Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    private static async Task SaveAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        var key = CopyKey();
        try
        {
            if (key is null || _finish is not null || AppState.Settings.ClearCookiesOnExit) return;
            if (await RestoreLockedAsync(key, late: true).ConfigureAwait(false)) await WriteLockedAsync(key, closed: false).ConfigureAwait(false);
        }
        catch (Exception ex) { DebugTrace.Write("çerez kaydı: " + ex.Message); }
        finally { Release(key); }
    }

    /// <summary>Çerezleri motordan okuyup değiştiyse şifreli dosyaya yazar. false: motor yanıt vermedi; dosyaya dokunulmaz.</summary>
    private static async Task<bool> WriteLockedAsync(byte[] key, bool closed)
    {
        var savedAt = Now();
        if (await VetraCookieManager.MainProfile.TryGetAllAsync(EngineLimit).ConfigureAwait(false) is not { } cookies) return false;
        cookies = await VetraCookieManager.MainProfile.DropPartitionedTwinsAsync(cookies, EngineLimit).ConfigureAwait(false);
        var stored = CookieVault.DropExpired(ToStored(cookies), DateTimeOffset.UtcNow);
        var bound = await VetraCookieManager.MainProfile.BoundSitesAsync(EngineLimit).ConfigureAwait(false) ?? _bound;
        if (!bound.SetEquals(_bound)) Note(bound.Count > 0 ? "oturum bu bilgisayara bağlı, anahtarını motor yeniler: " + string.Join(", ", bound) : "oturumun bu bilgisayara bağı kalktı");
        _bound = bound;
        foreach (var c in stored) c.Kept = bound.Contains(ThirdParties.Registrable(c.Domain.TrimStart('.')));
        // Motor isteği yarıda keserse de boş liste döner: kullanıcı silmeden sıfıra inen sayıya hemen inanılmaz.
        if (stored.Count == 0 && _lastCount > 2 && ++_emptyReads < 4) return false;
        _emptyReads = 0;
        _lastCount = stored.Count;
        TryDo(() => { if (Trace.Update(stored, DateTimeOffset.UtcNow) is { } trace) Note(trace); }); // iz, çerez kaydını asla engellemesin
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(stored))) + closed;
        if (hash == _lastHash) return true;
        CookieVault.Save(AppState.CookieFile, key, stored, savedAt, closed);
        _lastHash = hash;
        return true;
    }

    /// <summary>Kullanıcı çerezleri sildi: şifreli dosya da hemen yenilenir, önceki yedeği silinir.</summary>
    public static async Task AfterUserClearAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        var key = CopyKey();
        try
        {
            if (key is null || _finish is not null || !AppState.CookiesRestored) return;
            _lastCount = 0;
            await WriteLockedAsync(key, closed: false).ConfigureAwait(false);
            TryDo(() => File.Delete(AppState.CookieFile + ".bak"));
        }
        catch { }
        finally { Release(key); }
    }

    // ------------------------------------------------------------------ Kapanış

    /// <summary>
    /// Son kayıt: çerezler şifreli dosyaya yazılır, sonra düz profilden silinir (localStorage, IndexedDB ve uzantılar kalır). Bu bilgisayara bağlı
    /// Google oturumunun çerezleri profilde kalır: silinirse motor bağı bozar ve hesap birkaç saat içinde kapanır. Çalınan kopyaları, güvenlik
    /// çipindeki anahtar olmadan yenilenemez.
    /// Hangi yoldan çağrılırsa çağrılsın (pencere, yeniden başlatma, Windows'un kapanması) bir kez yapılır. Kayıt başarısızsa profil silinmez;
    /// sonraki açılış ikisini birleştirir.
    /// </summary>
    public static Task FinishAsync()
    {
        lock (Sync)
        {
            if (_finish is not null) return _finish;
            if (CopyKey() is not { } key) return Task.CompletedTask;
            StopTimers();
            return _finish = Task.Run(() => FinishAsync(key));
        }
    }

    /// <summary>Önceki son pencerenin kapanış kaydı sürerken yeni bir pencere açıldıysa: kayıt biter, durum sıfırlanır, yeni pencere baştan başlar.</summary>
    public static async Task WaitForFinishAsync()
    {
        Task? finish;
        lock (Sync) finish = _finish;
        if (finish is null) return;
        try { await finish.ConfigureAwait(false); } catch { }
        EndAfter(finish);
    }

    /// <summary>Durumu yalnızca hâlâ o kapanışa aitse sıfırlar: arada yeni pencere kasayı yeniden açmış olabilir.</summary>
    private static void EndAfter(Task finish)
    {
        lock (Sync) if (ReferenceEquals(_finish, finish)) End();
    }

    private static async Task FinishAsync(byte[] key)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (AppState.Settings.ClearCookiesOnExit)
            {
                DeleteFiles();
                await VetraCookieManager.MainProfile.ClearAllAsync(EngineLimit).ConfigureAwait(false);
                return;
            }
            if (!AppState.CookiesRestored) return; // açılamayan dosyanın üzerine yazılmaz, profil de olduğu gibi kalır
            if (!await WriteLockedAsync(key, closed: true).ConfigureAwait(false) && !await WriteLockedAsync(key, closed: true).ConfigureAwait(false))
            {
                Note("kapanış: çerezler okunamadı, profilde bırakıldı");
                return;
            }
            await WriteLockedAsync(key, closed: true).ConfigureAwait(false); // tam kapanırken gelen yanıtlar da kayda girsin
            await VetraCookieManager.MainProfile.ClearExceptAsync(_bound, EngineLimit).ConfigureAwait(false);
            Note($"kapanış: {_lastCount} çerez kaydedildi" + (_bound.Count > 0 ? ", bağlı oturumunkiler profilde bırakıldı" : ""));
        }
        catch (Exception ex) { Note("kapanış kaydı yazılamadı, çerezler profilde bırakıldı: " + ex.GetType().Name); }
        finally { Release(key); }
    }

    /// <summary>
    /// Son normal pencere kapandı: anahtar bellekten silinir, durum sıfırlanır. Gizli pencere açık kalıp yeni bir normal pencere açılırsa çerezler
    /// yeniden geri yüklenir. Son kayıt sürüyorsa (yeniden başlatma, Windows'un kapanması) hiçbir şey yapılmaz; uygulama zaten kapanıyordur.
    /// Pencere son kaydı başlatamadan kapandıysa (çıkışta silme işi sürerken yeniden başlatma) kayıt burada başlatılır.
    /// </summary>
    public static void End()
    {
        lock (Sync)
        {
            StopTimers();
            if (_finish is null && AppState.CookieVaultActive && AppState.CookieKey is not null)
            {
                var finish = FinishAsync(); // OnExit bu görevi bekler
                finish.ContinueWith(_ => EndAfter(finish), TaskScheduler.Default);
                return;
            }
            if (_finish is { IsCompleted: false }) return;
            if (AppState.CookieKey is { } key) CryptographicOperations.ZeroMemory(key);
            AppState.CookieKey = null;
            AppState.CookieVaultActive = AppState.CookiesRestored = false;
            _restore = _finish = null;
            _lastHash = null;
            _lastCount = _emptyReads = 0;
            Trace.Reset();
            _bound = new HashSet<string>();
        }
    }

    private static void StopTimers()
    {
        _timer?.Dispose();
        _soon?.Dispose();
        _timer = _soon = null;
        _soonArmed = 0;
    }

    // ------------------------------------------------------------------ Yardımcılar

    /// <summary>Anahtarın kopyası; kasa etkin değilse null. Kopya iş bitince silinir, böylece asıl anahtar her an bellekten kaldırılabilir.</summary>
    private static byte[]? CopyKey()
    {
        lock (Sync) return AppState.CookieVaultActive ? (byte[]?)AppState.CookieKey?.Clone() : null;
    }

    private static void Release(byte[]? key)
    {
        if (key is not null) CryptographicOperations.ZeroMemory(key);
        Gate.Release();
    }

    public static void DeleteFiles()
    {
        foreach (var suffix in new[] { "", ".bak", ".tmp" }) TryDo(() => File.Delete(AppState.CookieFile + suffix));
    }

    private static void TryDo(Action action) { try { action(); } catch { } }

    /// <summary>
    /// "Neden hesabımdan çıkmışım?" sorusu için küçük yerel kayıt: zaman ve sayılar, bir de Google oturum çerezlerinin adı ve silinme
    /// nedeni (bkz. <see cref="SessionTrace"/>). Çerez değeri ve başka site adı yazılmaz. Hiçbir yere gönderilmez;
    /// geçmiş silinince silinir, "çıkarken geçmişi sil" açıksa hiç tutulmaz.
    /// </summary>
    private static void Note(string line)
    {
        DebugTrace.Write("çerez, " + line);
        if (AppState.Settings.ClearHistoryOnExit) return;
        TryDo(() =>
        {
            var old = File.Exists(LogFile) ? File.ReadAllLines(LogFile) : Array.Empty<string>();
            File.WriteAllLines(LogFile, old.TakeLast(99).Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}"));
        });
    }

    private static List<StoredCookie> ToStored(IEnumerable<VetraCookie> cookies) => cookies.Select(c => new StoredCookie
    {
        Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path,
        Expires = c.IsSession ? null : UnixMilliseconds(c.Expires) / 1000,
        HttpOnly = c.IsHttpOnly, Secure = c.IsSecure, SameSite = c.SameSite.ToString(),
        Priority = c.Priority, Created = UnixMilliseconds(c.Created),
    }).ToList();

    private static long? UnixMilliseconds(DateTime time)
    {
        if (time.Year is < 1970 or > 9998) return null;
        return new DateTimeOffset(time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime()).ToUnixTimeMilliseconds();
    }

    private static VetraCookie ToEngine(StoredCookie c)
    {
        var isHost = c.Name.StartsWith("__Host-", StringComparison.Ordinal);
        var secure = c.Secure || isHost || c.Name.StartsWith("__Secure-", StringComparison.Ordinal);
        return new VetraCookie
        {
            Name = c.Name, Value = c.Value,
            Domain = isHost ? c.Domain.TrimStart('.') : c.Domain,
            Path = isHost || string.IsNullOrEmpty(c.Path) ? "/" : c.Path,
            Expires = c.Expires is { } e && double.IsFinite(e) ? DateTimeOffset.FromUnixTimeSeconds((long)Math.Clamp(e, 0, 253402300799)).UtcDateTime : DateTime.MinValue,
            IsHttpOnly = c.HttpOnly, IsSecure = secure, Priority = c.Priority,
            SameSite = c.SameSite switch
            {
                "None" => secure ? VetraCookieSameSiteKind.None : VetraCookieSameSiteKind.Lax,
                "Strict" => VetraCookieSameSiteKind.Strict,
                "Unspecified" => VetraCookieSameSiteKind.Unspecified,
                _ => VetraCookieSameSiteKind.Lax,
            },
        };
    }
}
