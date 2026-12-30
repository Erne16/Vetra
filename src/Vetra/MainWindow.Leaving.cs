using System.Windows;

namespace Vetra;

public partial class MainWindow
{
    // Chrome'daki gibi: soru yalnızca kullanıcı sayfayla etkileşmişse sorulur. Sayfanın kendi "ayrılınsın mı" kuralı çalıştırılıp yanıtına bakılır.
    private const string LeaveScript = """
        (function () {
          try {
            if (!navigator.userActivation || !navigator.userActivation.hasBeenActive) return false;
            var e = document.createEvent('BeforeUnloadEvent');
            e.initEvent('beforeunload', false, true);
            window.dispatchEvent(e);
            return e.defaultPrevented || (typeof e.returnValue === 'string' && e.returnValue.length > 0);
          } catch (x) { return false; }
        })()
        """;

    /// <summary>Sayfada kaydedilmemiş bir şey var mı? Yanıt vermeyen (donmuş) sayfa beklenmez.</summary>
    private static async Task<bool> WantsToStayAsync(BrowserTab tab)
    {
        try
        {
            if (tab.Page is not null || tab.IsSleeping || tab.View.CoreWebView2 is not { } core || !IsWebAddress(core.Source)) return false;
            var asked = core.ExecuteScriptAsync(LeaveScript);
            return await Task.WhenAny(asked, Task.Delay(700)) == asked && await asked == "true";
        }
        catch { return false; }
    }

    private static Task LeaveQuietlyAsync(BrowserTab tab) => tab.View.CoreWebView2 is { } core ? core.LeaveQuietlyAsync() : Task.CompletedTask;

    private readonly HashSet<BrowserTab> _leaving = new(); // sorusu açıkken ikinci kez sorulmasın

    /// <summary>Kullanıcı sekmeleri kapatmak istedi: gönderilmemiş yazısı olan sayfa için önce sorulur.</summary>
    private async Task RequestCloseAsync(params BrowserTab[] tabs)
    {
        foreach (var tab in tabs)
        {
            if (!_tabs.Contains(tab) || !_leaving.Add(tab)) continue;
            try
            {
                if (await WantsToStayAsync(tab) && _tabs.Contains(tab))
                {
                    if (!tab.IsHiddenByWorkspace) TabList.SelectedItem = tab; // hangi sayfa için sorulduğu görünsün
                    if (Msg.Show(this, Loc.Fmt("“{0}” sayfasında kaydedilmemiş değişiklikler olabilir. Sekme yine de kapatılsın mı?", tab.Title), Loc.T("Sekmeyi kapat"),
                            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) continue;
                    await LeaveQuietlyAsync(tab);
                }
                CloseTab(tab);
            }
            catch (InvalidOperationException) { return; } // soru açılırken pencere kapanmış
            finally { _leaving.Remove(tab); }
        }
    }

    private bool _leaveChecked;

    /// <summary>Pencere kapanmadan önce bütün sekmelere bir kez sorulur. true: kapanış ertelendi, yanıta göre yeniden kapatılır.</summary>
    private bool DeferCloseForUnsaved()
    {
        if (_leaveChecked || !_tabs.Any(t => t.Page is null && !t.IsSleeping && t.View.CoreWebView2 is { } core && IsWebAddress(core.Source))) return false;
        _leaveChecked = true;
        _ = AskThenCloseAsync();
        return true;
    }

    private async Task AskThenCloseAsync()
    {
        var unsaved = new List<BrowserTab>();
        try
        {
            var tabs = _tabs.ToList();
            var answers = await Task.WhenAll(tabs.Select(WantsToStayAsync));
            unsaved = tabs.Where((_, i) => answers[i]).ToList();
        }
        catch { /* sorulamadıysa kapanış engellenmez */ }
        if (unsaved.Count > 0)
        {
            TabList.SelectedItem = unsaved[0];
            var text = unsaved.Count == 1
                ? Loc.Fmt("“{0}” sayfasında kaydedilmemiş değişiklikler olabilir. Vetra yine de kapatılsın mı?", unsaved[0].Title)
                : Loc.Fmt("{0} sekmede kaydedilmemiş değişiklikler olabilir. Vetra yine de kapatılsın mı?", unsaved.Count);
            if (Msg.Show(this, text, Loc.T("Vetra'yı kapat"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                _leaveChecked = false;
                return;
            }
            await Task.WhenAll(unsaved.Select(LeaveQuietlyAsync));
        }
        try { Close(); } catch (InvalidOperationException) { /* bu arada kapanmış */ }
    }
}
