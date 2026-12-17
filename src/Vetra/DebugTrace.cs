using System.IO;

namespace Vetra;

/// <summary>
/// Yerel ölçüm izi. Yalnızca VETRA_TRACE=1 (ya da eski adıyla TARAYICI_TRACE=1) ortam değişkeni verilirse,
/// veri klasöründeki trace.log dosyasına yazar.
/// Varsayılan olarak kapalıdır; hiçbir yere gönderilmez.
/// </summary>
public static class DebugTrace
{
    private static readonly string? LogPath =
        (Environment.GetEnvironmentVariable("VETRA_TRACE") ?? Environment.GetEnvironmentVariable("TARAYICI_TRACE")) == "1"
            ? Path.Combine(AppData.Folder, "trace.log")
            : null;

    public static bool Enabled => LogPath is not null;

    /// <summary>İşlem başlangıcından bu yana geçen süreyle bir açılış aşaması kaydeder (yalnızca iz açıkken).</summary>
    public static void Mark(string stage)
    {
        if (LogPath is null) return;
        try { Write($"açılış +{(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0}ms {stage}"); } catch { }
    }

    public static void Write(string message)
    {
        if (LogPath is null) return;
        try
        {
            Directory.CreateDirectory(AppData.Folder);
            File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch
        {
            // İz yazılamıyorsa sessizce geç.
        }
    }
}
