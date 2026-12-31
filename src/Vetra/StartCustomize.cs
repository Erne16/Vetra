using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Ana sayfada "Özelleştir"e basınca sayfanın sağında açılan panel. Her seçim hemen sayfada görünür; ayarlar ekranına gitmek gerekmez.
/// Burada panelin görüntüsü ve seçimlerin ayarlara işlenmesi vardır (ağ ve pencere yok); sayfadan gelen değerler yalnızca bilinenlerse kabul edilir.
/// </summary>
public static class StartCustomize
{
    public sealed record Toggle(string Id, string Label, string Text, Func<Prefs, bool> Get, Action<Prefs, bool> Set);

    public static readonly Toggle[] Parts =
    {
        new("greeting", "Karşılama", "Saate göre “Günaydın” der, özel günleri kutlar.", p => p.StartShowGreeting, (p, v) => p.StartShowGreeting = v),
        new("clock", "Saat", "Sayfanın ortasında büyük bir saat.", p => p.StartShowClock, (p, v) => p.StartShowClock = v),
        new("logo", "Vetra logosu", "", p => p.StartShowLogo, (p, v) => p.StartShowLogo = v),
        new("search", "Arama kutusu", "", p => p.StartShowSearch, (p, v) => p.StartShowSearch = v),
        new("shortcuts", "Site kısayolları", "Eklediğiniz siteler ve “Site ekle” kutucuğu.", p => p.StartShowShortcuts, (p, v) => p.StartShowShortcuts = v),
        new("top", "En çok gezilen siteler", "Bu bilgisayardaki geçmişten bulunur. Gizli pencerede görünmez.", p => p.StartShowTopSites, (p, v) => p.StartShowTopSites = v),
        new("footer", "Alt yazı", "Gizlilik notu ve engellenen reklam sayısı.", p => p.StartShowFooter, (p, v) => p.StartShowFooter = v),
    };

    public static readonly Toggle[] Boxes =
    {
        new(StartWidgets.Todo, "Yapılacaklar", "İşaretleyip bitirdiğiniz kısa bir liste.", p => p.StartShowTodo, (p, v) => p.StartShowTodo = v),
        new(StartWidgets.Notes, "Notlarım", "Hızlı notlarınızın sonuncuları.", p => p.StartShowNotes, (p, v) => p.StartShowNotes = v),
        new(StartWidgets.Calendar, "Takvim", "Bugün ve bu ayın günleri.", p => p.StartShowCalendar, (p, v) => p.StartShowCalendar = v),
        new(StartWidgets.WeatherBox, "Hava durumu", "Yalnızca siz basınca yenilenir. Şehriniz Open-Meteo'ya gider.", p => p.StartShowWeather, (p, v) => p.StartShowWeather = v),
        new(StartWidgets.Countdown, "Geri sayım", "Seçtiğiniz güne kaç gün kaldığı.", p => p.StartShowCountdown, (p, v) => p.StartShowCountdown = v),
        new(StartWidgets.Focus, "Odak süresi", "Seçtiğiniz süre bitince haber verir.", p => p.StartShowFocus, (p, v) => p.StartShowFocus = v),
        new(StartWidgets.Closed, "Son kapatılanlar", "Kapattığınız sekmeyi geri açın.", p => p.StartShowClosed, (p, v) => p.StartShowClosed = v),
        new(StartWidgets.Reading, "Okuma listesi", "Sonra okumak için ayırdıklarınız.", p => p.StartShowReading, (p, v) => p.StartShowReading = v),
    };

    /// <summary>Tek dokunuşluk düzenler: listede olan açılır, gerisi kapanır. Arka plana dokunulmaz.</summary>
    public static readonly (string Id, string Label, string Text, string[] On)[] Presets =
    {
        ("plain", "Sade", "Yalnızca arama", new[] { "logo", "search" }),
        ("daily", "Günlük", "Günün özeti", new[] { "greeting", "clock", "search", "shortcuts", "top", StartWidgets.Todo, StartWidgets.Calendar, StartWidgets.WeatherBox }),
        ("focus", "Odak", "İş ve süre", new[] { "greeting", "clock", "search", StartWidgets.Focus, StartWidgets.Todo }),
    };

