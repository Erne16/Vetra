using System.IO;
using System.Net.Http;

namespace Vetra;

/// <summary>
/// Kalkandaki "Güncellemeler" bölümü: Vetra, engelleme ve güvenlik listeleri, uzantılar ve korumalı içerik parçası tek yerden denetlenir.
/// Yalnızca kullanıcı basınca bağlanır; bu yüzden Mutlak Sessizlik Modu'nda da çalışır. Durum bütün pencerelerde ortaktır: panel kapanıp
/// açılsa da iş sürer. Vetra'nın yeni sürümü burada yalnızca bulunur; indirme, imza ve özet denetimi <see cref="MainWindow"/>'dadır.
/// </summary>
internal static class UpdateCenter
{
    public static bool Busy { get; private set; }
    /// <summary>Bulunan, henüz indirilmemiş yeni Vetra sürümü.</summary>
    public static Version? NewVersion { get; private set; }
    /// <summary>Yeni sürümü daha fazla izin isteyen uzantılar; kullanıcı onaylamadan kurulmaz.</summary>
    public static List<(string Name, string Folder)> AsksForMore { get; } = new();
    public static event Action? Changed;

    private static string? _vetraNote, _listsNote, _extensionsNote, _drmNote; // yalnızca bu oturumdaki son denemenin sonucu
    private static Prefs Prefs => AppState.Settings;
    private static string CacheRoot => Vetra.Cef.CefRuntimeHost.CacheRoot;

