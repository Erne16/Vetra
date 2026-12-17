using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;

namespace Vetra;

/// <summary>"Güncellemeleri denetle": yalnızca kullanıcı basınca bağlanır. İmza (gömülü açık anahtar) ve SHA-256 doğrulanmadan hiçbir şey çalıştırılmaz.</summary>
public partial class MainWindow
{
    private bool _updateBusy;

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
        if (_updateBusy) return;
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
            if (release is null) { ShowToast("Sürüm bilgisi okunamadı ya da dosyalar eksik (imza dahil)."); return; }
            if (!Updater.IsNewer(release.Version, new Version(current.Major, current.Minor, Math.Max(0, current.Build)))) { ShowToast("Vetra güncel."); return; }

            var sums = await DownloadLimitedAsync(http, release.SumsUrl, Updater.MaxSmallFileBytes);
            var sig = await DownloadLimitedAsync(http, release.SigUrl, Updater.MaxSmallFileBytes);
            if (!Updater.VerifySignature(sums, sig))
            {
                Msg.Show(this, "Sürümün imzası doğrulanamadı. Güvenlik için güncelleme yapılmadı.", "Güncelleme reddedildi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var expected = Updater.ExpectedHash(System.Text.Encoding.ASCII.GetString(sums), release.InstallerName);
            if (expected is null) { ShowToast("İmzalı özet listesinde kurulum dosyası yok."); return; }

            var notes = release.Notes.Trim().Length > 0 ? "\n\n" + (release.Notes.Length > 600 ? release.Notes[..600] + "…" : release.Notes) : "";
            var ask = Msg.Show(this, Loc.Fmt("Yeni sürüm: {0} (şu an {1}.{2}.{3}). İmza doğrulandı.{4}\n\nİndirilip kurulsun mu? Vetra kapanır, kurulum penceresi açılır.", release.Version, current.Major, current.Minor, Math.Max(0, current.Build), notes),
                Loc.T("Güncelleme var"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (ask != MessageBoxResult.Yes) return;

            ShowToast("İndiriliyor…");
            var data = await DownloadLimitedAsync(http, release.InstallerUrl, Updater.MaxInstallerBytes);
            var dir = Path.Combine(Path.GetTempPath(), "Vetra-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, release.InstallerName);
            await File.WriteAllBytesAsync(path, data);
            if (!Updater.HashMatches(path, expected))
            {
                try { Directory.Delete(dir, true); } catch { }
                Msg.Show(this, "İndirilen dosyanın özeti imzalı listeyle uyuşmuyor. Kurulum yapılmadı.", "Güncelleme reddedildi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var launchExe = path;
            if (release.InstallerName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var extractDir = Path.Combine(dir, "pkg");
                System.IO.Compression.ZipFile.ExtractToDirectory(path, extractDir);
                launchExe = Path.Combine(extractDir, "Vetra.exe");
                if (!File.Exists(launchExe))
                {
                    try { Directory.Delete(dir, true); } catch { }
                    ShowToast("İndirilen pakette Vetra.exe bulunamadı.");
                    return;
                }
            }
            Process.Start(new ProcessStartInfo(launchExe, "--install") { UseShellExecute = true });
            Application.Current.Shutdown();
        }
        catch (Exception ex) { ShowToast("Güncelleme denetlenemedi: " + ex.Message); }
        finally { _updateBusy = false; }
    }
}
