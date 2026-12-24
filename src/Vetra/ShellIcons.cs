using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Vetra;

/// <summary>
/// Dosyaların Windows'ta (masaüstünde, klasörde) görünen simgesi: zip için arşiv programının, PDF için okuyucunun simgesi gibi.
/// Simge dosya türünden alınır, dosyanın kendisi okunmaz. Yalnızca simgesini kendi içinde taşıyan programlarda (.exe) dosyaya bakılır.
/// Kısayollarda (.lnk, .url) asla bakılmaz: içlerindeki simge adresi başka bir bilgisayarı gösterip Windows kimlik bilgisini sızdırabilir.
/// </summary>
public static class ShellIcons
{
    private static readonly Dictionary<string, BitmapSource?> Types = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, BitmapSource?> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Dosyanın kendi simgesi var mı (türünün simgesi yetmez mi)?</summary>
    public static bool HasOwnIcon(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".scr" or ".ico" && !path.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>Dosya türünün simgesi; dosyanın var olması gerekmez (inmekte olan ya da silinmiş dosya). Alınamazsa null.</summary>
    public static BitmapSource? ForType(string name)
    {
        string ext;
        try { ext = Path.GetExtension(name); } catch { return null; }
        if (ext.Length > 32) ext = "";
        lock (Types)
        {
            if (Types.TryGetValue(ext, out var known)) return known;
            return Types[ext] = Load("dosya" + ext, typeOnly: true);
        }
    }

    /// <summary>İnmiş bir programın kendi simgesi. Yavaş olabildiği için arka planda alınır.</summary>
    public static Task<BitmapSource?> ForFileAsync(string path)
    {
        string key;
        try { var info = new FileInfo(path); key = $"{path}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"; }
        catch { return Task.FromResult<BitmapSource?>(null); }
        lock (Files) if (Files.TryGetValue(key, out var known)) return Task.FromResult(known);

        var done = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var icon = Load(path, typeOnly: false);
            lock (Files) { if (Files.Count > 200) Files.Clear(); Files[key] = icon; }
            done.SetResult(icon);
        }) { IsBackground = true, Name = "Vetra dosya simgesi" };
        thread.SetApartmentState(ApartmentState.STA); // Windows kabuğu böyle ister
        thread.Start();
        return done.Task;
    }

    private static BitmapSource? Load(string path, bool typeOnly)
    {
        IntPtr list = IntPtr.Zero, icon = IntPtr.Zero;
        try
        {
            var info = new SHFILEINFO();
            var flags = SHGFI_SYSICONINDEX | (typeOnly ? SHGFI_USEFILEATTRIBUTES : 0);
            if (SHGetFileInfo(path, FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) == IntPtr.Zero) return null;
            var id = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"); // IImageList
            if (SHGetImageList(SHIL_EXTRALARGE, ref id, out list) != 0 || list == IntPtr.Zero) return null;
            icon = ImageList_GetIcon(list, info.iIcon & 0xFFFFFF, ILD_TRANSPARENT);
            if (icon == IntPtr.Zero) return null;
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch { return null; } // simge alınamazsa satır tür kutusuyla görünür
        finally
        {
            if (icon != IntPtr.Zero) DestroyIcon(icon);
            if (list != IntPtr.Zero) Marshal.Release(list);
        }
    }

    private const uint SHGFI_SYSICONINDEX = 0x4000, SHGFI_USEFILEATTRIBUTES = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
    private const int SHIL_EXTRALARGE = 2; // 48 piksel, ekran ölçeğine göre büyür
    private const int ILD_TRANSPARENT = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("shell32.dll")]
    private static extern int SHGetImageList(int size, ref Guid id, out IntPtr list);
    [DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_GetIcon(IntPtr list, int index, int flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