    private static IEnumerable<Toggle> All => Parts.Concat(Boxes);

    /// <summary>"Geri al" için: düzen uygulanmadan önce açık olanlar.</summary>
    public static string[] Snapshot(Prefs prefs) => All.Where(t => t.Get(prefs)).Select(t => t.Id).ToArray();

    public static void Restore(Prefs prefs, IReadOnlyCollection<string> on)
    {
        foreach (var toggle in All) toggle.Set(prefs, on.Contains(toggle.Id));
    }

    // ------------------------------------------------------------------ "Yeni" etiketleri

    /// <summary>Son eklenenler. Kullanılınca ya da ilk görüldükten bir hafta sonra etiketi kalkar. Yeni bir grup eklenirken <see cref="NewBatch"/> artırılır.</summary>
    private static readonly string[] NewIds = { "mine", "autoaccent", "accent", "clockstyle", "shape", "labels", "look", "boxes" };
    private const string NewBatch = "*1";
    private static readonly TimeSpan NewFor = TimeSpan.FromDays(7);

    public static bool IsNew(Prefs prefs, string id, DateTime nowUtc)
        => NewIds.Contains(id) && !prefs.StartNewSeen.ContainsKey(NewBatch) && (!prefs.StartNewSeen.TryGetValue(id, out var seen) || nowUtc - seen < NewFor);

    /// <summary>İlk kez kurana hiçbiri "Yeni" diye gösterilmez.</summary>
    public static void HideNew(Prefs prefs) => prefs.StartNewSeen[NewBatch] = DateTime.UtcNow;

    /// <summary>Panel açıldı: bir haftalık süre başlar.</summary>
    public static void MarkShown(Prefs prefs, DateTime nowUtc) { foreach (var id in NewIds) prefs.StartNewSeen.TryAdd(id, nowUtc); }

    /// <summary>"Özelleştir" düğmesindeki etiket: içeride henüz hiç görülmemiş bir yenilik varsa.</summary>
    public static string ButtonBadge(Prefs prefs) => !prefs.StartNewSeen.ContainsKey(NewBatch) && NewIds.Any(id => !prefs.StartNewSeen.ContainsKey(id)) ? Badge : "";

    private static string Badge => $"""<em class="new">{T("Yeni")}</em>""";

    // ------------------------------------------------------------------ Benim düzenim

    public static StartLayout Capture(Prefs p) => new()
    {
        On = Snapshot(p).ToList(), Background = p.StartBackground, Wallpaper = p.StartWallpaper, Daily = p.StartWallpaperDaily, AutoAccent = p.StartAutoAccent,
        BoxLook = p.StartBoxLook, TileShape = p.StartTileShape, TileLabels = p.StartTileLabels, ClockStyle = p.StartClockStyle, Size = p.StartSize, BoxOrder = p.StartBoxOrder.ToList(),
    };

    /// <summary>Sayfa şu an tam olarak saklanan hâlinde mi?</summary>
    public static bool IsMine(Prefs p) => p.StartMine is not null && JsonSerializer.Serialize(p.StartMine) == JsonSerializer.Serialize(Capture(p));

    public static void Use(Prefs p, StartLayout l)
    {
        Restore(p, l.On);
        (p.StartBackground, p.StartWallpaper, p.StartWallpaperDaily, p.StartAutoAccent) = (l.Background, l.Wallpaper, l.Daily, l.AutoAccent);
        (p.StartBoxLook, p.StartTileShape, p.StartTileLabels, p.StartClockStyle, p.StartSize) = (l.BoxLook, l.TileShape, l.TileLabels, l.ClockStyle, l.Size);
        p.StartBoxOrder = l.BoxOrder.ToList();
    }