    public static Version Current
    {
        get { var v = typeof(UpdateCenter).Assembly.GetName().Version ?? new Version(0, 0); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
    }

    // ------------------------------------------------------------------ Panelde yazan durum

    public static string VetraText => UpdateState.Phase switch
    {
        UpdatePhase.Ready => Loc.Fmt("Vetra {0} hazır, Vetra'yı kapatınca kurulur.", UpdateState.Version),
        UpdatePhase.Downloading or UpdatePhase.Unpacking => Loc.Fmt("Vetra {0} indiriliyor…", UpdateState.Version),
        _ => NewVersion is { } v ? Loc.Fmt("Yeni sürüm var: {0}. Sizdeki: {1}.", v, Current)
            : Loc.Fmt("Sürüm {0}.", Current) + " " + (_vetraNote ?? Checked(Prefs.LastUpdateAnswerUtc)),
    };
    public static string ListsText => _listsNote ?? (UpdateTimes.Last(ListsUpdatedUtc, DateTime.UtcNow) is { } t ? Loc.Fmt("Son yenileme: {0}.", t) : Loc.T("Henüz indirilmedi."));
    public static string ExtensionsText => AsksForMore.Count > 0
        ? Loc.Fmt("“{0}” uzantısının yeni sürümü daha fazla izin istiyor.", AsksForMore[0].Name)
        : _extensionsNote ?? Checked(Prefs.LastExtensionAnswerUtc);
    public static string DrmText => _drmNote ?? Checked(WidevineModule.CheckedUtc(CacheRoot));

    private static string Checked(DateTime utc) => UpdateTimes.Last(utc, DateTime.UtcNow) is { } t ? Loc.Fmt("Son denetim: {0}.", t) : Loc.T("Henüz denetlenmedi.");

    /// <summary>Listelerin en eskisinin zamanı: biri bile eksikse "indirilmedi" sayılır.</summary>
    private static DateTime ListsUpdatedUtc
    {
        get { var lists = ListUpdater.UpdatedUtc(); var revoked = RevocationList.CheckedUtc(CacheRoot); return lists < revoked ? lists : revoked; }
    }

    // ------------------------------------------------------------------ Denetim

    /// <summary>Hepsini birlikte denetler; biri başarısız olursa diğerleri sürer.</summary>
    public static async Task CheckAllAsync()
    {
        if (Busy) return;
        Busy = true;
        _vetraNote = _listsNote = _extensionsNote = _drmNote = null;
        Changed?.Invoke();
        try { await Task.WhenAll(VetraAsync(), ListsAsync(), ExtensionsAsync(), DrmAsync()); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    /// <summary>İlk açılışta sessizlik modunu seçen kişi için: reklam ve güvenlik listeleri bir kez indirilir.</summary>
    public static async Task UpdateListsOnceAsync()
    {
        if (Busy) return;
        Busy = true;
        _listsNote = null;
        try { await ListsAsync(); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    /// <summary>İzin isteyen uzantıya yanıt verildi (onaylandıysa bir sonraki açılışta güncellenir).</summary>
    public static void ExtensionAnswered(string folder)
    {
        AsksForMore.RemoveAll(x => x.Folder == folder);
        Changed?.Invoke();
    }

    private static async Task VetraAsync()
    {
        if (UpdateState.Phase != UpdatePhase.None) return; // iniyor ya da hazır
        try
        {
            using var http = AppNet.CreateClient("Güncelleme denetimi (GitHub)", userInitiated: true, TimeSpan.FromSeconds(30), "Vetra-UpdateCheck/1.0");
            var release = Updater.ParseRelease(await http.GetStringAsync($"https://api.github.com/repos/{Updater.Repo}/releases/latest"));
            if (release is null) { _vetraNote = Loc.T("Yeni sürümün bilgisi okunamadı. Biraz sonra yeniden deneyin."); return; }
            NewVersion = Updater.IsNewer(release.Version, Current) ? release.Version : null;
            Prefs.LastUpdateAnswerUtc = DateTime.UtcNow;
            if (NewVersion is null) { Prefs.LastUpdateCheckUtc = DateTime.UtcNow; _vetraNote = Loc.T("Güncel."); }
            Prefs.Save();
        }
        catch (Exception ex) { _vetraNote = Reason(ex); }
        finally { Changed?.Invoke(); }
    }

    private static async Task ListsAsync()
    {
        try
        {
            var (_, failed) = await ListUpdater.UpdateAsync(AppState.Filters, AppState.Cosmetic);
            if (failed > 0) _listsNote = failed > ListUpdater.Sources.Length ? Loc.T("Bağlanılamadı. İnternetinizi kontrol edip yeniden deneyin.")
                                                                            : Loc.Fmt("{0} liste yenilenemedi; varsa eskisi kullanılıyor.", failed);
        }
        catch (Exception ex) { _listsNote = Reason(ex); }
        finally { Changed?.Invoke(); }
    }

    private static async Task ExtensionsAsync()
    {
        if (Prefs.Extensions.Count == 0) return;
        try
        {
            var result = await Extensions.CheckUpdatesAsync(Prefs, userInitiated: true);
            AsksForMore.Clear();
            AsksForMore.AddRange(result.Ask);
            if (result.Failed == 0) Prefs.LastExtensionAnswerUtc = Prefs.LastExtensionCheckUtc = DateTime.UtcNow;
            Prefs.Save();
            _extensionsNote = result.Failed > 0 ? Loc.Fmt("{0} uzantı denetlenemedi. İnternetinizi kontrol edip yeniden deneyin.", result.Failed)
                : result.Ready > 0 ? Loc.Fmt("{0} uzantının yeni sürümü hazır, Vetra'yı bir sonraki açışınızda kullanılır.", result.Ready)
                : Loc.T("Güncel.");
        }
        catch (Exception ex) { _extensionsNote = Reason(ex); }
        finally { Changed?.Invoke(); }
    }

    private static async Task DrmAsync()
    {
        if (!Prefs.DrmEnabled) return;
        try
        {
            var before = WidevineModule.Installed(CacheRoot);
            var after = await WidevineModule.UpdateAsync(CacheRoot, userInitiated: true);
            _drmNote = before == after ? Loc.T("Güncel.") : Loc.T("Yenilendi, Vetra'yı bir sonraki açışınızda kullanılır.");
        }
        catch (Exception ex) { _drmNote = Reason(ex); }
        finally { Changed?.Invoke(); }
    }

    private static string Reason(Exception ex) => ex is HttpRequestException or OperationCanceledException
        ? Loc.T("Bağlanılamadı. İnternetinizi kontrol edip yeniden deneyin.")
        : Loc.Fmt("Denetlenemedi: {0}", Loc.T(ex.Message));
}
