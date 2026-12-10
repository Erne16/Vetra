using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;

namespace Vetra;

/// <summary>
/// Boştayken uygulamanın bellek ayak izini küçültür: çöp toplama + çalışma kümesini işletim sistemine geri verme.
/// Sayfalar gerektiğinde geri yüklenir; yalnızca açılış sonrası ve pencere küçültüldüğünde çalıştırılır.
/// </summary>
public static class MemoryTrim
{
    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    public static void Run()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            using var self = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(self.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch
        {
            // Küçültülemezse sorun değil.
        }
    }
}