    public static readonly (string Id, string Label)[] Looks = { ("glass", "Buzlu cam"), ("solid", "Düz"), ("outline", "Çerçeve"), ("clear", "Saydam") };
    public static readonly (string Id, string Label)[] Sizes = { ("s", "Küçük"), ("m", "Orta"), ("l", "Büyük") };
    public static readonly (string Id, string Label)[] Shapes = { ("soft", "Yumuşak"), ("round", "Yuvarlak"), ("square", "Köşeli") };

    /// <summary>Paneldeki bir seçimi ayarlara işler. Tanınmayan işlem ya da değerde hiçbir şey değişmez ve false döner.</summary>
    public static bool Apply(Prefs prefs, string action, string value)
    {
        if (!Change(prefs, action, value)) return false;
        var used = action switch { "mine-save" => "mine", "clock" => "clockstyle", "toggle" when Boxes.Any(b => b.Id == value) => "boxes", _ => action };
        if (NewIds.Contains(used)) prefs.StartNewSeen[used] = DateTime.MinValue; // kullanıldı: artık yeni değil
        return true;
    }

    private static bool Change(Prefs prefs, string action, string value)
    {
        switch (action)
        {
            case "mine-save": prefs.StartMine = Capture(prefs); return true;
            case "mine":
                if (prefs.StartMine is not { } mine) return false;
                Use(prefs, mine);
                return true;
            case "autoaccent": prefs.StartAutoAccent = !prefs.StartAutoAccent; return true;
            case "accent":
                if (!ThemeManager.Accents.Any(a => a.Hex == value)) return false;
                (prefs.AccentColor, prefs.StartAutoAccent) = (value, false);
                return true;
            case "clock":
                if (!StartPage.ClockStyles.Any(s => s.Id == value)) return false;
                (prefs.StartClockStyle, prefs.StartShowClock) = (value, true);
                return true;
            case "look":
                if (!Looks.Any(l => l.Id == value)) return false;
                prefs.StartBoxLook = value;
                return true;
            case "shape":
                if (!Shapes.Any(s => s.Id == value)) return false;
                prefs.StartTileShape = value;
                return true;
            case "labels": prefs.StartTileLabels = !prefs.StartTileLabels; return true;
            case "toggle":
                if (All.FirstOrDefault(t => t.Id == value) is not { } toggle) return false;
                toggle.Set(prefs, !toggle.Get(prefs));
                return true;
            case "preset":
                if (Presets.FirstOrDefault(p => p.Id == value) is not { On: { } on }) return false;
                Restore(prefs, on);
                return true;
            case "size":
                if (value is not ("s" or "m" or "l")) return false;
                prefs.StartSize = value;
                return true;
            case "name":
                var name = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                prefs.StartName = name.Length > 30 ? name[..30] : name;
                return true;
            case "daily":
                prefs.StartWallpaperDaily = !(prefs.StartBackground == "wallpaper" && prefs.StartWallpaperDaily);
                if (prefs.StartWallpaperDaily) prefs.StartBackground = "wallpaper";
                return true;
            case "bg":
                if (value is "gradient" or "image") { prefs.StartBackground = value; return true; }
                if (!StartPage.BuiltinWallpapers.Any(w => w.Id == value)) return false;
                (prefs.StartBackground, prefs.StartWallpaper, prefs.StartWallpaperDaily) = ("wallpaper", value, false);
                return true;
            case "boxes":
                var order = value.Split(',').Where(id => Boxes.Any(b => b.Id == id)).Distinct().ToList();
                if (order.Count == 0) return false;
                order.AddRange(BoxOrder(prefs).Where(id => !order.Contains(id))); // kapalı kutuların yeri de korunur
                prefs.StartBoxOrder = order;
                return true;
            case "tiles":
                try
                {
                    var urls = JsonSerializer.Deserialize<string[]>(value) ?? Array.Empty<string>();
                    // Yalnızca sıra değişir: sayfadan gelen adresle kısayol eklenemez ya da silinemez.
                    prefs.StartShortcuts = prefs.StartShortcuts.OrderBy(s => { var i = Array.IndexOf(urls, s.Url); return i < 0 ? int.MaxValue : i; }).ToList();
                    return true;
                }
                catch (JsonException) { return false; }
            case "countdown":
                var sep = value.IndexOf('|');
                if (sep < 0) return false;
                if (value.Length == 1) { prefs.StartCountdownName = prefs.StartCountdownDate = ""; return true; }
                if (!DateTime.TryParseExact(value[..sep], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
                var what = value[(sep + 1)..].Trim();
                prefs.StartCountdownDate = value[..sep];
                prefs.StartCountdownName = what.Length > 40 ? what[..40] : what;
                return true;
            default: return false;
        }
    }

    public static List<string> BoxOrder(Prefs prefs)
        => prefs.StartBoxOrder.Where(id => Boxes.Any(b => b.Id == id)).Concat(Boxes.Select(b => b.Id)).Distinct().ToList();

    // ------------------------------------------------------------------ Görüntü

    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
    private static string T(string text) => E(Loc.T(text));

    private static readonly Dictionary<string, string> Thumbs = new();

    /// <summary>Hazır manzaranın küçük resmi (data adresi).</summary>
    private static string Thumb(string id)
    {
        lock (Thumbs)
        {
            if (Thumbs.TryGetValue(id, out var known)) return known;
            try
            {
                using var input = new System.IO.MemoryStream(StartPage.BuiltinWallpaperBytes(id)!);
                var small = new System.Windows.Media.Imaging.BitmapImage();
                small.BeginInit();
                small.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                small.DecodePixelWidth = 180;
                small.StreamSource = input;
                small.EndInit();
                var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 78 };
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(small));
                using var output = new System.IO.MemoryStream();
                encoder.Save(output);
                return Thumbs[id] = "data:image/jpeg;base64," + Convert.ToBase64String(output.ToArray());
            }
            catch { return ""; }
        }
    }

