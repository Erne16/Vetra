using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Vetra;

/// <summary>
/// Şifreyi panoya koyar: Windows pano geçmişine ve bulut panosuna girmesini engeller, belirli süre sonra
/// (pano hâlâ bizim koyduğumuz şifreyi tutuyorsa) panoyu temizler.
/// </summary>
public static class SecretClipboard
{
    private static DispatcherTimer? _clearTimer;
    private static string? _lastSecret;

    public static void Copy(string secret, int clearAfterSeconds = 20)
    {
        try
        {
            var data = new DataObject();
            data.SetText(secret);
            // Windows 10/11: bu biçimler panoya "izlemeye ve geçmişe alma" demektir.
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(BitConverter.GetBytes(1)));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
            Clipboard.SetDataObject(data, copy: true);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Pano başka bir program tarafından kilitliyse sessizce geç; kullanıcı yeniden dener.
            return;
        }

        _lastSecret = secret;
        _clearTimer?.Stop();
        _clearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(clearAfterSeconds) };
        _clearTimer.Tick += (_, _) =>
        {
            _clearTimer?.Stop();
            try
            {
                if (_lastSecret is not null && Clipboard.ContainsText() && Clipboard.GetText() == _lastSecret) Clipboard.Clear();
            }
            catch
            {
                // Pano o an kullanılamıyorsa temizlenemedi; yapacak bir şey yok.
            }
            _lastSecret = null;
        };
        _clearTimer.Start();
    }

    /// <summary>Kasa kilitlendiğinde pano hâlâ bizim kopyaladığımız şifreyi tutuyorsa anında temizler.</summary>
    public static void ClearNow()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(ClearNow);
            return;
        }

        _clearTimer?.Stop();
        try
        {
            if (_lastSecret is not null && Clipboard.ContainsText() && Clipboard.GetText() == _lastSecret)
                Clipboard.Clear();
        }
        catch { }
        _lastSecret = null;
    }
}
