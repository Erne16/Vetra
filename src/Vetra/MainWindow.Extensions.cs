using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Mağazadan uzantı ekleme

    private string? _storeOffered;

    private void OfferStoreInstall(VetraWebCore core)
    {
        if (_isPrivate || Extensions.StorePageOf(core.Source) is not { } page) return;
        if (_storeOffered == page.Id) return;
        _storeOffered = page.Id;
        if (_prefs.Extensions.Any(x => x.Folder.EndsWith(page.Id, StringComparison.OrdinalIgnoreCase)))
        {
            ShowInfoBar("Bu uzantı Vetra'da zaten yüklü.", "Uzantıları yönet", OpenExtensionsSettings, icon: "IconPuzzle");
            return;
        }
        ShowInfoBar("Mağazanın “ekle” düğmesi Vetra'da çalışmaz. Bu uzantıyı Vetra'ya buradan ekleyebilirsiniz.", "Vetra'ya ekle", async () =>
        {
            ShowInfoBar("Uzantı indiriliyor ve yükleniyor…", null, null, icon: "IconPuzzle");
            try
            {
                var (name, live) = await Extensions.InstallFromStoreAsync(core.Profile, _prefs, page.Id, page.Edge, this);
                RebuildExtensionsToolbar();
                if (live) ShowInfoBar(Loc.Fmt("“{0}” eklendi. Açık sayfalarda çalışması için sayfayı yenileyin.", name), "Sayfayı yenile", () => { HideInfoBar(); CurrentCore?.Reload(); }, "Kapat", HideInfoBar, "IconPuzzle");
                else ShowInfoBar(Loc.Fmt("“{0}” eklendi. Sayfalarda tam çalışması için Vetra'yı yeniden başlatın.", name), "Şimdi yeniden başlat", App.Restart, icon: "IconPuzzle");
            }
            catch (OperationCanceledException)
            {
                _storeOffered = null;
                ShowToast("Uzantı kurulumu iptal edildi.");
            }
            catch (Exception ex)
            {
                ShowInfoBar("Uzantı eklenemedi: " + ex.Message, "Tekrar dene", () => { _storeOffered = null; OfferStoreInstall(core); }, icon: "IconPuzzle");
            }
        }, icon: "IconPuzzle");
    }

    private void OpenExtensionsSettings()
    {
        ShowSettings();
        if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar")?.Page is SettingsPage page) page.ShowPage(7);
    }
}
