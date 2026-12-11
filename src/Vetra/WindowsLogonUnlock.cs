using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Vetra;

/// <summary>
/// Windows Hello olmayan bilgisayarlar için: kasayı, Windows'un kendi giriş penceresiyle (PIN ya da şifre) doğrulayarak açar.
/// Kasa anahtarı, Windows hesabınıza bağlı (DPAPI) olarak bu bilgisayarda saklanır.
///
/// DİKKAT, bu bir kolaylıktır, güçlü bir koruma değil: kasa dosyası ve anahtar kaydı başka bilgisayarda açılamaz, ama bu
/// bilgisayarda sizin hesabınızla çalışan bir zararlı yazılım DPAPI'yi PIN sormadan kullanabilir. Windows Hello (TPM) varsa
/// <see cref="HelloUnlock"/> tercih edilir.
/// </summary>
public static class WindowsLogonUnlock
{
    private static string FilePath => Path.Combine(AppData.Folder, "vault.winauth");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("vetra-winauth-v1");

    public static bool IsEnrolled => File.Exists(FilePath);

    public static void Disable()
    {
        try { File.Delete(FilePath); } catch { }
    }

    public static async Task<bool> EnrollAsync(PasswordVault vault)
    {
        if (!vault.IsUnlocked) return false;
        byte[]? key = null;
        try
        {
            if (!await VerifyAsync("Vetra şifre kasası: Windows PIN'iyle açmayı etkinleştirmek için kimliğinizi doğrulayın.")) return false;
            key = vault.CopyKeyForSealing();
            var sealedKey = Dpapi(key, protect: true);
            Directory.CreateDirectory(AppData.Folder);
            var temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, sealedKey);
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch
        {
            Disable();
            return false;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Kasa anahtarı değişince (eski biçimden taşıma) kayıt, doğrulama sormadan yeni anahtarla yeniden mühürlenir.</summary>
    public static void Reseal(byte[] newKey)
    {
        if (!IsEnrolled) return;
        try
        {
            var temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, Dpapi(newKey, protect: true));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch { Disable(); }
    }

    public static async Task<bool> UnlockAsync(PasswordVault vault)
    {
        if (vault.IsUnlocked) return true;
        if (!IsEnrolled || !vault.Exists) return false;
        byte[]? key = null;
        try
        {
            if (!await VerifyAsync("Vetra şifre kasasının kilidini açmak için kimliğinizi doğrulayın.")) return false;
            key = Dpapi(File.ReadAllBytes(FilePath), protect: false);
            return key.Length == 32 && vault.TryUnlockWithKey(key);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    // ------------------------------------------------------------------ DPAPI

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    private static byte[] Dpapi(byte[] input, bool protect)
    {
        var inPtr = Marshal.AllocHGlobal(input.Length);
        var entPtr = Marshal.AllocHGlobal(Entropy.Length);
        try
        {
            Marshal.Copy(input, 0, inPtr, input.Length);
            Marshal.Copy(Entropy, 0, entPtr, Entropy.Length);
            var dataIn = new DataBlob { cbData = input.Length, pbData = inPtr };
            var entropy = new DataBlob { cbData = Entropy.Length, pbData = entPtr };
            DataBlob dataOut;
            var ok = protect
                ? CryptProtectData(ref dataIn, "Vetra", ref entropy, IntPtr.Zero, IntPtr.Zero, 0, out dataOut)
                : CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, 0, out dataOut);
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
            Marshal.Copy(new byte[Entropy.Length], 0, entPtr, Entropy.Length);
            Marshal.FreeHGlobal(inPtr);
            Marshal.FreeHGlobal(entPtr);
        }
    }

    // ------------------------------------------------------------------ Windows giriş penceresi

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int cbSize; public IntPtr hwndParent; public string pszMessageText; public string pszCaptionText; public IntPtr hbmBanner;
    }

    [DllImport("credui.dll", CharSet = CharSet.Unicode)]
    private static extern int CredUIPromptForWindowsCredentials(ref CredUiInfo info, int authError, ref uint authPackage,
        IntPtr inAuthBuffer, uint inAuthBufferSize, out IntPtr outAuthBuffer, out uint outAuthBufferSize, ref bool save, int flags);

    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredUnPackAuthenticationBuffer(int flags, IntPtr authBuffer, uint authBufferSize,
        StringBuilder? userName, ref int maxUserName, StringBuilder? domainName, ref int maxDomainName, StringBuilder? password, ref int maxPassword);

    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredPackAuthenticationBuffer(int flags, string userName, string password, IntPtr packed, ref int packedSize);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string? domain, string password, int logonType, int provider, out IntPtr token);

    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ole32.dll")] private static extern void CoTaskMemFree(IntPtr ptr);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredIsProtected(string protectedCredentials, out int protectionType);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredUnprotect(bool asSelf, string protectedCredentials, int protectedLength, StringBuilder? credentials, ref int maxChars);

    /// <summary>
    /// Önce Windows'un "kimliğinizi doğrulayın" (Windows Hello / PIN) penceresi denenir; Brave ve Chrome da bunu kullanır.
    /// Bu bilgisayarda kullanılamıyorsa klasik Windows giriş penceresine düşülür.
    /// </summary>
    public static async Task<bool> VerifyAsync(string message)
    {
        LastError = "";
        var owner = IntPtr.Zero;
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            var w = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().FirstOrDefault(x => x.IsActive)
                    ?? System.Windows.Application.Current.MainWindow;
            if (w is not null) owner = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        });

