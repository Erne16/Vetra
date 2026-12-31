using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;

namespace Vetra;

/// <summary>
/// Otomatik güncelleme. Gizlilik: arka plan denetimi yalnızca "userInitiated: false" istemcisiyle yapılır; Mutlak Sessizlik Modu, gizli pencere
/// ve "kapalı" ayarında tek bir istek bile atılmaz. Güven zinciri elle denetimle aynıdır: gömülü açık anahtar → imza → SHA-256. Doğrulanmadan
/// hiçbir dosya açılmaz ya da çalıştırılmaz. Taşınabilir kopya kurulu klasörün üstüne yazmaz; yalnızca bildirir.
/// </summary>
public partial class MainWindow
{
    private static bool _autoUpdateScheduled;

    private static string UpdatesRoot => Path.Combine(AppData.Folder, "Updates");

    /// <summary>Pencere açıldıktan ~18 sn sonra, süreç başına bir kez: önce hazır bekleyen güncelleme (ağsız), sonra gerekirse arka plan denetimi.</summary>
    private void ScheduleAutoUpdateCheck()
    {
        if (_isPrivate || _appMode || _autoUpdateScheduled) return;
        _autoUpdateScheduled = true;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(18) };
        t.Tick += (_, _) => { t.Stop(); _ = MaybeAutoCheckUpdatesAsync(); };
        t.Start();
    }

    private static bool _extensionUpdatesScheduled;

    /// <summary>Pencere açıldıktan 40 sn sonra, süreç başına bir kez uzantıların yeni sürümüne bakılır (en çok günde bir).</summary>
    private void ScheduleExtensionUpdates()
    {
        if (_isPrivate || _appMode || _extensionUpdatesScheduled) return;
        _extensionUpdatesScheduled = true;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(40) };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            try
            {
                if (_prefs.Extensions.Count == 0 || !Extensions.ShouldCheckUpdates(_prefs.AutoUpdateExtensions, AppNet.SilentMode, _isPrivate, _prefs.LastExtensionCheckUtc, DateTime.UtcNow)) return;
                _prefs.LastExtensionCheckUtc = DateTime.UtcNow;
                _prefs.Save();
                var (ask, _, failed) = await Extensions.CheckUpdatesAsync(_prefs, userInitiated: false);
                if (failed == 0) { _prefs.LastExtensionAnswerUtc = DateTime.UtcNow; _prefs.Save(); }
                if (ask.Count == 0 || !IsLoaded) return;
                var (name, folder) = ask[0]; // kalanlar bir sonraki denetimde sorulur
                ShowInfoBar(Loc.Fmt("“{0}” uzantısının yeni sürümü daha fazla izin istiyor.", name), "İzinleri göster", () =>
                {
                    HideInfoBar();
                    if (Extensions.ConfirmPermissions(this, folder)) { Extensions.MarkReady(folder); ShowToast("Uzantı, Vetra'yı bir sonraki açışınızda güncellenecek."); }
                }, "Şimdi değil", HideInfoBar, "IconPuzzle");
            }
            catch (Exception ex) { DebugTrace.Write("uzantı denetimi: " + ex.Message); }
        };
        t.Start();
    }

    private static bool CanApplySilently => Updater.IsInstalledCopy(Environment.ProcessPath, Installer.InstalledExe);

    private async Task MaybeAutoCheckUpdatesAsync()
    {
        try
        {
            if (_updateBusy || UpdateState.Phase != UpdatePhase.None) return; // kullanıcı elle başlatmış: hazırlığı silinmesin
            if (CanApplySilently) _ = Task.Run(CleanTempLeftovers);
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

            _prefs.LastUpdateAnswerUtc = DateTime.UtcNow;
            _prefs.Save();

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
                ShowInfoBar(Loc.Fmt("Yeni sürüm var: Vetra {0}.", ver), "Güncelle", () => { HideInfoBar(); _ = CheckForUpdatesAsync(); },
                    "Bu sürümü atla", () => { _prefs.SkippedUpdateVersion = ver; _prefs.Save(); HideInfoBar(); }, "IconRefresh");
                return;
            }

            AnnounceReady(release.Version.ToString(), await StageUpdateAsync(http, release, pkgUrl, pkgName, expected, showProgress: false, CancellationToken.None));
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

    /// <summary>
    /// Paketi indirip özetini imzalı listeyle karşılaştırır, güvenli açar ve ready.json yazar; hazır Vetra.exe'nin yolunu döndürür.
    /// Başarısız olursa klasörü siler ve hatayı bildirir. Paket ayrı iş parçacığında açılır: arayüz birkaç saniye donuyordu.
    /// </summary>
    private static async Task<string> StageUpdateAsync(HttpClient http, Updater.ReleaseInfo release, string pkgUrl, string pkgName, string expectedSha, bool showProgress, CancellationToken ct)
    {
        var ver = release.Version.ToString();
        var verDir = Path.Combine(UpdatesRoot, ver);
        var exe = Path.Combine(verDir, "pkg", "Vetra.exe");
        if (Updater.IsReadyValid(verDir, ver, expectedSha)) return exe;
        try
        {
            var zip = Path.Combine(verDir, pkgName + ".part");
            await Task.Run(() => Updater.CleanStaleStaging(UpdatesRoot, null), ct);
            var actual = await UpdateDownload.ToFileAsync(http, pkgUrl, zip, Updater.MaxInstallerBytes, showProgress ? ReportProgress : null, ct: ct);
            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("İndirilen dosyanın özeti imzalı listeyle uyuşmuyor.");
            if (showProgress) UpdateState.Set(UpdatePhase.Unpacking, ver);
            await Task.Run(() =>
            {
                Updater.ExtractZipSafe(zip, Path.Combine(verDir, "pkg"));
                if (!File.Exists(exe)) throw new FileNotFoundException("İndirilen pakette Vetra.exe bulunamadı.");
                var fileVer = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
                if (!fileVer.StartsWith(ver, StringComparison.Ordinal)) throw new InvalidDataException("Paketin sürümü beklenenle uyuşmuyor.");
                try { File.Delete(zip); } catch { }
                Updater.WriteReady(verDir, new Updater.ReadyInfo(ver, pkgName, expectedSha));
            }, ct);
            return exe;
        }
        catch
        {
            try { Directory.Delete(verDir, recursive: true); } catch { }
            throw;
        }
    }

    private static void AnnounceReady(string version, string exe)
    {
        UpdateState.ReadyExe = exe;
        UpdateState.ReadyVersion = version;
        UpdateState.Set(UpdatePhase.Ready, version);
    }

    /// <summary>Yarım kalmış eski güncellemelerin ve kurulumların geçici klasördeki kalıntıları (yalnızca Vetra'nın kendi adlandırdıkları).</summary>
    private static void CleanTempLeftovers()
    {
        try
        {
            foreach (var dir in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories("Vetra-*"))
                if (Updater.IsTempLeftover(dir.Name) && DateTime.UtcNow - dir.LastWriteTimeUtc > TimeSpan.FromDays(1))
                    try { dir.Delete(recursive: true); } catch { /* kullanımda */ }
        }
        catch { }
    }

    private void ApplyUpdateNow()
    {
        if (!StartApply(relaunch: true)) { UpdateState.Set(UpdatePhase.Failed, UpdateState.Version, Loc.T("Kurulum başlatılamadı.")); return; }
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
