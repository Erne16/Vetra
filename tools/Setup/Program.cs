using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace VetraSetup;

/// <summary>
/// Tek tık kurulum: exe'nin sonuna eklenmiş paketi (zip) geçici klasöre açar, "Vetra.exe --install" ile Vetra'nın kendi
/// kurulum penceresini başlatır, o kapanınca geçici dosyaları siler. Ağa hiç bağlanmaz.
/// Dosya sonu düzeni: [açıcı exe][zip][8 bayt zip uzunluğu][8 bayt "VETRAPAY"].
/// </summary>
internal static unsafe class Program
{
    private static readonly byte[] Magic = "VETRAPAY"u8.ToArray();
    private static readonly bool Tr = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
    private static IntPtr _bar, _label, _hwnd;

    [STAThread]
    private static int Main()
    {
        var self = Environment.ProcessPath;
        if (self is null) return Fail(Tr ? "Kurulum dosyasının yeri bulunamadı." : "Cannot locate the setup file.");
        if (!TryOpenPayload(self, out var file, out var offset, out var length))
            return Fail(Tr ? "Bu kurulum dosyası eksik ya da bozuk. Lütfen yeniden indirin." : "This setup file is incomplete or damaged. Please download it again.");

        var temp = Path.Combine(Path.GetTempPath(), "Vetra-kurulum-" + Guid.NewGuid().ToString("N"));
        var exitCode = 0;
        string? error = null;
        CreateUi();
        var worker = new Thread(() =>
        {
            try
            {
                Extract(file, offset, length, temp);
                var exe = Path.Combine(temp, "Vetra.exe");
                if (!File.Exists(exe)) throw new FileNotFoundException(Tr ? "Pakette Vetra.exe yok." : "Vetra.exe is missing in the package.");
                // Kurulum penceresi öne gelebilsin: önce ön plan izni verilir, çocuk işlem başlar, sonra bu pencere kapanır
                // (eskiden önce kapanıyordu; ön plan hakkı kaybolup Vetra Kurulum arkada açılıyordu).
                AllowSetForegroundWindow(-1);
                var p = Process.Start(new ProcessStartInfo(exe, "--install") { UseShellExecute = true, WorkingDirectory = temp });
                try { p?.WaitForInputIdle(4000); } catch { }
                PostMessage(_hwnd, WM_CLOSE, 0, 0);
                p?.WaitForExit();
            }
            catch (Exception ex) { error = ex.Message; exitCode = 1; PostMessage(_hwnd, WM_CLOSE, 0, 0); }
            finally { try { file.Dispose(); } catch { } }
        }) { IsBackground = false };
        worker.Start();
        MessageLoop();
        worker.Join();
        try { Directory.Delete(temp, recursive: true); } catch { }
        if (error is not null) Fail((Tr ? "Kurulum başlatılamadı: " : "Setup could not start: ") + error);
        return exitCode;
    }

