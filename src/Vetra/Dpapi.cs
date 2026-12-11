using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Vetra;

/// <summary>Windows DPAPI ile geçerli Windows kullanıcısına bağlı şifreleme/çözme yardımcısı.</summary>
internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    internal static byte[] Protect(byte[] input, byte[] entropy) => Run(input, entropy, protect: true);
    internal static byte[] Unprotect(byte[] input, byte[] entropy) => Run(input, entropy, protect: false);

    private static byte[] Run(byte[] input, byte[] entropy, bool protect)
    {
        var inPtr = Marshal.AllocHGlobal(input.Length);
        var entPtr = Marshal.AllocHGlobal(entropy.Length);
        try
        {
            Marshal.Copy(input, 0, inPtr, input.Length);
            Marshal.Copy(entropy, 0, entPtr, entropy.Length);
            var dataIn = new DataBlob { cbData = input.Length, pbData = inPtr };
            var entBlob = new DataBlob { cbData = entropy.Length, pbData = entPtr };
            DataBlob dataOut;
            var ok = protect
                ? CryptProtectData(ref dataIn, "Vetra", ref entBlob, IntPtr.Zero, IntPtr.Zero, 0, out dataOut)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, 0, out dataOut);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, result.Length);
                return result;
            }
            finally
            {
                if (dataOut.pbData != IntPtr.Zero && dataOut.cbData > 0)
                    Marshal.Copy(new byte[dataOut.cbData], 0, dataOut.pbData, dataOut.cbData);
                LocalFree(dataOut.pbData);
            }
        }
        finally
        {
            Marshal.Copy(new byte[input.Length], 0, inPtr, input.Length);
            Marshal.Copy(new byte[entropy.Length], 0, entPtr, entropy.Length);
            Marshal.FreeHGlobal(inPtr);
            Marshal.FreeHGlobal(entPtr);
        }
    }
}
