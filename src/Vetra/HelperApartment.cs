namespace Vetra;

/// <summary>
/// Arayüz STA ister (bkz. Program.Main), Chromium'un yardımcı işlemleri ise MTA bekler (GPU işleminde Media Foundation geri çağrıları).
/// Vetra.exe iki rolde de çalıştığı için yardımcı işlemler Chromium başlamadan önce buradan MTA'ya geçer.
/// </summary>
public static class HelperApartment
{
    public static bool Enter()
    {
        // Önce Unknown verilmeden .NET kip değişikliğini kabul etmez.
        Thread.CurrentThread.TrySetApartmentState(ApartmentState.Unknown);
        return Thread.CurrentThread.TrySetApartmentState(ApartmentState.MTA);
    }
}
