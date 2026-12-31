namespace Vetra;

/// <summary>Son güncellemenin zamanı, okununca hemen anlaşılacak biçimde: "bugün 09:12", "dün 14:05", "5 gün önce".</summary>
public static class UpdateTimes
{
    /// <summary>Hiç yapılmadıysa null. Gelecekte görünen zaman (saat geri alınmış) da bilinmiyor sayılır.</summary>
    public static string? Last(DateTime utc, DateTime nowUtc)
    {
        if (utc.Year < 2000 || utc > nowUtc.AddMinutes(5)) return null;
        var local = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        var days = (DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc).ToLocalTime().Date - local.Date).Days;
        return days switch
        {
            <= 0 => Loc.Fmt("bugün {0}", local.ToString("HH:mm")),
            1 => Loc.Fmt("dün {0}", local.ToString("HH:mm")),
            _ => Loc.Fmt("{0} gün önce", days),
        };
    }
}
