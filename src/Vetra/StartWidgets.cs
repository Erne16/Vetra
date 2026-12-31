using System.Globalization;
using System.Net;
using System.Text;

namespace Vetra;

/// <summary>
/// Ana sayfadaki isteğe bağlı kutular. Hepsi baştan kapalıdır (ana sayfadaki "Özelleştir" ya da Ayarlar > Ana sayfa).
/// Burada yalnızca görüntüleri kurulur; basılan düğmeler <c>MainWindow.StartWidgets.cs</c>'e gider. Kullanıcının yazdığı her şey HTML'den arındırılır.
/// </summary>
public static class StartWidgets
{
    public const string Todo = "todo", Notes = "notes", Calendar = "calendar", WeatherBox = "weather", Countdown = "countdown", Focus = "focus", Closed = "closed", Reading = "reading";

    /// <summary>Hava durumu kutusunun geçici hâli: istek sürüyor mu, şehir mi yazılıyor, son hata ne?</summary>
    public sealed record WeatherState(bool Busy = false, bool Editing = false, string? Error = null);

    /// <summary>Odak süresi: bitiş anı doluysa sayaç çalışır. Bütün pencerelerde ortaktır, sekme kapanınca durmaz.</summary>
    public sealed record FocusState(DateTime? EndUtc = null, bool JustDone = false, int Minutes = 25);

    public sealed record Link(string Title, string Url);

    /// <summary>Kutuların o anki içeriği.</summary>
    public sealed record Content(IReadOnlyList<TodoItem> Todos, IReadOnlyList<NoteItem> Notes, WeatherReport? Weather, WeatherState WeatherState,
        IReadOnlyList<Link> Closed, IReadOnlyList<Link> Reading, FocusState Focus);

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
    private static string T(string text) => E(Loc.T(text));

    /// <summary>Açık kutuların tümü, kişinin sırasıyla; hiçbiri açık değilse boş. Gizli pencerede yalnızca takvim ve odak süresi gösterilir.</summary>
    public static string Section(Prefs prefs, bool isPrivate, Content content, DateTime nowUtc)
    {
        var all = new StringBuilder();
        foreach (var id in StartCustomize.BoxOrder(prefs))
        {
            var box = StartCustomize.Boxes.First(b => b.Id == id);
            if (!box.Get(prefs) || isPrivate && id is not (Calendar or Focus)) continue;
            var body = id switch
            {
                Todo => TodoBody(content.Todos),
                Notes => NotesBody(content.Notes),
                WeatherBox => WeatherBody(content.Weather, content.WeatherState, nowUtc),
                Countdown => CountdownBody(prefs, nowUtc),
                Focus => FocusBody(content.Focus),
                Closed => LinksBody(content.Closed, "closed-open", "Bu pencerede kapattığınız sekmeler burada durur."),
                Reading => LinksBody(content.Reading, "open", "Okuma listeniz boş.", "reading-all"),
                _ => "", // takvimi sayfa kendisi çizer
            };
            var small = id is Countdown or Focus; // ötekiler iki kat geniştir; boylar eşit olduğundan her sıralama düzgün durur
            all.Append($"""<section class="w{(small ? "" : " w2")}" id="w-{id}" data-box="{id}" aria-label="{T(box.Label)}"><h2>{T(box.Label)}</h2><button type="button" class="wx" data-cz="toggle" data-v="{id}">{T("Kaldır")}</button><div class="wb">{body}</div></section>""");
        }
        return all.Length == 0 ? "" : $"""<div class="ws bl-{(prefs.StartBoxLook is "solid" or "outline" or "clear" ? prefs.StartBoxLook : "glass")}">{all}</div>""";
    }

    /// <summary>Kutunun sağ üst köşesindeki yazılı düğmeler.</summary>
    private static string Actions(params string[] buttons) => $"""<div class="wa">{string.Concat(buttons)}</div>""";

    private static string Empty(string text) => $"""<p class="wz">{T(text)}</p>""";

