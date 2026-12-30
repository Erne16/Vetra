using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Sekme dışındaki sayfalar: hızlı önizleme, kenar paneli

    /// <summary>
    /// Sayfanın açılacağı oturum: gizli pencerede gizli oturum, tek kullanımlık ya da konteyner sekmesinden açılıyorsa o sekmeninki; yoksa null
    /// (ana profil). Verilmezse gizli pencerenin önizlemesi, sitelere ana profilin çerezlerini gönderiyordu.
    /// </summary>
    private VetraControllerOptions? ProfileOptions(BrowserTab? origin)
    {
        var disposable = origin?.IsDisposable == true;
        if (!_isPrivate && !disposable && origin?.ContainerName is null) return null;
        var options = _env!.CreateControllerOptions();
        options.IsInPrivateModeEnabled = _isPrivate || disposable;
        options.SessionKey = _sessionKey;
        if (origin?.ContainerName is { } container) options.ProfileName = ContainerProfileName(container);
        if (disposable && origin!.DisposableProfile is { } profile) options.ProfileName = profile;
        return options;
    }

    /// <summary>Sekmelerdeki koruma (reklam, izleyici, oltalama, üçüncü taraf çerez, parmak izi) bu sayfalarda da çalışsın. İlk adresten önce çağrılır.</summary>
    private async Task GuardViewAsync(VetraWebView view, VetraWebCore core, BrowserTab? origin)
    {
        var shell = new BrowserTab(view) { IsDisposable = origin?.IsDisposable == true, ContainerName = origin?.ContainerName, DisposableProfile = origin?.DisposableProfile };
        ApplyTrackingPrevention(core);
        HookRequests(shell, core);
        core.ContentLoading += (_, e) => ApplyCosmeticFilter(shell, core, e);
        await AwaitProtectionAsync(shell);
    }
}
