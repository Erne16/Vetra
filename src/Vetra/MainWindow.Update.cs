using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace Vetra;

/// <summary>"Güncellemeleri denetle": yalnızca kullanıcı basınca bağlanır. İmza (gömülü açık anahtar) ve SHA-256 doğrulanmadan hiçbir şey çalıştırılmaz.</summary>
public partial class MainWindow
{
    private static bool _updateBusy; // bütün pencereler için: iki pencere aynı paketi birlikte indirmesin

    private static async Task<byte[]> DownloadLimitedAsync(HttpClient http, string url, long max)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is > 0 and var len && len > max) throw new InvalidDataException("Dosya beklenenden büyük.");
        await using var s = await resp.Content.ReadAsStreamAsync();
        using var ms = new MemoryStream();
        var buf = new byte[81920]; int n;
        while ((n = await s.ReadAsync(buf)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException("Dosya beklenenden büyük.");
        }
        return ms.ToArray();
    }

    private async Task CheckForUpdatesAsync()
    {
        // Zaten iniyor ya da hazır: gizlenmiş çubuk yeniden gösterilir.
        if (_updateBusy || UpdateState.Phase == UpdatePhase.Ready) { UpdateState.BarHidden = false; UpdateState.Show(); return; }
        _updateBusy = true;
        try
        {
            ShowToast("Güncellemeler denetleniyor…");
            using var http = AppNet.CreateClient("Güncelleme denetimi (GitHub)", userInitiated: true, TimeSpan.FromMinutes(5), "Vetra-UpdateCheck/1.0");
            string json;
            try { json = await http.GetStringAsync($"https://api.github.com/repos/{Updater.Repo}/releases/latest"); }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { ShowToast("Henüz yayımlanmış bir sürüm yok."); return; }

            var release = Updater.ParseRelease(json);
            var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0);
            if (release is null) { ShowToast("Yeni sürümün bilgisi okunamadı. Biraz sonra yeniden deneyin."); return; }
            if (!Updater.IsNewer(release.Version, new Version(current.Major, current.Minor, Math.Max(0, current.Build)))) { ShowToast("Vetra güncel."); return; }

            var sums = await DownloadLimitedAsync(http, release.SumsUrl, Updater.MaxSmallFileBytes);
            var sig = await DownloadLimitedAsync(http, release.SigUrl, Updater.MaxSmallFileBytes);
            if (!Updater.VerifySignature(sums, sig))
            {
                Msg.Show(this, "İnen dosyanın gerçekten Vetra'dan geldiği doğrulanamadı. Güvenliğiniz için kurulmadı.", "Güncelleme reddedildi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var expected = Updater.ExpectedHash(System.Text.Encoding.ASCII.GetString(sums), release.InstallerName);
            if (expected is null) { ShowToast("Yeni sürümün kurulum dosyası bulunamadı. Güvenliğiniz için kurulmadı."); return; }

            // Kurulu Vetra kendini günceller; taşınabilir kopya kurulu sürümün üstüne yazmaz, kurulum penceresini açar.
            var self = CanApplySilently && release.InstallerName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            var notes = release.Notes.Trim().Length > 0 ? "\n\n" + (release.Notes.Length > 600 ? release.Notes[..600] + "…" : release.Notes) : "";
            var currentText = $"{current.Major}.{current.Minor}.{Math.Max(0, current.Build)}";
            var question = self
                ? Loc.Fmt("Yeni sürüm: {0} (sizdeki {1}). Vetra'dan geldiği doğrulandı.{2}\n\nŞimdi indirilsin mi? İnerken Vetra'yı kullanabilirsiniz; bitince yeniden başlatmanız yeter.", release.Version, currentText, notes)
                : Loc.Fmt("Yeni sürüm: {0} (sizdeki {1}). Vetra'dan geldiği doğrulandı.{2}\n\nŞimdi indirilsin mi? Bitince Vetra kapanır ve kurulum penceresi açılır.", release.Version, currentText, notes);
            if (Msg.Show(this, question, Loc.T("Güncelleme var"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;

            HideInfoBar();
            var version = release.Version.ToString();
            using var cancel = new CancellationTokenSource();
            UpdateState.Cancel = cancel;
            UpdateState.Set(UpdatePhase.Downloading, version);
            try
            {
                if (self) AnnounceReady(version, await StageUpdateAsync(http, release, release.InstallerUrl, release.InstallerName, expected, showProgress: true, cancel.Token));
                else await DownloadAndOpenSetupAsync(http, release, expected, cancel.Token);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { UpdateState.Set(UpdatePhase.None, ""); }
            catch (Exception ex) { UpdateState.Set(UpdatePhase.Failed, version, Loc.T(ex.Message)); }
            finally { UpdateState.Cancel = null; }
        }
        catch (Exception ex) { ShowToast("Güncellemeye bakılamadı: " + ex.Message); }
        finally { _updateBusy = false; }
    }

    /// <summary>Taşınabilir kopya: paket geçici klasöre iner, doğrulanır ve kendi kurulum penceresi açılır.</summary>
    private static async Task DownloadAndOpenSetupAsync(HttpClient http, Updater.ReleaseInfo release, string expected, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Vetra-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, release.InstallerName);
            var actual = await UpdateDownload.ToFileAsync(http, release.InstallerUrl, path, Updater.MaxInstallerBytes, ReportProgress, ct: ct);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("İndirilen dosyanın özeti imzalı listeyle uyuşmuyor.");
            var launchExe = path;
            if (release.InstallerName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                UpdateState.Set(UpdatePhase.Unpacking, release.Version.ToString());
                var extractDir = Path.Combine(dir, "pkg");
                await Task.Run(() => Updater.ExtractZipSafe(path, extractDir), ct);
                launchExe = Path.Combine(extractDir, "Vetra.exe");
                if (!File.Exists(launchExe)) throw new FileNotFoundException("İndirilen pakette Vetra.exe bulunamadı.");
            }
            Process.Start(new ProcessStartInfo(launchExe, "--install") { UseShellExecute = true });
        }
        catch
        {
            try { Directory.Delete(dir, true); } catch { }
            throw;
        }
        Application.Current.Shutdown();
    }

    private static void ReportProgress(long done, long total)
    {
        UpdateState.Done = done;
        UpdateState.Total = total;
        UpdateState.Show();
    }
}
