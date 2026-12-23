using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace Vetra;

/// <summary>Hazırlanıp doğrulanmış, kurulmayı bekleyen güncelleme (yalnızca bellekte tutulur).</summary>
internal static class UpdateState
{
    public static string? ReadyExe;
    public static string? ReadyVersion;
    public static bool ApplyStarted;
}

/// <summary>
/// Otomatik güncelleme. Gizlilik: arka plan denetimi yalnızca "userInitiated: false" istemcisiyle yapılır; Mutlak Sessizlik Modu, gizli pencere
/// ve "kapalı" ayarında tek bir istek bile atılmaz. Güven zinciri elle denetimle aynıdır: gömülü açık anahtar → imza → SHA-256. Doğrulanmadan
/// hiçbir dosya açılmaz ya da çalıştırılmaz. Taşınabilir kopya kurulu klasörün üstüne yazmaz; yalnızca bildirir.
/// </summary>
public partial class MainWindow
{
    private static bool _autoUpdateScheduled;

    private static string UpdatesRoot => Path.Combine(AppData.Folder, "Updates");

    /// <summary>Doğrudan dosyaya yazar (belleğe almaz) ve tek geçişte SHA-256 özetini döndürür. Hata olursa yarım dosya silinir.</summary>
    internal static async Task<string> DownloadToFileAsync(HttpClient http, string url, string destPath, long maxBytes, CancellationToken ct = default)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is > 0 and var len && len > maxBytes) throw new InvalidDataException("Dosya beklenenden büyük.");
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using var s = await resp.Content.ReadAsStreamAsync(ct);
            await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buf = new byte[81920]; int n; long total = 0;
            while ((n = await s.ReadAsync(buf, ct)) > 0)
            {
                total += n;
                if (total > maxBytes) throw new InvalidDataException("Dosya beklenenden büyük.");
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                hash.AppendData(buf, 0, n);
            }
        }
        catch
        {
            try { File.Delete(destPath); } catch { }
            throw;
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Pencere açıldıktan ~18 sn sonra, süreç başına bir kez: önce hazır bekleyen güncelleme (ağsız), sonra gerekirse arka plan denetimi.</summary>
    private void ScheduleAutoUpdateCheck()
    {
        if (_isPrivate || _appMode || _autoUpdateScheduled) return;
        _autoUpdateScheduled = true;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
        t.Tick += (_, _) => { t.Stop(); _ = MaybeAutoCheckUpdatesAsync(); };
        t.Start();
    }

    private static bool CanApplySilently => Updater.IsInstalledCopy(Environment.ProcessPath, Installer.InstalledExe);

    private async Task MaybeAutoCheckUpdatesAsync()
    {
        try
        {
            var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0);
            var cur = new Version(current.Major, current.Minor, Math.Max(0, current.Build));

            // 1) Önceki oturumda hazırlanıp bekleyen güncelleme varsa (ağ isteği yok): yeniden göster. Ayar "kapalı" ise hazırlıklar silinir.
            if (_prefs.AutoUpdateMode != "auto" || !CanApplySilently) Updater.CleanStaleStaging(UpdatesRoot, null);
            else if (TryFindReadyUpdate(cur) is { } ready) { AnnounceReady(ready.Version, ready.Exe); return; }
            else Updater.CleanStaleStaging(UpdatesRoot, null);

            // 2) Arka plan denetimi: sessizlik modu / gizli pencere / kapalı / 12 saat dolmadı ise hiçbir şey yapılmaz.
            if (!Updater.ShouldAutoCheck(_prefs.AutoUpdateMode, AppNet.SilentMode, _isPrivate, _prefs.LastUpdateCheckUtc, DateTime.UtcNow)) return;
            if (_updateBusy) return;
            _updateBusy = true;
            _prefs.LastUpdateCheckUtc = DateTime.UtcNow; // ağ hata verse de tekrar tekrar denenmez
            _prefs.Save();

            using var http = AppNet.CreateClient("Otomatik güncelleme denetimi (GitHub)", userInitiated: false, TimeSpan.FromMinutes(10), "Vetra-UpdateCheck/1.0");
            string json;
            try { json = await http.GetStringAsync($"https://api.github.com/repos/{Updater.Repo}/releases/latest"); }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { return; }

            var release = Updater.ParseRelease(json, CefSharp.Cef.CefVersion);
            if (release is null || !Updater.IsNewer(release.Version, cur)) return;
            if (!Updater.ShouldPromptVersion(release.Version, _prefs.SkippedUpdateVersion)) return;

            var sums = await DownloadLimitedAsync(http, release.SumsUrl, Updater.MaxSmallFileBytes);
            var sig = await DownloadLimitedAsync(http, release.SigUrl, Updater.MaxSmallFileBytes);
            if (!Updater.VerifySignature(sums, sig)) return; // imza geçmeden hiçbir şey indirilmez
            // Yama paketi (Vetra-Patch-*) kapalı: içinde .NET çalışma zamanı olmadığı için hazırlık klasöründen kendi başına başlayamaz; tam paket kullanılır.
            // 1.2.0 ve öncesi de adı "Vetra-" ile başlayan her zip'i tam paket sanar; bu adla yayımlanmamalı.
            const bool canApplyPatch = false;
            var (pkgUrl, pkgName) = Updater.SelectPackage(release, canApplyPatch);
            var expected = Updater.ExpectedHash(System.Text.Encoding.ASCII.GetString(sums), pkgName);
            if (expected is null && pkgName != release.InstallerName)
            {
                (pkgUrl, pkgName) = (release.InstallerUrl, release.InstallerName);
                expected = Updater.ExpectedHash(System.Text.Encoding.ASCII.GetString(sums), pkgName);
            }
            if (expected is null) return;

            var canStage = _prefs.AutoUpdateMode == "auto" && CanApplySilently && pkgName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            if (!canStage)
            {
                var ver = release.Version.ToString();
                ShowInfoBar(Loc.Fmt("Yeni sürüm var: Vetra {0}.", ver), "Güncellemeleri denetle", () => { HideInfoBar(); _ = CheckForUpdatesAsync(); },
                    "Bu sürümü atla", () => { _prefs.SkippedUpdateVersion = ver; _prefs.Save(); HideInfoBar(); }, "IconRefresh");
                return;
            }

            var exe = await StageUpdateAsync(http, release, pkgUrl, pkgName, expected);
            if (exe is not null) AnnounceReady(release.Version.ToString(), exe);
        }
        catch { /* arka plan denetimi sessizce vazgeçer; elle denetim hâlâ çalışır */ }
        finally { _updateBusy = false; }
    }

    /// <summary>Updates\ klasöründe önceki oturumdan kalmış, doğrulanmış ve şu anki sürümden yeni bir paket var mı?</summary>
    private static (string Version, string Exe)? TryFindReadyUpdate(Version current)
    {
        try
        {
            if (!Directory.Exists(UpdatesRoot)) return null;
            foreach (var dir in Directory.EnumerateDirectories(UpdatesRoot))
            {
                var name = Path.GetFileName(dir);
                var v = Updater.ParseVersion(name);
                if (v is null || !Updater.IsNewer(v, current)) continue;
                var info = System.Text.Json.JsonSerializer.Deserialize<Updater.ReadyInfo>(File.ReadAllText(Path.Combine(dir, "ready.json")));
                if (info is not null && Updater.IsReadyValid(dir, name, info.Sha256)) return (name, Path.Combine(dir, "pkg", "Vetra.exe"));
            }
        }
        catch { }
        return null;
    }

    /// <summary>Paketi indirip özetini imzalı listeyle karşılaştırır, güvenli açar ve ready.json yazar. Başarısızlıkta klasörü siler, null döner.</summary>
    private static async Task<string?> StageUpdateAsync(HttpClient http, Updater.ReleaseInfo release, string pkgUrl, string pkgName, string expectedSha)
    {
        var ver = release.Version.ToString();
        var verDir = Path.Combine(UpdatesRoot, ver);
        var exe = Path.Combine(verDir, "pkg", "Vetra.exe");
        if (Updater.IsReadyValid(verDir, ver, expectedSha)) return exe;
        try
        {
            Updater.CleanStaleStaging(UpdatesRoot, null);
            Directory.CreateDirectory(verDir);
            var zip = Path.Combine(verDir, pkgName + ".part");
            var actual = await DownloadToFileAsync(http, pkgUrl, zip, Updater.MaxInstallerBytes);
            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Özet uyuşmuyor.");
            Updater.ExtractZipSafe(zip, Path.Combine(verDir, "pkg"));
            if (!File.Exists(exe)) throw new FileNotFoundException("Pakette Vetra.exe yok.");
            var fileVer = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
            if (!fileVer.StartsWith(ver, StringComparison.Ordinal)) throw new InvalidDataException("Paketin sürümü beklenenle uyuşmuyor.");
            try { File.Delete(zip); } catch { }
            Updater.WriteReady(verDir, new Updater.ReadyInfo(ver, pkgName, expectedSha));
            return exe;
        }
        catch
        {
            try { Directory.Delete(verDir, recursive: true); } catch { }
            return null;
        }
    }

    private void AnnounceReady(string version, string exe)
    {
        UpdateState.ReadyExe = exe;
        UpdateState.ReadyVersion = version;
        Dispatcher.BeginInvoke(() => ShowInfoBar(Loc.Fmt("Vetra {0} hazır.", version), "Yeniden başlat ve güncelle", ApplyUpdateNow,
            "Sonra", HideInfoBar, "IconRefresh"));
    }

    private void ApplyUpdateNow()
    {
        HideInfoBar();
        if (!StartApply(relaunch: true)) { ShowToast("Güncelleme başlatılamadı."); return; }
        Application.Current.Shutdown();
    }

    /// <summary>Hazır güncellemeyi uygulayacak yardımcıyı başlatır: yeni paketin Vetra.exe'si, bu işlem kapanınca dosyaları kurulu klasöre kopyalar.</summary>
    internal static bool StartApply(bool relaunch)
    {
        try
        {
            if (UpdateState.ApplyStarted || UpdateState.ReadyExe is not { } exe || !File.Exists(exe) || !CanApplySilently) return false;
            Process.Start(new ProcessStartInfo(exe, $"--apply-update --wait-pid={Environment.ProcessId}" + (relaunch ? " --relaunch" : "")) { UseShellExecute = true });
            UpdateState.ApplyStarted = true;
            return true;
        }
        catch { return false; }
    }
}