        try
        {
            var result = await Windows.Security.Credentials.UI.UserConsentVerifierInterop.RequestVerificationForWindowAsync(owner, message);
            switch (result)
            {
                case Windows.Security.Credentials.UI.UserConsentVerificationResult.Verified: return true;
                case Windows.Security.Credentials.UI.UserConsentVerificationResult.Canceled: LastError = Loc.T("iptal edildi"); return false;
                case Windows.Security.Credentials.UI.UserConsentVerificationResult.RetriesExhausted: LastError = Loc.T("çok fazla deneme"); return false;
                // DeviceNotPresent, NotConfiguredForUser, DisabledByPolicy, DeviceBusy: klasik pencereye geç
            }
        }
        catch { /* bu Windows sürümünde yok: klasik pencereye geç */ }

        return await Task.Run(() => VerifyUser(message, owner));
    }

    /// <summary>Son başarısız denemenin nedeni (kullanıcıya gösterilir, sorun bildirmek için).</summary>
    public static string LastError { get; private set; } = "";

    /// <summary>
    /// Windows'un kendi "kimliğinizi doğrulayın" penceresini açar. Yalnızca şu anki kullanıcının giriş yolları (PIN, şifre)
    /// listelenir, hesap adı sorulmaz. Girilen bilgi Windows'a doğrulatılır; doğrulanırsa true.
    /// </summary>
    private static bool VerifyUser(string message, IntPtr owner)
    {

        var info = new CredUiInfo { cbSize = Marshal.SizeOf<CredUiInfo>(), hwndParent = owner, pszCaptionText = "Vetra", pszMessageText = message };
        uint package = 0;
        var save = false;
        var current = System.Security.Principal.WindowsIdentity.GetCurrent();

        const int CREDUIWIN_ENUMERATE_CURRENT_USER = 0x200;
        var result = CredUIPromptForWindowsCredentials(ref info, 0, ref package, IntPtr.Zero, 0, out var buffer, out var size, ref save,
            CREDUIWIN_ENUMERATE_CURRENT_USER);
        if (result == 1223) { LastError = Loc.T("iptal edildi"); return false; } // ERROR_CANCELLED
        if (result != 0 || buffer == IntPtr.Zero) { LastError = Loc.T("pencere açılamadı (") + result + ")"; return false; }

        try
        {
            // PIN (ve akıllı kart) girdisi şifre gibi doğrulanamaz: Windows'un güvenlik servisine (LSA) olduğu gibi verilir.
            if (LsaVerify(buffer, size, package, current)) { LastError = ""; return true; }
            var lsaError = LastError;

            if (!Unpack(buffer, size, out var user, out var domain, out var password)) { LastError = lsaError; return false; }
            try
            {
                // Önce ağ oturumu (Chrome'un da kullandığı, en az yetki isteyen doğrulama), olmazsa etkileşimli oturum denenir.
                foreach (var logonType in new[] { 3 /* NETWORK */, 2 /* INTERACTIVE */, 8 /* NETWORK_CLEARTEXT */ })
                {
                    if (!LogonUser(user, domain.Length > 0 ? domain : null, password, logonType, 0, out var token))
                    {
                        LastError = Loc.T("Windows doğrulamadı (") + Marshal.GetLastWin32Error() + ")";
                        continue;
                    }
                    try
                    {
                        // Doğrulanan hesap gerçekten şu anki Windows kullanıcısı mı? (Başka bir hesabın şifresi kabul edilmez.)
                        using var identity = new System.Security.Principal.WindowsIdentity(token);
                        if (identity.User is not null && current.User is not null && identity.User.Equals(current.User)) { LastError = ""; return true; }
                        LastError = Loc.T("başka bir hesap");
                        return false;
                    }
                    finally { CloseHandle(token); }
                }
                return false;
            }
            finally
            {
                password = ""; // bellekte uzun tutulmasın
            }
        }
        finally
        {
            // Girilen bilgi bellekte kalmasın.
            var zero = new byte[size];
            Marshal.Copy(zero, 0, buffer, (int)size);
            CoTaskMemFree(buffer);
        }
    }

    // ------------------------------------------------------------------ LSA ile doğrulama (PIN için)

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaString { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenSource
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public byte[] SourceName;
        public long SourceIdentifier;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QuotaLimits { public IntPtr PagedPoolLimit, NonPagedPoolLimit, MinimumWorkingSetSize, MaximumWorkingSetSize, PagefileLimit; public long TimeLimit; }

    [DllImport("secur32.dll")] private static extern int LsaConnectUntrusted(out IntPtr handle);
    [DllImport("secur32.dll")] private static extern int LsaDeregisterLogonProcess(IntPtr handle);
    [DllImport("secur32.dll")] private static extern int LsaFreeReturnBuffer(IntPtr buffer);
    [DllImport("secur32.dll")]
    private static extern int LsaLogonUser(IntPtr handle, ref LsaString originName, int logonType, uint authPackage, IntPtr authInfo, uint authInfoLength,
        IntPtr localGroups, ref TokenSource source, out IntPtr profile, out uint profileLength, out long logonId, out IntPtr token, out QuotaLimits quotas, out int subStatus);
    [DllImport("advapi32.dll")] private static extern int LsaNtStatusToWinError(int status);

    /// <summary>CredUI'nin verdiği girdiyi (PIN dahil) Windows'un kendisine doğrulatır; doğrulanan hesap şu anki kullanıcı olmalıdır.</summary>
    private static bool LsaVerify(IntPtr buffer, uint size, uint package, System.Security.Principal.WindowsIdentity current)
    {
        if (LsaConnectUntrusted(out var lsa) != 0) { LastError = Loc.T("LSA bağlanamadı"); return false; }
        var name = Marshal.StringToHGlobalAnsi("Vetra");
        try
        {
            var origin = new LsaString { Length = 5, MaximumLength = 6, Buffer = name };
            var source = new TokenSource { SourceName = new byte[] { 86, 101, 116, 114, 97, 0, 0, 0 } /* Vetra */ };
            foreach (var logonType in new[] { 2 /* Interactive */, 3 /* Network */ })
            {
                var status = LsaLogonUser(lsa, ref origin, logonType, package, buffer, size, IntPtr.Zero, ref source,
                    out var profile, out _, out _, out var token, out _, out _);
                if (profile != IntPtr.Zero) LsaFreeReturnBuffer(profile);
                if (status != 0) { LastError = Loc.T("Windows doğrulamadı (") + LsaNtStatusToWinError(status) + ")"; continue; }
                try
                {
                    using var identity = new System.Security.Principal.WindowsIdentity(token);
                    if (identity.User is not null && current.User is not null && identity.User.Equals(current.User)) return true;
                    LastError = Loc.T("başka bir hesap");
                    return false;
                }
                finally { CloseHandle(token); }
            }
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(name);
            LsaDeregisterLogonProcess(lsa);
        }
    }

    /// <summary>Penceredeki girdiyi açar; gerekirse tampon büyütülür ve korumalı biçim çözülür.</summary>
    private static bool Unpack(IntPtr buffer, uint size, out string user, out string domain, out string password)
    {
        user = domain = password = "";
        foreach (var flags in new[] { 0, 1 /* CRED_PACK_PROTECTED_CREDENTIALS */ })
        {
            int userLen = 1024, domainLen = 1024, passLen = 1024;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var u = new StringBuilder(userLen); var d = new StringBuilder(domainLen); var p = new StringBuilder(passLen);
                if (CredUnPackAuthenticationBuffer(flags, buffer, size, u, ref userLen, d, ref domainLen, p, ref passLen))
                {
                    user = u.ToString(); domain = d.ToString(); password = p.ToString();
                    if (CredIsProtected(password, out var type) && type != 0) // korumalı: düz hale çevir
                    {
                        var max = 1024;
                        var plain = new StringBuilder(max);
                        if (CredUnprotect(true, password, password.Length + 1, plain, ref max)) password = plain.ToString();
                    }
                    return true;
                }
                if (Marshal.GetLastWin32Error() != 122) break; // ERROR_INSUFFICIENT_BUFFER değilse bu bayrakla olmaz
            }
        }
        LastError = Loc.T("girdi okunamadı (") + Marshal.GetLastWin32Error() + ")";
        return false;
    }
}