    public static string LinksBody(IReadOnlyList<Link> links, string action, string empty, string? allAction = null)
    {
        if (links.Count == 0) return Empty(empty);
        var html = new StringBuilder(allAction is null ? "" : Actions(TextButton(allAction, "Hepsi")));
        html.Append("<ul>");
        foreach (var link in links.Take(4))
        {
            var host = Uri.TryCreate(link.Url, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.", StringComparison.Ordinal) ? u.Host[4..] : u.Host) : link.Url;
            var icon = SiteIcons.DataUri(link.Url) is { } image ? $"""<img src="{image}" alt="">""" : $"<i>{E(host.Length > 0 ? char.ToUpperInvariant(host[0]).ToString() : "?")}</i>";
            html.Append($"""<li><button type="button" class="rw" data-act="{action}" data-v="{E(link.Url)}">{icon}<span>{E(link.Title.Length > 0 ? link.Title : host)}</span>{(link.Title.Length > 0 ? $"<small>{E(host)}</small>" : "")}</button></li>""");
        }
        return html.Append("</ul>").ToString();
    }

    public static string CountdownBody(Prefs prefs, DateTime nowUtc)
    {
        if (!DateTime.TryParseExact(prefs.StartCountdownDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return $"""<form data-act="countdown" class="wcd"><input name="n" maxlength="40" autocomplete="off" placeholder="{T("Örnek: Tatil")}" aria-label="{T("Neyi bekliyorsunuz?")}"><input name="d" type="date" required aria-label="{T("Tarih")}"><button class="wt wp1">{T("Başlat")}</button></form>""";
        var days = (date - DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc).ToLocalTime().Date).Days;
        var culture = CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-GB" : "tr-TR");
        var name = prefs.StartCountdownName.Length > 0 ? prefs.StartCountdownName : date.ToString("d MMMM yyyy", culture);
        return $"""{Actions(TextButton("countdown-clear", "Değiştir"))}<div class="wc" title="{E(date.ToString("d MMMM yyyy, dddd", culture))}"><b>{(days == 0 ? T("Bugün") : Math.Abs(days).ToString(CultureInfo.InvariantCulture))}</b><span>{(days == 0 ? "" : T(days > 0 ? "gün kaldı" : "gün geçti"))}</span><strong>{E(name)}</strong></div>""";
    }

    public static string FocusBody(FocusState state)
    {
        if (state.EndUtc is { } end)
            return $"""{Actions(TextButton("focus-stop", "Durdur"))}<div class="wr"><svg viewBox="0 0 100 100"><circle cx="50" cy="50" r="45"/><circle cx="50" cy="50" r="45" id="fr" pathLength="100" stroke-dasharray="100"/></svg><b id="ft" data-end="{new DateTimeOffset(DateTime.SpecifyKind(end, DateTimeKind.Utc)).ToUnixTimeMilliseconds()}" data-total="{state.Minutes * 60}">&nbsp;</b></div>""";
        var choice = string.Concat(new[] { (25, "25 dakika çalış"), (50, "50 dakika çalış"), (5, "5 dakika mola") }
            .Select(c => $"""<button type="button" class="wo" data-act="focus-start" data-v="{c.Item1}">{T(c.Item2)}</button>"""));
        return $"""{(state.JustDone ? $"<p class=\"we\">{T("Süre doldu.")}</p>" : "")}<div class="wos">{choice}</div>""";
    }

    private static string TextButton(string action, string text, string value = "", bool enabled = true)
        => $"""<button type="button" class="wt" data-act="{action}" data-v="{E(value)}"{(enabled ? "" : " disabled")}>{T(text)}</button>""";

    public static string TodoBody(IReadOnlyList<TodoItem> items)
    {
        var done = items.Count(t => t.Done);
        var html = new StringBuilder();
        if (items.Count > 0) html.Append(Actions(done > 0 ? TextButton("todo-clear", "Bitenleri sil") : "", $"<span>{done} / {items.Count}</span>"));
        html.Append("<ul>");
        foreach (var item in items.OrderBy(t => t.Done))
            html.Append($"""<li><button type="button" class="rw td" role="checkbox" aria-checked="{(item.Done ? "true" : "false")}" data-act="todo-toggle" data-v="{E(item.Id)}" title="{E(item.Text)}"><i><svg viewBox="0 0 12 12"><path d="M2.5 6.3 5 8.7l4.6-5.2"/></svg></i><span>{E(item.Text)}</span></button></li>""");
        html.Append("</ul>");
        if (items.Count == 0) html.Append(Empty("Bugün ne yapacaksınız?"));
        html.Append($"""<form data-act="todo-add"><input maxlength="{TodoStore.MaxText}" autocomplete="off" placeholder="{T("Yazıp Enter'a basın")}" aria-label="{T("Yeni iş ekle")}"></form>""");
        return html.ToString();
    }

    public static string NotesBody(IReadOnlyList<NoteItem> notes)
    {
        var html = new StringBuilder(Actions(notes.Count > 4 ? TextButton("note-all", "Hepsi") : "", TextButton("note-new", "Yeni not")));
        if (notes.Count == 0) return html.Append(Empty("Henüz notunuz yok.")).ToString();
        html.Append("<ul>");
        foreach (var note in notes.Take(4))
        {
            var line = note.Body.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            if (line.Length > 80) line = line[..80];
            html.Append($"""<li><button type="button" class="rw nt" data-act="note-open" data-v="{E(note.Id)}"><span>{E(note.Title)}</span>{(line.Length > 0 ? $"<small>{E(line)}</small>" : "")}</button></li>""");
        }
        return html.Append("</ul>").ToString();
    }

    public static string WeatherBody(WeatherReport? report, WeatherState state, DateTime nowUtc)
    {
        var error = state.Error is { } e ? $"""<p class="we">{E(e)}</p>""" : "";
        if (report is null || state.Editing)
            return $"""
                {(report is null ? "" : Actions(TextButton("weather-cancel", "Vazgeç", enabled: !state.Busy)))}<form data-act="weather-city" class="wq"><input maxlength="80" autocomplete="off" placeholder="{T("Şehir ya da ilçe")}" aria-label="{T("Şehir ya da ilçe")}"{(state.Busy ? " disabled" : "")}><button class="wt wp1"{(state.Busy ? " disabled" : "")}>{T(state.Busy ? "Bakılıyor…" : "Göster")}</button></form>
                {error}<p>{T("Yazdığınız yer Open-Meteo adlı hizmete gönderilir. Yalnızca siz basınca bağlanılır.")}</p>
                """;

        var culture = CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-GB" : "tr-TR");
        static string Deg(double t) => Math.Round(t, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture).Replace("-0", "0") + "°";
        var html = new StringBuilder(Actions(TextButton("weather-edit", "Şehri değiştir", enabled: !state.Busy), TextButton("weather-refresh", state.Busy ? "Bakılıyor…" : "Yenile", enabled: !state.Busy)));
        // Bir günden eski bilgi "şu anki hava" diye gösterilmez.
        if (nowUtc - report.FetchedUtc > TimeSpan.FromHours(24) || report.FetchedUtc > nowUtc.AddMinutes(5))
            html.Append($"""<div class="wn"><div><strong>{E(report.Place)}</strong><span>{T("Bilgi eski. Yenile'ye basın.")}</span></div></div>""");
        else
        {
            var kind = Weather.Kind(report.Code);
            html.Append($"""<u class="sky {kind}"></u><div class="wn">{Icon(kind)}<b>{Deg(report.Temperature)}</b><div><strong>{E(report.Place)}</strong><span>{E(Weather.Describe(report.Code))}</span></div></div><div class="wd">""");
            var today = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc).ToLocalTime().Date;
            foreach (var day in report.Days.Where(d => d.Date.Date > today).Take(3))
                html.Append($"""<div title="{E(Weather.Describe(day.Code))}"><span>{E(day.Date.ToString("dddd", culture))}</span>{Icon(Weather.Kind(day.Code))}<b>{Deg(day.Max)}</b><small>{Deg(day.Min)}</small></div>""");
            html.Append("</div>");
        }
        html.Append(error);
        var when = UpdateTimes.Last(report.FetchedUtc, nowUtc) is { } last ? $"<span>{E(last)}</span>" : "";
        return html.Append($"""<small class="ws2">{when}<a href="#" data-act="open" data-v="{Weather.SourceUrl}">{T("Veri: Open-Meteo.com")}</a></small>""").ToString();
    }

    /// <summary>Hava simgesi: renkleri koyu ve açık zeminde de seçilir.</summary>
    private static string Icon(string kind)
    {
        const string sun = """<circle cx="24" cy="24" r="9" fill="#FFC145"/><g stroke="#FFC145" stroke-width="3.2" stroke-linecap="round"><path d="M24 5v4M24 39v4M5 24h4M39 24h4M10.6 10.6l2.8 2.8M34.6 34.6l2.8 2.8M37.4 10.6l-2.8 2.8M13.4 34.6l-2.8 2.8"/></g>""";
        const string cloud = """<path d="M14 36a8 8 0 0 1-.6-16A11 11 0 0 1 34.500 18.500 8.800 8.800 0 0 1 34 36z" fill="#B4C0D0"/>""";
        const string high = """<g transform="translate(0 -6)"><path d="M14 36a8 8 0 0 1-.6-16A11 11 0 0 1 34.500 18.500 8.800 8.800 0 0 1 34 36z" fill="#B4C0D0"/></g>""";
        var art = kind switch
        {
            "sun" => sun,
            "part" => $"""<g transform="translate(9 -5) scale(.8)">{sun}</g><g transform="translate(-1 4)">{cloud}</g>""",
            "rain" => high + """<g stroke="#4FA3F7" stroke-width="3.200" stroke-linecap="round"><path d="M16 35l-2 6M25 35l-2 6M34 35l-2 6"/></g>""",
            "snow" => high + """<g fill="#7CC4F5"><circle cx="15" cy="37" r="2.400"/><circle cx="24" cy="41" r="2.400"/><circle cx="33" cy="37" r="2.400"/></g>""",
            "storm" => high + """<path d="M26 29l-8 9h5l-2 7 8-10h-5z" fill="#FFC145"/>""",
            "fog" => high + """<g stroke="#B4C0D0" stroke-width="3" stroke-linecap="round"><path d="M12 36h24M16 42h16"/></g>""",
            _ => cloud,
        };
        return $"""<svg class="wi" viewBox="0 0 48 48" aria-hidden="true">{art}</svg>""";
    }

    // Bir birim 176 pikseldir; "w2" iki birim ve aradaki boşluk kadar geniştir. Üç geniş kutu 1126 piksele tam sığar.
    public const string Css = """
        body.hw main{height:calc(100% - 52px);padding-top:22px;padding-bottom:22px;gap:20px;overflow-y:auto;justify-content:safe center}
        body.sc main{mask-image:linear-gradient(#000 calc(100% - 22px),transparent)} /* yalnızca kaydırma varken: maske, kutuların arkasını bulanıklaştırmayı kapatır */
        main::-webkit-scrollbar,.w ul::-webkit-scrollbar,#czc::-webkit-scrollbar{width:8px} main::-webkit-scrollbar-thumb,.w ul::-webkit-scrollbar-thumb,#czc::-webkit-scrollbar-thumb{border:2px solid transparent;border-radius:4px;background:var(--dim) padding-box}
        body.hw footer{bottom:16px} body.hw .clock{margin-bottom:-6px} body.hw .hi{margin-bottom:0}
        body.hw .brand svg{width:42px;height:42px} body.hw .brand h1{font-size:36px}
        body.hw .grid{flex-direction:row;align-items:flex-start;justify-content:center;gap:4px} body.hw .tile{padding:8px 6px;gap:7px;width:96px}
        .ws{display:flex;flex-wrap:wrap;justify-content:center;gap:14px;width:100%;max-width:1126px;flex:none}
        .w{position:relative;isolation:isolate;overflow:hidden;width:176px;height:176px;padding:13px 15px 12px;border-radius:20px;background:var(--boxbg);backdrop-filter:blur(22px);display:flex;flex-direction:column;font-size:13.5px}
        .w2{width:366px} footer,.hi,.clock:not(.clk-neon),.brand h1,.lb{text-shadow:var(--textshade)}
        .bl-solid .w{background:var(--boxsolid);backdrop-filter:none}
        .bl-outline .w{background:color-mix(in srgb,var(--boxsolid) 34%,transparent);backdrop-filter:blur(6px);box-shadow:inset 0 0 0 1.5px var(--dim);text-shadow:var(--boxshade)}
        .bl-clear .w{--muted:var(--fg);background:none;backdrop-filter:none;text-shadow:var(--boxshade)} .bl-clear .sky,.bl-outline .sky{display:none}
        .bl-clear .wp1,.bl-outline .wp1,.bl-clear .wo:hover,.bl-outline .wo:hover,.bl-clear td b,.bl-outline td b{text-shadow:none}
        .w h2{margin:0 0 8px;font-size:12.5px;line-height:18px;font-weight:600;color:var(--muted);cursor:grab;user-select:none;flex:none;align-self:flex-start;position:relative;z-index:1}
        .wb{flex:1;min-height:0;display:flex;flex-direction:column} .wb>*{flex:none}
        .drag{opacity:.45;pointer-events:none} body.dg *{cursor:grabbing!important;user-select:none}
        .w button{font-family:inherit;color:inherit;background:none;border:0;cursor:pointer}
        .w button:focus-visible,.w a:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
        .w button:disabled{opacity:.55;cursor:default}
        .w p{margin:0 0 8px;color:var(--muted);font-size:12.5px;line-height:1.45} .w p.we{color:var(--fg);font-weight:600}
        .w p.wz{flex:1;display:flex;align-items:center;justify-content:center;text-align:center;margin:0;padding:0 24px}
        .wa,.wx{position:absolute;top:13px;right:15px;line-height:18px;font-size:12.5px}
        .wa{display:flex;gap:14px;color:var(--muted);font-variant-numeric:tabular-nums}
        .wt{padding:0;font-size:12.5px;font-weight:600;line-height:18px} .w button.wt{color:var(--accenttext)} .w button.wt:hover:not(:disabled){text-decoration:underline}
        .w button.wx{display:none;padding:0 10px;border-radius:9px;background:var(--fieldhover);font-weight:600} body.czo .wx{display:block!important} body.czo .wa{display:none}
        .w ul{list-style:none;margin:0 -8px;padding:0;overflow-y:auto;min-height:0;flex:0 1 auto}
        .rw{display:flex;align-items:center;gap:10px;width:100%;height:28px;padding:0 8px;border-radius:8px;text-align:left;font-size:13.5px}
        .rw:hover{background:var(--fieldhover)}
        .rw span{white-space:nowrap;overflow:hidden;text-overflow:ellipsis;flex:0 1 auto;min-width:0}
        .rw small{flex:1 1 0;min-width:0;color:var(--muted);font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .nt span{font-weight:500;max-width:62%}
        .rw img,.rw i{flex:none;width:18px;height:18px;border-radius:5px} .rw img{background:#fff;padding:1.5px}
        .rw i{background:var(--dim);color:var(--fg);font-style:normal;font-size:10.5px;font-weight:600;line-height:18px;text-align:center}
        .rw.td i{width:17px;height:17px;border-radius:50%;background:none;border:1.5px solid var(--dim);display:flex;align-items:center;justify-content:center}
        .td svg{width:11px;height:11px;fill:none;stroke:var(--onaccent);stroke-width:2;stroke-linecap:round;stroke-linejoin:round;opacity:0}
        .rw.td[aria-checked=true] i{background:var(--accent);border-color:var(--accent)} .td[aria-checked=true] svg{opacity:1}
        .td[aria-checked=true] span{text-decoration:line-through;color:var(--muted)}
        .w form{width:auto;position:static;margin-top:auto;padding-top:6px}
        .w input{height:32px;padding:0 13px;font-size:13px;background:var(--fieldhover);border:1px solid transparent;border-radius:10px;box-shadow:none;transition:none}
        .w input:hover{background:var(--fieldhover)} .w input:focus{background:var(--fieldhover);border-color:var(--accent)}
        .w button.wp1{height:32px;padding:0 14px;border-radius:10px;background:var(--accent);color:var(--onaccent)} .w button.wp1:hover:not(:disabled){text-decoration:none;filter:brightness(1.08)}
        .w form.wq{display:flex;gap:8px;margin:2px 0 12px;padding:0} .w form.wcd{display:flex;flex-direction:column;gap:7px;margin:0;padding:0} .wcd input[type=date]{padding:0 8px 0 13px}
        .wc{flex:1;display:flex;flex-direction:column;justify-content:center;align-items:center;text-align:center;margin-top:-4px}
        .wc b{font-size:50px;line-height:52px;font-weight:300;font-variant-numeric:tabular-nums} .wc span{color:var(--muted);font-size:12.5px}
        .wc strong{margin-top:8px;max-width:100%;font-weight:600;font-size:13px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
        .wr{position:relative;width:112px;height:112px;margin:2px auto 0} .wr svg{width:100%;height:100%;transform:rotate(-90deg)}
        .wr circle{fill:none;stroke:var(--fieldhover);stroke-width:6} .wr #fr{stroke:var(--accent);stroke-linecap:round;transition:stroke-dashoffset .5s linear}
        .wr b{position:absolute;inset:0;display:flex;align-items:center;justify-content:center;font-size:25px;font-weight:400;font-variant-numeric:tabular-nums}
        .wos{display:flex;flex-direction:column;gap:6px;margin-top:auto} .w p.we+.wos{gap:4px} .w p.we{margin:0 0 4px}
        .w button.wo{height:35px;border-radius:10px;background:var(--fieldhover);font-size:13px;font-weight:500} .w p.we+.wos .wo{height:28px} .w button.wo:hover{background:var(--accent);color:var(--onaccent)}
        .wn{display:flex;align-items:center;gap:10px;height:46px} .wn .wi{width:46px;height:46px;margin-left:-3px} .wn b{font-size:40px;line-height:44px;font-weight:300}
        .wn div{min-width:0;margin-left:6px} .wn strong,.wn span{display:block;white-space:nowrap;overflow:hidden;text-overflow:ellipsis} .wn strong{font-size:14px;font-weight:600} .wn span{color:var(--muted);font-size:12.5px}
        .wd{display:grid;grid-template-columns:repeat(3,1fr);gap:8px;margin-top:9px} .wd div{display:grid;grid-template-columns:22px auto 1fr;align-items:center;column-gap:5px}
        .wd span{grid-column:1/4;color:var(--muted);font-size:12px} .wd .wi{width:22px;height:22px} .wd b{font-weight:600;font-size:13px} .wd small{color:var(--muted);font-size:12px}
        .ws2{display:flex;justify-content:space-between;margin-top:auto;white-space:nowrap;color:var(--muted);font-size:11px;line-height:14px} .ws2 a{color:inherit}
        .sky{position:absolute;inset:0;z-index:-1;opacity:.34;background:linear-gradient(160deg,#6f8096,transparent 75%)} .sky.sun{background:linear-gradient(160deg,#2f86e8,transparent 75%)} .sky.part{background:linear-gradient(160deg,#4c86c6,transparent 75%)}
        .sky.rain,.sky.storm{background:linear-gradient(160deg,#35557f,transparent 80%)} .sky.snow{background:linear-gradient(160deg,#8db6d8,transparent 75%)}
        #w-calendar .wb{flex-direction:row;gap:14px;margin-top:-26px} .cd{align-self:flex-end;width:112px;pointer-events:none} .cd b{display:block;font-size:52px;line-height:54px;font-weight:300;font-variant-numeric:tabular-nums} .cd strong,.cd span{display:block;font-size:13.5px} .cd strong{font-weight:600} .cd span{color:var(--muted);font-size:12.5px}
        #w-calendar table{flex:none;width:200px;margin-left:auto;align-self:center;border-collapse:collapse;table-layout:fixed;text-align:center;font-size:12px;font-variant-numeric:tabular-nums}
        #w-calendar th{font-weight:500;color:var(--muted);font-size:10.5px;height:18px;padding:0} #w-calendar td{padding:0;height:var(--ch,22px)}
        #w-calendar td b{display:inline-block;width:21px;line-height:21px;border-radius:50%;background:var(--accent);color:var(--onaccent);font-weight:600} body.czo #w-calendar .wb{margin-top:0;--ch:18px} body.czo #w-calendar td b{width:18px;line-height:18px}
        """;

    /// <summary>
    /// Sayfadaki betik. Bir kez kurulan dinleyiciler basılanı tarayıcıya bildirir ve gelen yeni içeriği yerine koyar;
    /// <c>bindBoxes</c> ise içerik her yenilendiğinde takvimi çizip sayacı başlatır.
    /// </summary>
    public static string Script(string token) => """
          function send(act, v) { window.chrome.webview.postMessage('__T__|w|' + act + '|' + (v || '')); }
          function bindBoxes() {
            document.body.classList.toggle('hw', !!document.querySelector('.ws'));
            fits();
            var cal = document.querySelector('#w-calendar .wb');
            if (cal) {
              var lang = document.documentElement.lang || 'tr', now = new Date(), y = now.getFullYear(), m = now.getMonth(), h = '', i;
              for (i = 0; i < 7; i++) h += '<th>' + new Date(2024, 0, 1 + i).toLocaleDateString(lang, { weekday: 'short' }).slice(0, 3) + '</th>'; // 1 Ocak 2024 pazartesi
              h = '<div class="cd"><b>' + now.getDate() + '</b><strong>' + now.toLocaleDateString(lang, { weekday: 'long' }) + '</strong><span>' + now.toLocaleDateString(lang, { month: 'long', year: 'numeric' }) + '</span></div><table><tr>' + h + '</tr><tr>';
              var skip = (new Date(y, m, 1).getDay() + 6) % 7, days = new Date(y, m + 1, 0).getDate();
              for (i = 0; i < skip; i++) h += '<td></td>';
              for (i = 1; i <= days; i++) { if (i > 1 && (skip + i - 1) % 7 === 0) h += '</tr><tr>'; h += '<td>' + (i === now.getDate() ? '<b aria-current="date">' + i + '</b>' : i) + '</td>'; }
              cal.style.setProperty('--ch', skip + days > 35 ? '20px' : '23px'); // altı haftalık ay da sığsın
              cal.innerHTML = h + '</tr></table>';
            }
            tick();
          }
          function tick() {
            var ft = document.getElementById('ft');
            if (!ft) return;
            var left = Math.max(0, Math.ceil((+ft.getAttribute('data-end') - Date.now()) / 1000));
            var ring = document.getElementById('fr'); if (ring) ring.setAttribute('stroke-dashoffset', 100 - 100 * left / +ft.getAttribute('data-total'));
            ft.textContent = String(Math.floor(left / 60)).padStart(2, '0') + ':' + String(left % 60).padStart(2, '0');
          }
          setInterval(tick, 500);
          function fits() { var m = document.querySelector('main'); document.body.classList.toggle('sc', m.scrollHeight > m.clientHeight + 1); }
          addEventListener('resize', fits);
          document.addEventListener('click', function (e) {
            var b = e.target.closest ? e.target.closest('.w [data-act]:not(form)') : null;
            if (!b) return;
            e.preventDefault();
            if (b.disabled) return;
            if (b.getAttribute('data-act') === 'open') go(b.getAttribute('data-v')); else send(b.getAttribute('data-act'), b.getAttribute('data-v'));
          });
          document.addEventListener('submit', function (e) {
            var act = e.target.getAttribute('data-act'), i = act && e.target.querySelector('input'), d = act && e.target.querySelector('input[type=date]');
            if (!i) return;
            e.preventDefault();
            if (d) { if (d.value) send(act, d.value + '|' + i.value.trim()); }
            else if (i.value.trim()) send(act, i.value.trim());
          });
          window.chrome.webview.addEventListener('message', function (e) {
            var d = e.data, box = d && d.type === 'widget' && document.getElementById('w-' + d.id);
            if (!box) return;
            var body = box.querySelector('.wb'), typing = document.activeElement && body.contains(document.activeElement), input = body.querySelector('input'), text = input && d.keep ? input.value : '';
            var list = body.querySelector('ul'), top = list ? list.scrollTop : 0;
            body.innerHTML = d.html;
            input = body.querySelector('input');
            if (input && text) input.value = text;
            if (input && (typing || d.focus)) input.focus();
            list = body.querySelector('ul'); if (list) list.scrollTop = d.end ? list.scrollHeight : top;
            tick();
          });

          // Sürükleyip sıralama: kutular başlığından, kısayollar kendisinden tutulur. Bırakınca yeni sıra kaydedilir.
          var drag = null, dragged = false;
          document.addEventListener('pointerdown', function (e) {
            dragged = false;
            if (e.button !== 0 || !e.target.closest) return;
            var head = e.target.closest('.w h2'), el = head ? head.parentElement : e.target.closest('.tile[data-own]');
            if (el) drag = { el: el, kind: head ? '.w' : '.tile[data-own]', x: e.clientX, y: e.clientY, on: false };
          });
          document.addEventListener('pointermove', function (e) {
            if (!drag) return;
            if (!(e.buttons & 1)) { endDrag(); return; }
            if (!drag.on) {
              if (Math.abs(e.clientX - drag.x) + Math.abs(e.clientY - drag.y) < 7) return;
              drag.on = true; drag.el.classList.add('drag'); document.body.classList.add('dg');
            }
            var under = document.elementFromPoint(e.clientX, e.clientY), over = under && under.closest(drag.kind);
            if (!over || over === drag.el || over.parentElement !== drag.el.parentElement) return;
            if (drag.el.compareDocumentPosition(over) & Node.DOCUMENT_POSITION_FOLLOWING) over.after(drag.el); else over.before(drag.el);
          });
          function endDrag() {
            var d = drag; drag = null;
            if (!d || !d.on) return;
            dragged = true; setTimeout(function () { dragged = false; }, 0); // yalnızca bırakmanın kendi tıklaması yutulur
            d.el.classList.remove('drag'); document.body.classList.remove('dg');
            if (d.kind === '.w') cz('boxes', [].map.call(document.querySelectorAll('.w'), function (w) { return w.getAttribute('data-box'); }).join(','));
            else cz('tiles', JSON.stringify([].map.call(document.querySelectorAll('.tile[data-own]'), function (a) { return a.getAttribute('data-url'); })));
          }
          document.addEventListener('pointerup', endDrag);
          document.addEventListener('dragstart', function (e) { if (e.target.closest && e.target.closest('.tile')) e.preventDefault(); });
          document.addEventListener('click', function (e) { if (dragged) { dragged = false; e.preventDefault(); e.stopImmediatePropagation(); } }, true);
        """.Replace("__T__", token);
}
