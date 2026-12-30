using System.IO;
using System.Runtime.InteropServices;

namespace Vetra;

/// <summary>Windows'un bilinen klasörleri. .NET'in listesinde İndirilenler yoktur.</summary>
public static class KnownFolders
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>İndirilenler; kullanıcı başka sürücüye taşımışsa oradaki yeri.</summary>
    public static string Downloads
    {
        get
        {
            var text = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(DownloadsId, 0, IntPtr.Zero, out text) == 0 && Marshal.PtrToStringUni(text) is { Length: > 0 } path) return path;
            }
            catch { /* aşağıdaki varsayılan kullanılır */ }
            finally { Marshal.FreeCoTaskMem(text); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }
}
