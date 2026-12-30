using System.Windows;

namespace Vetra;

internal enum UpdatePhase { None, Downloading, Unpacking, Ready, Failed }

/// <summary>
/// Güncellemenin durumu, bütün pencereler için tek. Bilgi çubuğundan ayrı bir çubukta gösterilir: bilgi çubuğu sekme değişince ya da sayfa
/// açılınca kalkıyordu, "İndiriliyor…" yazısı üç saniyede kayboluyordu; kullanıcı inen güncellemeyi göremeyip Vetra'yı kapatıyordu.
/// </summary>
internal static class UpdateState
{
    public static string? ReadyExe;
    public static string? ReadyVersion;
    public static bool ApplyStarted;

    public static UpdatePhase Phase;
    public static string Version = "";
    public static long Done, Total;
    public static string Error = "";
    public static bool BarHidden;
    public static CancellationTokenSource? Cancel;

    public static void Set(UpdatePhase phase, string version, string error = "")
    {
        Phase = phase; Version = version; Error = error; BarHidden = false;
        if (phase == UpdatePhase.Downloading) Done = Total = 0;
        Show();
    }

    /// <summary>Arka plan iş parçacığından da çağrılabilir.</summary>
    public static void Show() => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        foreach (var window in Application.Current.Windows.OfType<MainWindow>()) window.RefreshUpdateBar();
    });
}

public partial class MainWindow
{
    internal void RefreshUpdateBar()
    {
        var phase = UpdateState.Phase;
        if (_isPrivate || _appMode || _fullscreen || UpdateState.BarHidden || phase == UpdatePhase.None) { UpdateBar.Visibility = Visibility.Collapsed; return; }

        var known = phase == UpdatePhase.Downloading && UpdateState.Total > 0;
        UpdateText.Text = phase switch
        {
            UpdatePhase.Downloading when known => Loc.Fmt("Vetra {0} indiriliyor: %{1} ({2} / {3} MB). Bitene kadar Vetra'yı açık bırakın.", UpdateState.Version,
                UpdateState.Done * 100 / UpdateState.Total, UpdateState.Done >> 20, UpdateState.Total >> 20),
            UpdatePhase.Downloading => Loc.Fmt("Vetra {0} indiriliyor… Bitene kadar Vetra'yı açık bırakın.", UpdateState.Version),
            UpdatePhase.Unpacking => Loc.Fmt("Vetra {0} indi, kuruluma hazırlanıyor…", UpdateState.Version),
            UpdatePhase.Ready => Loc.Fmt("Vetra {0} hazır. Şimdi yeniden başlatın ya da Vetra'yı kapatınca kendiliğinden kurulsun.", UpdateState.Version),
            _ => Loc.Fmt("Güncelleme yapılamadı: {0}", UpdateState.Error),
        };
        UpdateProgress.Visibility = phase is UpdatePhase.Downloading or UpdatePhase.Unpacking ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.IsIndeterminate = !known;
        UpdateProgress.Value = known ? UpdateState.Done * 100.0 / UpdateState.Total : 0;
        UpdatePrimary.Content = phase == UpdatePhase.Ready ? Loc.T("Yeniden başlat ve kur") : Loc.T("Tekrar dene");
        UpdatePrimary.Visibility = phase is UpdatePhase.Ready or UpdatePhase.Failed ? Visibility.Visible : Visibility.Collapsed;
        UpdateSecondary.Content = phase switch { UpdatePhase.Downloading => Loc.T("Vazgeç"), UpdatePhase.Ready => Loc.T("Sonra"), _ => Loc.T("Kapat") };
        UpdateSecondary.Visibility = phase == UpdatePhase.Unpacking ? Visibility.Collapsed : Visibility.Visible;
        UpdateBar.Visibility = Visibility.Visible;
    }

    private void UpdatePrimary_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateState.Phase == UpdatePhase.Ready) ApplyUpdateNow();
        else { UpdateState.Set(UpdatePhase.None, ""); _ = CheckForUpdatesAsync(); }
    }

    private void UpdateSecondary_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateState.Phase == UpdatePhase.Downloading) { UpdateState.Cancel?.Cancel(); return; }
        UpdateState.BarHidden = true;
        UpdateState.Show();
    }
}