    private static bool TryOpenPayload(string path, out FileStream file, out long offset, out long length)
    {
        file = null!; offset = 0; length = 0;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length < 16) return false;
            var tail = new byte[16];
            file.Seek(-16, SeekOrigin.End);
            file.ReadExactly(tail);
            if (!tail.AsSpan(8).SequenceEqual(Magic)) return false;
            length = BitConverter.ToInt64(tail, 0);
            offset = file.Length - 16 - length;
            return length > 0 && offset > 0;
        }
        catch { return false; }
    }

    private static void Extract(FileStream file, long offset, long length, string target)
    {
        Directory.CreateDirectory(target);
        var root = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
        using var zip = new ZipArchive(new RangeStream(file, offset, length), ZipArchiveMode.Read);
        long total = Math.Max(1, zip.Entries.Sum(e => e.Length)), done = 0;
        int lastPct = -1;
        foreach (var entry in zip.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(target, entry.FullName));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Geçersiz yol");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) { Directory.CreateDirectory(dest); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var src = entry.Open())
            using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buf = new byte[1 << 16];
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    var pct = (int)(done * 100 / total);
                    if (pct != lastPct) { lastPct = pct; SendMessage(_bar, PBM_SETPOS, pct, 0); }
                }
            }
        }
    }

    private static int Fail(string text)
    {
        MessageBoxW(IntPtr.Zero, text, "Vetra", 0x10);
        return 1;
    }

    // ---------------------------------------------------------------- küçük Win32 penceresi

    private const uint WM_CLOSE = 0x0010, WM_DESTROY = 0x0002, WM_SETFONT = 0x0030, PBM_SETPOS = 0x0402;
    private static WndProc? _proc; // GC toplamasın diye alanda tutulur

    private delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName, lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(uint ex, string cls, string? title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] private static extern int GetMessageW(out MSG m, IntPtr h, uint a, uint b);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, nint w, nint l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, uint m, nint w, nint l);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursorW(IntPtr inst, IntPtr name);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(IntPtr h, string text, string caption, uint type);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int i);
    [DllImport("kernel32.dll")] private static extern IntPtr GetModuleHandleW(string? name);

    private static void CreateUi()
    {
        _proc = (h, m, w, l) =>
        {
            if (m == WM_DESTROY) { PostQuitMessage(0); return IntPtr.Zero; }
            return DefWindowProcW(h, m, w, l);
        };
        var inst = GetModuleHandleW(null);
        var wc = new WNDCLASS { lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc), hInstance = inst, hCursor = LoadCursorW(IntPtr.Zero, 32512), hbrBackground = (IntPtr)(5 + 1), lpszClassName = "VetraSetupWnd" };
        RegisterClassW(ref wc);
        const int w = 420, h = 130;
        var x = (GetSystemMetrics(0) - w) / 2; var y = (GetSystemMetrics(1) - h) / 2;
        // WS_CAPTION | WS_SYSMENU değil: yalnızca başlık çubuğu (kapatma düğmesi yok), çıkarma sırasında yanlışlıkla kapatılmasın.
        _hwnd = CreateWindowExW(0, "VetraSetupWnd", "Vetra", 0x00C00000 | 0x10000000, x, y, w, h, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        var font = GetStockObject(17);
        _label = CreateWindowExW(0, "STATIC", Tr ? "Vetra kurulum dosyaları hazırlanıyor…" : "Preparing Vetra setup files…", 0x50000000, 20, 18, w - 56, 22, _hwnd, IntPtr.Zero, inst, IntPtr.Zero);
        SendMessage(_label, WM_SETFONT, font, 1);
        _bar = CreateWindowExW(0, "msctls_progress32", null, 0x50000000, 20, 50, w - 56, 18, _hwnd, IntPtr.Zero, inst, IntPtr.Zero);
        ShowWindow(_hwnd, 5);
    }

    private static void MessageLoop()
    {
        while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessageW(ref m); }
    }

    /// <summary>Dosyanın [offset, offset+length) aralığını ayrı bir akış gibi gösterir (zip'in başlangıcı 0 sayılır).</summary>
    private sealed class RangeStream : Stream
    {
        private readonly Stream _inner; private readonly long _offset, _length; private long _pos;
        public RangeStream(Stream inner, long offset, long length) { _inner = inner; _offset = offset; _length = length; }
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _pos; set => _pos = Math.Clamp(value, 0, _length); }
        public override int Read(byte[] buffer, int off, int count)
        {
            var left = _length - _pos; if (left <= 0) return 0;
            _inner.Position = _offset + _pos;
            var n = _inner.Read(buffer, off, (int)Math.Min(count, left)); _pos += n; return n;
        }
        public override long Seek(long o, SeekOrigin origin) { Position = origin switch { SeekOrigin.Begin => o, SeekOrigin.Current => _pos + o, _ => _length + o }; return _pos; }
        public override void Flush() { }
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
