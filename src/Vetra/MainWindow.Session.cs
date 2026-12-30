using System.Windows;
using System.Windows.Threading;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Oturum ("kaldığım yerden devam et")

    private static DispatcherTimer? _sessionTimer;
    private static bool _sessionFrozen; // Windows kapanıyor: sayfalar kapanırken eksik liste kaydedilmesin

    private static IEnumerable<MainWindow> NormalWindows
        => Application.Current.Windows.OfType<MainWindow>().Where(w => !w._isPrivate && !w._appMode && !w._exitCleanupDone);

    /// <summary>
    /// Açık sekmeler çalışırken de birkaç saniyede bir (değiştiyse) kaydedilir. Yalnızca kapanışta kaydedilirken, Vetra çöker ya da bilgisayar
    /// birden kapanırsa bir önceki düzgün kapanışın saatler önceki sekmeleri geri geliyordu.
    /// Eski sekmeler geri yüklendikten sonra başlatılır; yoksa ilk kayıt onların üzerine boş liste yazardı.
    /// </summary>
    private static void KeepSessionSaved()
    {
        if (_sessionTimer is not null) return;
        _sessionTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _sessionTimer.Tick += (_, _) =>
        {
            if (_sessionFrozen || AppState.Settings.StartupMode != "restore" || AppState.Settings.ClearHistoryOnExit) return;
            var windows = NormalWindows.Where(w => w.IsLoaded).ToList();
            if (windows.Count == 0) return; // son pencere kapanıyor: son kaydı kapanış yapar
            var (tabs, selected) = Snapshot(windows);
            SessionStore.SaveLater(tabs, selected);
        };
        _sessionTimer.Start();
    }

    /// <summary>
    /// Kapanırken açık sekmeleri kaydeder. Yalnızca "kaldığım yerden devam et" seçiliyse ve çıkışta geçmiş
    /// silinmeyecekse yapılır; aksi halde eski kayıt da temizlenir, böylece silinmesi istenen adresler kalmaz.
    /// </summary>
    private void SaveSession() => SaveSession(new[] { this });

    private static void SaveSession(IReadOnlyList<MainWindow> windows)
    {
        try
        {
            if (AppState.Settings.StartupMode != "restore" || AppState.Settings.ClearHistoryOnExit) { SessionStore.Clear(); return; }
            var (tabs, selected) = Snapshot(windows);
            SessionStore.Save(tabs, selected);
        }
        catch
        {
            // Oturum kaydedilemese de kapanış engellenmemeli.
        }
    }

    private static (List<SessionTab> Tabs, int Selected) Snapshot(IReadOnlyList<MainWindow> windows)
    {
        var tabs = new List<SessionTab>();
        var selected = 0;
        var front = windows.FirstOrDefault(w => w.IsActive) ?? windows[0];
        foreach (var window in windows)
            foreach (var tab in window._tabs)
            {
                if (tab.NoTrace) continue;
                string? source = null;
                try { source = tab.View.CoreWebView2?.Source; } catch { }
                if (tab.LazyUrl is not null) source = tab.LazyUrl; // henüz yüklenmemiş (tembel) sekme de kaydedilir
                if (!IsWebAddress(source)) continue;
                if (window == front && tab == window.Current) selected = tabs.Count;
                tabs.Add(new SessionTab
                {
                    Url = source!,
                    GroupName = tab.GroupName,
                    GroupColor = tab.GroupColor,
                    Pinned = tab.IsPinned,
                    Title = tab.Title,
                    Workspace = tab.Workspace,
                });
            }
        return (tabs, selected);
    }

    // ---------------------------------------------------------------- Sekme uyutma

    // Uyutmak sayfayı kapatır, dönünce baştan yüklenir. Yazılmış ama gönderilmemiş metin ve yarıda bırakılmış video kaybolacaksa sekme uyutulmaz.
    private const string SleepCheckScript = """
        (function () {
          var typed = Array.prototype.some.call(document.querySelectorAll('input,textarea'), function (e) {
            var t = (e.type || 'text').toLowerCase();
            return !/^(hidden|submit|button|reset|image|checkbox|radio|range|color|search)$/.test(t) && e.value && e.value !== e.defaultValue;
          });
          var watching = Array.prototype.some.call(document.querySelectorAll('video,audio'), function (m) { return m.currentTime > 5 && !m.ended && (m.duration > 60 || m.duration === Infinity); });
          return typed || watching ? -1 : Math.round(window.scrollY || 0);
        })()
        """;

    /// <summary>Bir dakikada bir: seçilen süre boyunca arka planda duran, ses çalmayan ve istisna dışı sekmeleri uyutur.</summary>
    private void SleepIdleTabs()
    {
        if (!_prefs.SleepingTabs) return;
        foreach (var tab in _tabs.ToList())
            if (CanSleep(tab)) _ = SleepTabAsync(tab);
    }

    private bool CanSleep(BrowserTab tab)
    {
        var sleepAfter = SleepSecondsOverride is { } secs ? TimeSpan.FromSeconds(secs) : TimeSpan.FromMinutes(_prefs.EffectiveSleepMinutes());
        if (tab == Current || tab == Current?.SplitPartner || tab.IsSleeping || tab.Page is not null || !_tabs.Contains(tab)) return false;
        if (DateTime.UtcNow - tab.LastActiveUtc < sleepAfter) return false;
        return tab.View.CoreWebView2 is { } core && !tab.IsLoading && !core.IsDocumentPlayingAudio && // müzik/video çalan sekme uyutulmaz
               IsWebAddress(core.Source) && !_prefs.IsSleepExcludedFor(HostOf(core.Source));
    }

    private async Task SleepTabAsync(BrowserTab tab)
    {
        try
        {
            var core = tab.View.CoreWebView2!;
            var answer = await Task.WhenAny(core.ExecuteScriptAsync(SleepCheckScript), Task.Delay(3000)) is Task<string> script ? await script : "null";
            if (!int.TryParse(answer, out var scroll) || scroll < 0) return; // yanıt vermeyen sayfada ne kaybolacağı bilinmez
            if (!CanSleep(tab) || !ReferenceEquals(tab.View.CoreWebView2, core)) return; // beklerken sekmeye dönülmüş olabilir
            await core.LeaveQuietlyAsync();
            tab.LazyUrl = core.Source;
            tab.WakeScroll = scroll;
            tab.IsSleeping = true;
            tab.View.Sleep();
        }
        catch { /* uyutulamazsa açık kalır */ }
    }

    /// <summary>Uykudan uyanan sayfa, bırakıldığı yere kaydırılır; içerik geç gelirse birkaç saniye denenir, kullanıcı kaydırınca bırakılır.</summary>
    private static void RestoreScroll(BrowserTab tab, Vetra.Cef.VetraWebCore core)
    {
        var y = tab.WakeScroll;
        tab.WakeScroll = 0;
        if (y <= 0) return;
        core.RunScript($$"""
            (function () {
              var y = {{y}}, until = Date.now() + 4000, stop = false;
              ['wheel', 'keydown', 'mousedown', 'touchstart'].forEach(function (n) { addEventListener(n, function () { stop = true; }, { once: true, passive: true, capture: true }); });
              (function go() { if (stop || Date.now() > until) return; if (Math.abs(scrollY - y) > 2) scrollTo(0, y); if (Math.abs(scrollY - y) > 2) setTimeout(go, 150); })();
            })()
            """);
    }
}
