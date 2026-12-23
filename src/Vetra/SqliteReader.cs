using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Vetra;

/// <summary>
/// Windows'un kendi SQLite kitaplığıyla (winsqlite3.dll) küçük, yalnızca okuyan bir sorgu aracı; ek paket gerekmez.
/// Asıl dosyaya dokunulmaz: tarayıcı açık olabileceği için geçici bir kopyası okunur ve hemen silinir.
/// </summary>
internal static class SqliteReader
{
    private const string Dll = "winsqlite3.dll";
    private const int Row = 100;

    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr stmt, IntPtr tail);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern IntPtr sqlite3_column_text(IntPtr stmt, int column);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] private static extern int sqlite3_column_bytes(IntPtr stmt, int column);

    /// <summary>Sorgunun satırları (her değer metin; NULL ise null). Dosya okunamazsa ya da bozuksa hata fırlatır.</summary>
    public static List<string?[]> Query(string file, string sql, int maxRows = 50_000)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Vetra-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var copy = Path.Combine(dir, "db");
            Copy(file, copy);
            if (File.Exists(file + "-wal")) Copy(file + "-wal", copy + "-wal"); // henüz ana dosyaya işlenmemiş son kayıtlar
            return Read(copy, sql, maxRows);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch { } }
    }

    private static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        source.CopyTo(target);
    }

    private static List<string?[]> Read(string file, string sql, int maxRows)
    {
        var rows = new List<string?[]>();
        IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out db, 2 /* var olan dosya; WAL kopyası için okuma-yazma */, IntPtr.Zero) != 0)
                throw new InvalidDataException("Veritabanı açılamadı.");
            if (sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out stmt, IntPtr.Zero) != 0)
                throw new InvalidDataException("Veritabanı beklenen biçimde değil.");
            var columns = sqlite3_column_count(stmt);
            while (rows.Count < maxRows && sqlite3_step(stmt) == Row)
            {
                var row = new string?[columns];
                for (var i = 0; i < columns; i++)
                    row[i] = sqlite3_column_text(stmt, i) is var p && p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p, sqlite3_column_bytes(stmt, i));
                rows.Add(row);
            }
            return rows;
        }
        finally
        {
            if (stmt != IntPtr.Zero) sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) sqlite3_close_v2(db);
        }
    }
}