    /// <summary>Panelin üç sekmesi; içerik her seçimde yenilenir, sekmeler yerinde kalır.</summary>
    public static string Tabs() => $"""<nav id="czn" role="tablist">{string.Concat(new[] { "Düzen", "Görünüm", "Kutular" }.Select(t => $"""<button type="button" role="tab">{T(t)}</button>"""))}</nav>""";

    /// <param name="canUndo">Düzen seçildi; "Geri al" görünsün.</param>
    public static string Panel(Prefs prefs, bool canUndo, bool hasPhoto, DateTime nowUtc)
    {
        var html = new StringBuilder();
        string New(string? id) => id is not null && IsNew(prefs, id, nowUtc) ? Badge : "";
        void Head(string text, string? id = null) => html.Append($"<h3>{T(text)}{New(id)}</h3>");
        string Switch(string label, bool on, string action, string value = "", string? id = null)
            => $"""<button type="button" role="switch" aria-checked="{(on ? "true" : "false")}" data-cz="{action}" data-v="{value}"><span>{T(label)}{New(id)}</span><i></i></button>""";
        void Switches(params string[] rows) => html.Append($"<div class=\"czl\">{string.Concat(rows)}</div>");
        void Choices(string action, IEnumerable<(string Id, string Label)> all, string chosen, string style = "czs")
        {
            html.Append($"<div class=\"{style}\">");
            foreach (var (id, label) in all) html.Append($"""<button type="button" aria-pressed="{(id == chosen ? "true" : "false")}" data-cz="{action}" data-v="{id}">{T(label)}</button>""");
            html.Append("</div>");
        }

        // ---- Düzen
        html.Append("<section data-tab=\"0\">");
        Head("Hazır düzenler");
        var now = Snapshot(prefs).ToHashSet();
        html.Append("<div class=\"czp\">");
        foreach (var p in Presets)
            html.Append($"""<button type="button" aria-pressed="{(now.SetEquals(p.On) ? "true" : "false")}" data-cz="preset" data-v="{p.Id}"><b>{T(p.Label)}</b><small>{T(p.Text)}</small></button>""");
        html.Append("</div>");
        if (canUndo) html.Append($"""<button type="button" class="czt" data-cz="undo">{T("Önceki düzene dön")}</button>""");
        Head("Benim düzenim", "mine");
        var saved = prefs.StartMine is not null;
        var same = IsMine(prefs);
        if (saved) html.Append($"""<div class="czp one"><button type="button" aria-pressed="{(same ? "true" : "false")}" data-cz="mine"><b>{T("Benim düzenim")}</b><small>{T(same ? "Şu an bunu kullanıyorsunuz" : "Sakladığınız hâle geçin")}</small></button></div>""");
        else html.Append($"<p>{T("Sayfayı beğendiğiniz hâle getirip saklayın, sonra tek dokunuşla dönün.")}</p>");
        if (!same) html.Append($"""<button type="button" class="czt" data-cz="mine-save">{T(saved ? "Şimdiki hâli onun yerine sakla" : "Şimdiki hâli sakla")}</button>""");
        Head("Sayfada görünsün");
        Switches(Parts.Select(t => Switch(t.Label, t.Get(prefs), "toggle", t.Id)).ToArray());
        if (prefs.StartShowGreeting)
            html.Append($"""<label class="czn">{T("Size nasıl seslenelim?")}<input data-cz="name" maxlength="30" autocomplete="off" spellcheck="false" placeholder="{T("Adınız (isteğe bağlı)")}" value="{E(prefs.StartName)}"></label>""");
        Head("Boyut");
        Choices("size", Sizes, prefs.StartSize);
        html.Append($"""<button type="button" class="czt" data-cz="all">{T("Bütün ayarlar")}</button></section>""");

        // ---- Görünüm
        html.Append("<section data-tab=\"1\">");
        Head("Arka plan");
        var photo = prefs.StartBackground == "wallpaper" && !prefs.StartWallpaperDaily ? prefs.StartWallpaper : prefs.StartBackground;
        html.Append("<div class=\"czb\">");
        void Swatch(string id, string label, string style, bool on) => html.Append($"""<button type="button" aria-pressed="{(on ? "true" : "false")}" aria-label="{T(label)}" title="{T(label)}" data-cz="bg" data-v="{id}" style="{style}"></button>""");
        Swatch("gradient", "Temanın rengi", "background:var(--czfield)", prefs.StartBackground is "gradient" or "solid");
        foreach (var (id, label) in StartPage.BuiltinWallpapers) Swatch(id, label, $"background-image:url({Thumb(id)})", photo == id);
        html.Append("</div>");
        var hasImage = prefs.StartBackground is "wallpaper" or "image";
        Switches(Switch("Her gün başka bir manzara", prefs.StartBackground == "wallpaper" && prefs.StartWallpaperDaily, "daily"),
            hasImage ? Switch("Rengi fotoğraftan al", prefs.StartAutoAccent, "autoaccent", id: "autoaccent") : "");
        html.Append($"""<button type="button" class="czt" data-cz="photo">{T(hasPhoto && prefs.StartBackground != "image" ? "Kendi fotoğrafımı kullan" : "Fotoğraf seç…")}</button>""");
        Head("Vetra'nın rengi", "accent");
        html.Append("<div class=\"czr\">");
        foreach (var (label, hex) in ThemeManager.Accents)
            html.Append($"""<button type="button" aria-pressed="{(!(prefs.StartAutoAccent && hasImage) && hex.Equals(prefs.AccentColor, StringComparison.OrdinalIgnoreCase) ? "true" : "false")}" aria-label="{T(label)}" title="{T(label)}" data-cz="accent" data-v="{hex}"><i style="background:{hex}"></i></button>""");
        html.Append($"</div><p>{T("Bu renk Vetra'nın her yerinde kullanılır.")}</p>");
        Head("Saat", "clockstyle");
        html.Append("<div class=\"czk\">");
        foreach (var (id, label) in StartPage.ClockStyles)
        {
            var sample = id switch
            {
                "analog" => """<svg viewBox="-50 -50 100 100"><circle r="44" fill="none" stroke="currentColor" stroke-width="5" opacity=".4"/><path d="M0 0-15-15M0 0 24-14" stroke="currentColor" stroke-width="7" stroke-linecap="round"/></svg>""",
                "date" => $"10:24<small>{T("Salı")}</small>",
                _ => "10:24",
            };
            html.Append($"""<button type="button" aria-pressed="{(prefs.StartShowClock && prefs.StartClockStyle == id ? "true" : "false")}" aria-label="{T(label)}" title="{T(label)}" data-cz="clock" data-v="{id}"><span class="k-{id}">{sample}</span></button>""");
        }
        html.Append("</div>");
        Head("Kısayollar", "shape");
        Choices("shape", Shapes, prefs.StartTileShape);
        html.Append("<div style=\"height:8px\"></div>");
        Switches(Switch("Adları görünsün", prefs.StartTileLabels, "labels", id: "labels"));
        html.Append("</section>");

        // ---- Kutular
        html.Append("<section data-tab=\"2\">");
        Head("Görünecek kutular", "boxes");
        Switches(Boxes.Select(t => Switch(t.Label, t.Get(prefs), "toggle", t.Id)).ToArray());
        html.Append($"<p>{T("Kutuları başlığından, kısayolları üstünden tutup sürükleyerek sıralayabilirsiniz.")}</p>");
        Head("Kutuların görünümü", "look");
        Choices("look", Looks, prefs.StartBoxLook, "czs two");
        if (!Boxes.Any(x => x.Get(prefs))) html.Append($"<p>{T("Sonucu görmek için yukarıdan bir kutu açın.")}</p>");
        return html.Append("</section>").ToString();
    }

    /// <summary>Panel, sayfanın arka planından bağımsız olarak temanın renklerini kullanır: fotoğrafın üstünde de okunur.</summary>
    public static string Css(Prefs prefs)
    {
        var p = ThemeManager.PaletteFor(prefs.ThemeName);
        return $"#cz{{--czbg:{p.Toolbar};--czfg:{p.Fg};--czmuted:{p.FgMuted};--czfield:{p.Field};--czline:{p.Border};--czhover:{p.Hover};color-scheme:{(p.Light ? "light" : "dark")}}}\n" + PanelCss;
    }

    private const string PanelCss = """
        #cz{position:fixed;top:0;right:0;bottom:0;width:340px;z-index:20;display:none;flex-direction:column;background:var(--czbg);color:var(--czfg);border-left:1px solid var(--czline);font-size:14px}
        body.czo #cz{display:flex} body.czo #cust{display:none}
        @media(min-width:900px){body.czo main{margin-right:340px} body.czo footer{right:340px}}
        #cz header{display:flex;align-items:center;justify-content:space-between;padding:18px 20px 10px}
        #cz h2{margin:0;font-size:20px;font-weight:600}
        #czc{flex:1;overflow-y:auto;padding:0 20px 24px} #czc section>h3:first-child{margin-top:14px}
        #czn{display:grid;grid-template-columns:repeat(3,1fr);gap:4px;margin:4px 20px 6px;padding:4px;border-radius:12px;background:var(--czfield)}
        #cz #czn button{position:relative;padding:7px 0;border-radius:9px;font-size:13.5px;color:var(--czmuted)} #cz #czn button:hover{color:var(--czfg)}
        #cz #czn [aria-selected=true]{background:var(--czbg);color:var(--czfg);font-weight:600} #czn .has::after{content:"";position:absolute;top:7px;right:10px;width:6px;height:6px;border-radius:50%;background:var(--accent)}
        .new{display:inline-block;margin-left:8px;padding:0 7px;border-radius:8px;background:var(--accent);color:var(--onaccent);font-style:normal;font-size:11px;line-height:16px;font-weight:600;vertical-align:1px} #cust .new{margin-left:2px}
        .czp.one{grid-template-columns:1fr} .czs.two{grid-template-columns:1fr 1fr}
        .czr{display:grid;grid-template-columns:repeat(6,1fr);gap:6px} #cz .czr button{padding:5px;border-radius:12px;border:2px solid transparent;display:flex;justify-content:center} .czr i{width:28px;height:28px;border-radius:50%} #cz .czr button:hover{background:var(--czhover)}
        .czk{display:grid;grid-template-columns:repeat(3,1fr);gap:8px} #cz .czk button{height:56px;border-radius:10px;background:var(--czfield);border:1.5px solid transparent;display:flex;align-items:center;justify-content:center} #cz .czk button:hover{background:var(--czhover)}
        .czk span{font-size:21px;font-weight:200;line-height:1;text-align:center} .czk svg{width:34px;height:34px;display:block} .czk small{display:block;margin-top:4px;font-size:11px;font-weight:400;color:var(--czmuted)}
        .czk .k-bold{font-weight:700} .czk .k-mono{font-family:Consolas,monospace;font-weight:400;font-size:18px} .czk .k-neon{color:var(--accent);text-shadow:0 0 9px var(--accent);font-weight:300}
        #cz h3{margin:22px 0 8px;font-size:12.5px;font-weight:500;color:var(--czmuted)}
        #cz p{margin:10px 2px 0;font-size:12.5px;line-height:1.45;color:var(--czmuted)}
        #cz button{font:inherit;color:inherit;background:none;border:0;cursor:pointer}
        #cz button:focus-visible,#cz input:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
        #cz .czd{padding:7px 18px;border-radius:999px;background:var(--accent);color:var(--onaccent);font-weight:600;font-size:13.5px}
        .czp{display:grid;grid-template-columns:repeat(3,1fr);gap:8px}
        #cz .czp button{padding:12px 8px;border-radius:12px;background:var(--czfield);border:1.5px solid transparent;text-align:center}
        .czp b{display:block;font-weight:600} .czp small{display:block;margin-top:2px;font-size:11.5px;color:var(--czmuted)}
        #cz .czp button:hover,#cz .czs button:hover{background:var(--czhover)}
        #cz [aria-pressed=true]{border-color:var(--accent)!important}
        .czb{display:grid;grid-template-columns:repeat(3,1fr);gap:8px;margin-bottom:8px}
        #cz .czb button{height:56px;border-radius:10px;background-size:cover;background-position:center;background-origin:border-box;border:2px solid transparent;box-shadow:inset 0 0 0 1px var(--czline)}
        .czl{border-radius:12px;background:var(--czfield);overflow:hidden}
        #cz .czl button{display:flex;align-items:center;justify-content:space-between;width:100%;padding:10px 14px;text-align:left}
        #cz .czl button:hover{background:var(--czhover)}
        #cz .czl button+button{border-top:1px solid var(--czline)}
        .czl i{flex:none;width:36px;height:20px;border-radius:10px;background:var(--czline);position:relative;transition:background .15s}
        .czl i::after{content:"";position:absolute;left:3px;top:3px;width:14px;height:14px;border-radius:50%;background:var(--czmuted);transition:transform .15s}
        .czl [aria-checked=true] i{background:var(--accent)} .czl [aria-checked=true] i::after{transform:translateX(16px);background:var(--onaccent)}
        .czn{display:block;margin-top:12px;font-size:12.5px;color:var(--czmuted)}
        #cz input{display:block;width:100%;margin-top:6px;padding:9px 12px;font:inherit;font-size:14px;color:var(--czfg);background:var(--czfield);border:1px solid var(--czline);border-radius:10px;box-shadow:none}
        .czs{display:grid;grid-template-columns:repeat(3,1fr);gap:8px}
        #cz .czs button{padding:9px 0;border-radius:10px;background:var(--czfield);border:1.5px solid transparent}
        #cz .czt{display:block;margin-top:12px;padding:2px;color:var(--czaccent);font-weight:600;font-size:13.5px}
        #cz .czt:hover{text-decoration:underline}
        """;
}
