namespace Vetra;

/// <summary>Sayfada gönderilen şifre kasadaki hangi kayda ait? Saf kararlar; soruyu ve kaydı <c>MainWindow.Vault</c> yapar.</summary>
public static class PasswordMatch
{
    public enum Action { None, Add, Update, Choose }

    /// <param name="Entry">Update: şifresi değişecek kayıt.</param>
    /// <param name="Candidates">Choose: sayfa hangi hesap olduğunu söylemedi, kullanıcı seçer.</param>
    public sealed record Decision(Action Action, string Username, VaultEntry? Entry, IReadOnlyList<VaultEntry> Candidates);

    /// <param name="username">Formdaki kullanıcı adı; bilinmiyorsa boş.</param>
    /// <param name="oldPassword">Şifre değiştirme formuna yazılan eski şifre; hesabı, sayfa adı söylemese de belli eder.</param>
    /// <param name="remembered">Girişin önceki adımında yazılan ad. Tahmindir: formdaki ad ve eski şifre ondan önce gelir.</param>
    public static Decision Decide(IEnumerable<VaultEntry> entries, string origin, string username, string password, string oldPassword = "", string remembered = "")
    {
        // Aynı adresteki kayıtlar önce gelir: hesap accounts.site.com'da kayıtlı, şifre myaccount.site.com'da değişiyor olabilir.
        var site = entries.Where(e => SameSite(e.Origin, origin)).OrderBy(e => e.Origin == origin ? 0 : 1).ToList();
        if (username.Length == 0 && oldPassword.Length > 0 && site.Where(e => e.Password == oldPassword).ToList() is { Count: > 0 } known)
        {
            if (oldPassword == password) return Nothing("");
            return known.Count == 1 ? new(Action.Update, known[0].Username, known[0], Array.Empty<VaultEntry>()) : new(Action.Choose, "", null, known);
        }
        if (username.Length == 0) username = remembered;
        if (username.Length > 0)
        {
            var own = site.FirstOrDefault(e => string.Equals(e.Username, username, StringComparison.OrdinalIgnoreCase));
            if (own is null) return new(Action.Add, username, null, Array.Empty<VaultEntry>());
            return own.Password == password ? Nothing(username) : new(Action.Update, own.Username, own, Array.Empty<VaultEntry>());
        }
        if (site.Any(e => e.Password == password)) return Nothing(username);
        return site.Count switch
        {
            0 => new(Action.Add, "", null, Array.Empty<VaultEntry>()),
            1 => new(Action.Update, site[0].Username, site[0], Array.Empty<VaultEntry>()),
            _ => new(Action.Choose, "", null, site),
        };
    }

    private static Decision Nothing(string username) => new(Action.None, username, null, Array.Empty<VaultEntry>());

    /// <summary>
    /// Doldurma listesinin sırası: önce sayfada yazılan hesap (tam ad, sonra başı uyan), sonra en son kullanılan. Gerisi geldiği sırada kalır.
    /// </summary>
    public static IReadOnlyList<VaultEntry> Order(IEnumerable<VaultEntry> entries, string typedUser = "")
        => entries.OrderByDescending(e => Fits(e, typedUser)).ThenByDescending(e => e.LastUsed ?? DateTime.MinValue).ToList();

    /// <summary>2: yazılan ad bu hesap. 1: yazılan, hesabın başı (ör. "@" öncesi). 0: ilgisi yok ya da bir şey yazılmamış.</summary>
    public static int Fits(VaultEntry entry, string typedUser)
    {
        typedUser = typedUser.Trim();
        if (typedUser.Length == 0) return 0;
        return string.Equals(entry.Username, typedUser, StringComparison.OrdinalIgnoreCase) ? 2 : entry.Username.StartsWith(typedUser, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    /// <summary>
    /// Şifre GÜNCELLEMEYİ önermek için iki adres aynı site mi? Doldurmada kullanılmaz (bkz. <see cref="CanFill"/>). İkisi de https olmalı;
    /// ortak barındırma ve tanınmayan ülke uzantılarında ("com.ar") yalnızca birebir aynı adres kabul edilir.
    /// </summary>
    public static bool SameSite(string a, string b)
    {
        if (a == b) return a.Length > 0;
        if (Host(a) is not { } x || Host(b) is not { } y) return false;
        var site = ThirdParties.Registrable(x);
        if (site != ThirdParties.Registrable(y) || ThirdParties.IsSharedSuffix(site)) return false;
        var parts = site.Split('.');
        if (parts.Length < 2 || System.Net.IPAddress.TryParse(site, out _)) return false;
        return parts.Length > 2 || !(parts[1].Length == 2 && parts[0].Length <= 3);
    }

    /// <summary>Kayıt bu sayfada doldurulabilir mi? Birebir aynı adres; tek istisna, https'te "www." farkıdır.</summary>
    public static bool CanFill(string entryOrigin, string pageOrigin)
    {
        if (entryOrigin == pageOrigin) return pageOrigin.Length > 0;
        return Host(entryOrigin) is { } a && Host(pageOrigin) is { } b && (a == "www." + b || b == "www." + a);
    }

    private static string? Host(string origin)
        => Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort ? u.Host.ToLowerInvariant() : null;
}
