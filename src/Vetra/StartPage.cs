using System.Net;
using System.Text;

namespace Vetra;

/// <summary>Yeni sekmede gösterilen yerel başlangıç sayfası. Hiçbir dış kaynak (yazı tipi, görsel, betik) yüklemez.</summary>
public static class StartPage
{
    /// <summary>
    /// Arama kutusu ve kısayol kutucukları, tarayıcıya sekmeye özel anahtarla "search|..." mesajı gönderir;
    /// tarayıcı seçili arama motoruna ya da adrese yönlendirir.
    /// </summary>
    /// <param name="topSites">En çok gezilen siteler (yalnızca yerel geçmişten); gizli pencerede boş verilir.</param>
    public static string BackgroundImagePath => System.IO.Path.Combine(AppData.Folder, "startbg.jpg");

    public static readonly (string Id, string Label)[] ClockStyles =
    {
        ("thin", "İnce"), ("bold", "Kalın"), ("mono", "Daktilo"), ("neon", "Parlak"), ("date", "Saat ve tarih"), ("analog", "Kollu"),
    };

    public static readonly (string Id, string Label)[] BuiltinWallpapers =
    {
        ("alpine-dusk", "Alpler Akşamüstü"),
        ("cyber-tokyo", "Neon Şehir"),
        ("forest-mist", "Sisli Orman"),
        ("aurora-alaska", "Kuzey Işıkları"),
        ("deep-cosmos", "Derin Uzay"),
        ("milky-canyon", "Samanyolu Gecesi"),
        ("ocean-sunset", "Okyanus Günbatımı"),
        ("desert-dunes", "Çöl Günbatımı"),
    };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _wpBytesCache = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _wpUriCache = new(StringComparer.Ordinal);

    public static byte[]? BuiltinWallpaperBytes(string? id)
    {
        var key = !string.IsNullOrWhiteSpace(id) && BuiltinWallpapers.Any(w => w.Id == id)
            ? id!
            : BuiltinWallpapers[0].Id;
        if (_wpBytesCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var s = typeof(StartPage).Assembly.GetManifestResourceStream($"Wallpapers.{key}.jpg");
            if (s is null) return null;
            using var ms = new System.IO.MemoryStream();
            s.CopyTo(ms);
            var bytes = ms.ToArray();
            _wpBytesCache[key] = bytes;
            return bytes;
        }
        catch { return null; }
    }

    private static string? BuiltinWallpaperDataUri(string? id)
    {
        var key = !string.IsNullOrWhiteSpace(id) && BuiltinWallpapers.Any(w => w.Id == id)
            ? id!
            : BuiltinWallpapers[0].Id;
        if (_wpUriCache.TryGetValue(key, out var cached)) return cached;
        if (BuiltinWallpaperBytes(key) is not { } bytes) return null;
        var uri = "data:image/jpeg;base64," + Convert.ToBase64String(bytes);
        _wpUriCache[key] = uri;
        return uri;
    }

    private static string? _bgCache;
    private static DateTime _bgStamp;

    /// <summary>Seçilen arka plan fotoğrafı data adresi olarak (yerel dosyadan; bellekte önbelleğe alınır).</summary>
    private static string? BackgroundDataUri()
    {
        try
        {
            var path = BackgroundImagePath;
            if (!System.IO.File.Exists(path)) return null;
            var stamp = System.IO.File.GetLastWriteTimeUtc(path);
            if (_bgCache is null || stamp != _bgStamp)
            {
                _bgCache = "data:image/jpeg;base64," + Convert.ToBase64String(System.IO.File.ReadAllBytes(path));
                _bgStamp = stamp;
            }
            return _bgCache;
        }
        catch { return null; }
    }

    private static string HueOf(string title)
    {
        // string.GetHashCode süreç başına rastgele; renkler her açılışta değişmesin diye kendi özetimizi kullanırız.
        var hash = 17;
        foreach (var ch in title) hash = unchecked(hash * 31 + ch);
        return ((int)((uint)hash % 360)).ToString();
    }

    /// <summary>Hazır manzaralardan bugünkü: "her gün başka" açıksa takvim gününe göre sırayla değişir.</summary>
    public static string WallpaperFor(Prefs prefs, DateTime today)
        => prefs.StartWallpaperDaily ? BuiltinWallpapers[(int)(today.Date.Ticks / TimeSpan.TicksPerDay % BuiltinWallpapers.Length)].Id : prefs.StartWallpaper;

    /// <summary>Sayfadaki fotoğrafı belirleyen her şey; aynıysa fotoğraf yeniden gönderilmez.</summary>
    public static string PhotoKey(Prefs prefs)
        => $"{prefs.StartBackground}|{(prefs.StartBackground == "wallpaper" ? WallpaperFor(prefs, DateTime.Now) : prefs.StartBackground == "image" && System.IO.File.Exists(BackgroundImagePath) ? System.IO.File.GetLastWriteTimeUtc(BackgroundImagePath).Ticks.ToString() : "")}|{prefs.StartBgDim}|{prefs.StartBgBlur}";

    private static (string Key, System.Windows.Media.Color? Color) _accentCache;

    /// <summary>Arka plandaki fotoğrafın rengi; fotoğraf yoksa ya da renksizse null. Fotoğraf değişmedikçe yeniden hesaplanmaz.</summary>
    public static System.Windows.Media.Color? PhotoAccent(Prefs prefs)
    {
        if (prefs.StartBackground is not ("wallpaper" or "image")) return null;
        var key = PhotoKey(prefs);
        if (_accentCache.Key == key) return _accentCache.Color;
        byte[]? bytes = null;
        try { bytes = prefs.StartBackground == "wallpaper" ? BuiltinWallpaperBytes(WallpaperFor(prefs, DateTime.Now)) : System.IO.File.Exists(BackgroundImagePath) ? System.IO.File.ReadAllBytes(BackgroundImagePath) : null; } catch { }
        _accentCache = (key, bytes is null ? null : ThemeManager.DominantAccent(bytes));
        return _accentCache.Color;
    }

    /// <param name="widgets">Kutuların HTML'i (<see cref="StartWidgets.Section"/>).</param>
    /// <param name="knownPhoto">Açık sayfadaki fotoğrafın <see cref="PhotoKey"/>'i; aynıysa fotoğraf HTML'e konmaz (sayfa eskisini kullanır).</param>
    public static string Build(string token, string engineName, IReadOnlyList<(string Title, string Url)> topSites, int blockedThisSession, Prefs prefs, string widgets = "", bool isPrivate = false, string? knownPhoto = null)
    {
        var name = WebUtility.HtmlEncode(engineName);

        // Kutucuklar: önce kullanıcının eklediği kısayollar, sonra (açıksa) en çok gezilen siteler.
        var entries = new List<(string Title, string Url)>();
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // kişinin kendi kısayolları: sürüklenip sıralanabilir
        if (prefs.StartShowShortcuts)
            foreach (var shortcut in prefs.StartShortcuts)
                if (!string.IsNullOrWhiteSpace(shortcut.Url) && own.Add(shortcut.Url)) entries.Add((string.IsNullOrWhiteSpace(shortcut.Title) ? shortcut.Url : shortcut.Title, shortcut.Url));
        if (prefs.StartShowTopSites)
            foreach (var site in topSites)
                if (!entries.Any(e => e.Url.Equals(site.Url, StringComparison.OrdinalIgnoreCase)) &&
                    !prefs.StartHiddenSites.Contains(site.Url, StringComparer.OrdinalIgnoreCase)) entries.Add(site);

        // En çok iki sıra (5'er site); "Site ekle" her zaman altta, kendi sırasında ortada.
        var tiles = new StringBuilder();
        foreach (var (title, url) in entries.Take(10))
        {
            var label = WebUtility.HtmlEncode(title);
            var icon = SiteIcons.DataUri(url);
            var face = icon is not null
                ? $"""<span class="av img"><img src="{icon}" alt=""></span>"""
                : $"""<span class="av" style="background:hsl({HueOf(title)} 42% 36%)">{WebUtility.HtmlEncode(title.Length > 0 ? char.ToUpperInvariant(title[0]).ToString() : "?")}</span>""";
            tiles.Append($"""<a class="tile" href="#"{(own.Contains(url) ? " data-own=\"1\"" : "")} title="{label}" data-url="{WebUtility.HtmlEncode(url)}">{face}<span class="lb">{label}</span></a>""");
        }
        var addTile = prefs.StartShowShortcuts
            ? $"""<div class="addrow"><a class="tile add" href="#" data-add="1"><span class="av">+</span><span class="lb">{Loc.T("Site ekle")}</span></a></div>"""
            : "";
        var tileSection = tiles.Length == 0 && addTile.Length == 0 ? "" : $"""<div class="grid ts-{(prefs.StartTileShape is "round" or "square" ? prefs.StartTileShape : "soft")}{(prefs.StartTileLabels ? "" : " nl")}"><nav class="tiles">{tiles}</nav>{addTile}</div>""";

        var blockedLine = blockedThisSession > 0
            ? " " + (Loc.IsEnglish ? $"<b>{blockedThisSession}</b> ads and trackers blocked since Vetra was opened." : $"Vetra açıldığından beri <b>{blockedThisSession}</b> reklam ve izleyici engellendi.")
            : "";

        // Arka plan
        var image = prefs.StartBackground == "wallpaper"
            ? BuiltinWallpaperDataUri(WallpaperFor(prefs, DateTime.Now))
            : prefs.StartBackground == "image" ? BackgroundDataUri() : null;
        var palette = ThemeManager.PaletteFor(prefs.ThemeName);
        var bodyBg = image is not null ? "#111216"
            : prefs.StartBackground == "solid" ? (ThemeManager.IsValidHex(prefs.StartBackgroundColor) ? prefs.StartBackgroundColor : palette.Frame)
            : ThemeManager.StartBackgroundCss(prefs);
        var dim = Math.Clamp(prefs.StartBgDim, 0, 70) / 100.0;
        var blur = Math.Clamp(prefs.StartBgBlur, 0, 20);
        var photoCss = image is not null
            ? $"body::before{{content:\"\";position:fixed;inset:-28px;background:url({image}) center/cover no-repeat;filter:blur({blur}px);z-index:-2;opacity:0;transition:opacity .5s ease}}body.ph::before{{opacity:1}}body::after{{content:\"\";position:fixed;inset:0;background:rgba(0,0,0,{dim.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)});z-index:-1}}"
            : "";
        var vars = ThemeManager.StartCss(prefs, image is not null);
        var fontStack = ThemeManager.CssFontStack(prefs.UiFont);
        var (logoFg, logoWing) = ThemeManager.StartLogo(prefs, image is not null);

        var clockStyle = ClockStyles.Any(c => c.Id == prefs.StartClockStyle) ? prefs.StartClockStyle : "thin";
        var clock = prefs.StartShowClock ? $"<div class=\"clock clk-{clockStyle}\" id=\"clk\" data-style=\"{clockStyle}\" data-h24=\"{(prefs.StartClock24h ? 1 : 0)}\" data-sec=\"{(prefs.StartClockSeconds ? 1 : 0)}\" data-date=\"{(prefs.StartClockDate ? 1 : 0)}\"></div>" : "";
        var brand = prefs.StartShowLogo ? $"""
              <div class="brand">
                <svg viewBox="80 96 350 320"><polygon points="92,104 180,104 256,296.5 212,408" fill="{logoFg}"/><polygon points="332,104 420,104 300,408 212,408" fill="{logoWing}"/></svg>
                <h1>Vetra</h1>
              </div>
            """ : "";
        var search = prefs.StartShowSearch ? $"""
              <form id="f">
                <svg viewBox="0 0 24 24"><path d="M15.5 14h-.79l-.28-.27A6.471 6.471 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z"/></svg>
                <input id="q" type="search" placeholder="{(Loc.IsEnglish ? $"Search with {name} or type an address" : $"{name} ile ara ya da adres yaz")}" autofocus autocomplete="off" spellcheck="false">
                <div id="sg"></div>
              </form>
            """ : "";
        var footer = prefs.StartShowFooter ? $"<footer>{(Loc.IsEnglish ? $"Searches, and suggestions if turned on, go through {name}. Vetra sends no personal data; it connects to the internet for things like filter lists and updates." : $"Aramalar ve açıksa öneriler {name} üzerinden yapılır. Vetra kişisel veri göndermez; filtre listeleri ve güncelleme gibi işler için internete bağlanır.")}{blockedLine}</footer>" : "";
        var widgetCss = ThemeManager.StartWidgetCss(prefs, image is not null) + StartWidgets.Css + StartCustomize.Css(prefs);
        var photoStyle = knownPhoto is not null && knownPhoto == PhotoKey(prefs) ? """<style id="ph" data-keep="1"></style>""" : $"""<style id="ph">{photoCss}</style>""";
        var greeting = prefs.StartShowGreeting ? $"""<div class="hi" id="hi" data-name="{WebUtility.HtmlEncode(isPrivate ? "" : prefs.StartName)}"></div>""" : "";
        var zoom = prefs.StartSize switch { "s" => ".86", "l" => "1.16", _ => "1" };
        var custLabel = WebUtility.HtmlEncode(Loc.T("Özelleştir"));
        var doneLabel = WebUtility.HtmlEncode(Loc.T("Bitti"));

        return $$"""
            <!DOCTYPE html>
            <html lang="{{(Loc.IsEnglish ? "en" : "tr")}}">
            <head>
            <meta charset="utf-8">
            <title>{{(Loc.IsEnglish ? "New tab" : "Yeni sekme")}}</title>
            {{photoStyle}}
            <style id="st">
              :root{ {{vars}} }
              *{box-sizing:border-box}
              html,body{height:100%;margin:0}
              body{background:{{bodyBg}};color:var(--fg);
                font-family:{{fontStack}};overflow:hidden}
              main{height:100%;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:28px;padding:0 24px 6vh}
              main>*{zoom:{{zoom}}}
              .hi{font-size:26px;font-weight:300;margin-bottom:-6px;text-align:center}
              .clock{font-size:58px;font-weight:200;letter-spacing:-1px;line-height:1;opacity:.92;margin-bottom:-8px;font-variant-numeric:tabular-nums}
              .clk-bold{font-weight:700;letter-spacing:-2px}
              .clk-mono{font-family:ui-monospace,Consolas,"Cascadia Mono",monospace;font-weight:300;letter-spacing:3px;font-size:52px}
              .clk-neon{font-weight:300;color:var(--accent);opacity:1;text-shadow:0 0 12px var(--accent),0 0 34px var(--accent)}
              .clk-date{font-weight:200;text-align:center}
              .clk-date small{display:block;font-size:15px;font-weight:400;letter-spacing:.4px;opacity:.75;margin-top:10px;text-transform:capitalize}
              .clk-analog{width:104px;height:104px;margin-bottom:0;opacity:1}
              .clk-analog svg{width:100%;height:100%;overflow:visible}
              .brand{display:flex;align-items:center;gap:14px}
              .brand svg{width:52px;height:52px;filter:drop-shadow(0 4px 18px rgba(0,0,0,.25))}
              .brand h1{font-weight:300;font-size:46px;letter-spacing:.3px;margin:0}
              form{width:min(620px,100%);position:relative}
              form svg{position:absolute;left:20px;top:50%;transform:translateY(-50%);width:20px;height:20px;fill:var(--muted);pointer-events:none}
              input{width:100%;padding:16px 24px 16px 52px;font-size:16px;color:var(--fg);font-family:inherit;
                background:var(--field);border:1.5px solid transparent;border-radius:999px;outline:none;
                box-shadow:0 8px 30px rgba(0,0,0,.22);transition:border-color .15s,background .15s}
              input::placeholder{color:var(--muted)}
              input:hover{background:var(--fieldhover)}
              input:focus{border-color:var(--accent);background:var(--field)}
              #sg{display:none;position:absolute;left:0;right:0;top:calc(100% + 6px);z-index:10;padding:6px;border-radius:18px;
                background:var(--field);border:1px solid var(--tilehover);box-shadow:0 12px 34px rgba(0,0,0,.35)}
              .si{display:flex;align-items:center;gap:14px;padding:9px 14px;border-radius:12px;cursor:pointer}
              .si:hover,.si.on{background:var(--fieldhover)}
              .si svg{width:16px;height:16px;fill:var(--muted);flex:none;position:static;transform:none}
              .st{min-width:0;font-size:14.5px;color:var(--fg)}
              .st div{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
              .st small{display:block;font-size:12px;color:var(--accent);white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
              .grid{display:flex;flex-direction:column;align-items:center;gap:6px}
              .tiles{display:flex;flex-wrap:wrap;justify-content:center;gap:14px 18px;max-width:calc(5 * 104px + 4 * 18px)}
              .tiles:empty{display:none}
              .addrow{display:flex;justify-content:center}
              .tile{width:104px}
              .av.img{background:#fff;padding:7px}
              .av.img img{width:100%;height:100%;object-fit:contain;border-radius:8px}
              .tile{display:flex;flex-direction:column;align-items:center;gap:9px;padding:12px 6px;border-radius:14px;
                text-decoration:none;color:var(--fg2);transition:background .15s,transform .15s}
              .tile:hover{background:var(--tilehover);transform:translateY(-2px)}
              .av{width:46px;height:46px;border-radius:14px;display:flex;align-items:center;justify-content:center;
                font-size:20px;font-weight:600;color:#fff}
              .tile.add .av{background:transparent;border:1.5px dashed var(--dim);color:var(--muted);font-size:24px;font-weight:300}
              .ts-round .av{border-radius:50%} .ts-round .av img{border-radius:50%} .ts-square .av{border-radius:4px} .ts-square .av img{border-radius:0} .nl .lb{display:none} .nl .tile{width:74px}
              .lb{font-size:12.5px;max-width:96px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
              footer{position:fixed;left:0;right:0;bottom:22px;text-align:center;color:var(--dim);font-size:12.5px;padding:0 130px}
              footer b{color:var(--muted);font-weight:600}
              #cust{position:fixed;right:20px;bottom:18px;display:inline-flex;align-items:center;gap:7px;padding:8px 14px;
                border-radius:999px;border:1px solid var(--tilehover);background:var(--field);color:var(--muted);
                font-family:inherit;font-size:12.5px;cursor:pointer;transition:background .15s,color .15s}
              #cust:hover{background:var(--fieldhover);color:var(--fg)}
              #cust svg{width:14px;height:14px;fill:currentColor}
              {{widgetCss}}
              {{(prefs.Animations ? "main{animation:rise .35s cubic-bezier(.2,.8,.2,1)} body.still main,body.still .tile{animation:none} .tile{animation:rise .4s cubic-bezier(.2,.8,.2,1) backwards} @keyframes rise{from{opacity:0;transform:translateY(10px)}to{opacity:1;transform:none}}" : "*{transition:none!important}")}}
            </style>
            </head>
            <body>
            <div id="page" style="display:contents">
            <main>
              {{clock}}
              {{greeting}}
              {{brand}}
              {{search}}
              {{tileSection}}
              {{widgets}}
            </main>
            {{footer}}
            </div>
            <aside id="cz" aria-label="{{custLabel}}"><header><h2>{{custLabel}}</h2><button type="button" class="czd" data-cz="close">{{doneLabel}}</button></header>{{StartCustomize.Tabs()}}<div id="czc"></div></aside>
            <button id="cust" type="button"><svg viewBox="0 0 24 24"><path d="M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1 1 0 0 0 0-1.41l-2.34-2.34a1 1 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z"/></svg>{{custLabel}}{{StartCustomize.ButtonBadge(prefs)}}</button>
            <script>
              // Duvar kağıdı ilk çizimden sonra yumuşakça belirir: büyük resmin çözülmesi ilk kareyi geciktirmesin.
              requestAnimationFrame(function(){ requestAnimationFrame(function(){ document.body.classList.add('ph'); }); });
              // İçerik canlı değişince (Özelleştir) yeniden bağlanan her şey bind() içindedir; belge dinleyicileri bir kez kurulur.
              var clkTimer = 0, q, sg, items = [], sel = -1, timer = 0;
              function greet() {
                var hi = document.getElementById('hi');
                if (!hi) return;
                var d = new Date(), h = d.getHours(), day = (d.getMonth() + 1) + '-' + d.getDate(), en = document.documentElement.lang === 'en', name = hi.getAttribute('data-name');
                var special = en ? { '1-1': 'Happy New Year', '12-31': 'Happy New Year' } : { '1-1': 'Mutlu yıllar', '12-31': 'Mutlu yıllar', '4-23': '23 Nisan kutlu olsun', '5-19': '19 Mayıs kutlu olsun', '8-30': '30 Ağustos kutlu olsun', '10-29': 'Cumhuriyet Bayramı kutlu olsun' };
                var t = special[day] || (en ? (h < 5 ? 'Good night' : h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening') : (h < 5 ? 'İyi geceler' : h < 12 ? 'Günaydın' : h < 18 ? 'İyi günler' : 'İyi akşamlar'));
                hi.textContent = t + (name ? ', ' + name : '');
              }
              setInterval(greet, 60000);
              function bindClock() {
              clearInterval(clkTimer);
              var clk = document.getElementById('clk');
              if (clk) {
                var clkStyle = clk.getAttribute('data-style') || 'thin';
                var pad2 = function(n){ return String(n).padStart(2,'0'); };
                var h24 = clk.getAttribute('data-h24') !== '0', showSec = clk.getAttribute('data-sec') === '1', showDate = clk.getAttribute('data-date') === '1' || clkStyle === 'date';
                var updClk = function(){
                  var d = new Date(), hv = d.getHours(), suffix = '';
                  if (!h24) { suffix = hv >= 12 ? ' PM' : ' AM'; hv = hv % 12; if (hv === 0) hv = 12; }
                  var hh = h24 ? pad2(hv) : String(hv), mm = pad2(d.getMinutes()), txt = hh + ':' + mm + (showSec ? ':' + pad2(d.getSeconds()) : '') + suffix;
                  if (clkStyle === 'analog') {
                    var ha = ((d.getHours() % 12) + d.getMinutes() / 60) * 30, ma = d.getMinutes() * 6, ticks = '';
                    for (var i = 0; i < 12; i++) ticks += '<line x1="0" y1="-41" x2="0" y2="' + (i % 3 === 0 ? -35 : -38) + '" transform="rotate(' + (i * 30) + ')" stroke="currentColor" stroke-width="' + (i % 3 === 0 ? 2.4 : 1.2) + '" stroke-linecap="round" opacity=".7"/>';
                    clk.innerHTML = '<svg viewBox="-50 -50 100 100"><circle r="46" fill="none" stroke="currentColor" stroke-width="1.6" opacity=".35"/>' + ticks +
                      '<line x1="0" y1="3" x2="0" y2="-22" transform="rotate(' + ha + ')" stroke="currentColor" stroke-width="3.2" stroke-linecap="round"/>' +
                      '<line x1="0" y1="4" x2="0" y2="-33" transform="rotate(' + ma + ')" stroke="var(--accent)" stroke-width="2.4" stroke-linecap="round"/>' +
                      '<circle r="3" fill="var(--accent)"/></svg>';
                  } else if (showDate) {
                    clk.innerHTML = txt + '<small>' + d.toLocaleDateString(document.documentElement.lang || 'tr', { weekday: 'long', day: 'numeric', month: 'long' }) + '</small>';
                  } else clk.textContent = txt;
                };
                updClk(); clkTimer = setInterval(updClk, showSec || clkStyle === 'analog' ? 1000 : 15000);
              }
              }
              function cz(act, v) { window.chrome.webview.postMessage('{{token}}|cz|' + act + '|' + (v || '')); }
              document.getElementById('cust').addEventListener('click', function(){ cz('open'); });
              function go(v){ if (v) window.chrome.webview.postMessage('{{token}}|search|' + v); }
              // Arama kutusunun altında öneriler (yer imleri, geçmiş ve arama motoru): tarayıcıdan istenir, burada gösterilir.
              var ICONS = {
                search: 'M15.5 14h-.79l-.28-.27A6.47 6.47 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z',
                history: 'M13 3a9 9 0 0 0-9 9H1l3.89 3.89.07.14L9 12H6c0-3.87 3.13-7 7-7s7 3.13 7 7-3.13 7-7 7c-1.93 0-3.68-.79-4.94-2.06l-1.42 1.42A8.954 8.954 0 0 0 13 21a9 9 0 0 0 0-18zm-1 5v5l4.28 2.54.72-1.21-3.5-2.08V8H12z',
                bookmark: 'M12 17.27 18.18 21l-1.64-7.03L22 9.24l-7.19-.61L12 2 9.19 8.63 2 9.24l5.46 4.73L5.82 21z',
                go: 'M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-1 17.93c-3.95-.49-7-3.85-7-7.93 0-.62.08-1.21.21-1.79L9 15v1c0 1.1.9 2 2 2v1.93zm6.9-2.54c-.26-.81-1-1.39-1.9-1.39h-1v-3c0-.55-.45-1-1-1H8v-2h2c.55 0 1-.45 1-1V7h2c1.1 0 2-.9 2-2v-.41c2.93 1.19 5 4.06 5 7.41 0 2.08-.8 3.97-2.1 5.39z'
              };
              function esc(t) { var d = document.createElement('div'); d.textContent = t; return d.innerHTML; }
              function render() {
                if (!sg) return;
                if (!items.length || !q.value.trim()) { sg.style.display = 'none'; sg.innerHTML = ''; return; }
                sg.innerHTML = items.map(function (it, i) {
                  return '<div class="si' + (i === sel ? ' on' : '') + '" data-i="' + i + '"><svg viewBox="0 0 24 24"><path d="' + (ICONS[it.k] || ICONS.search) + '"/></svg>' +
                         '<div class="st"><div>' + esc(it.t) + '</div><small>' + esc(it.s) + '</small></div></div>';
                }).join('');
                sg.style.display = 'block';
              }
              function bind() {
              q = document.getElementById('q'); sg = document.getElementById('sg');
              var f = document.getElementById('f');
              bindClock(); greet(); bindBoxes();
              if (q && sg) {
                q.addEventListener('input', function () {
                  clearTimeout(timer); sel = -1;
                  var v = q.value;
                  if (!v.trim()) { items = []; render(); return; }
                  timer = setTimeout(function () { window.chrome.webview.postMessage('{{token}}|suggest|' + v); }, 60);
                });
                q.addEventListener('keydown', function (e) {
                  if (!items.length || sg.style.display === 'none') return;
                  if (e.key === 'ArrowDown') { sel = (sel + 1) % items.length; render(); e.preventDefault(); }
                  else if (e.key === 'ArrowUp') { sel = sel <= 0 ? items.length - 1 : sel - 1; render(); e.preventDefault(); }
                  else if (e.key === 'Escape') { items = []; render(); }
                  else if (e.key === 'Enter' && sel >= 0) { e.preventDefault(); go(items[sel].u); }
                });
                q.addEventListener('blur', function () { setTimeout(function () { sg.style.display = 'none'; }, 150); });
                q.addEventListener('focus', function () { if (items.length && q.value.trim()) render(); });
                sg.addEventListener('mousedown', function (e) {
                  var row = e.target.closest ? e.target.closest('.si') : null;
                  if (!row) return;
                  e.preventDefault();
                  go(items[+row.getAttribute('data-i')].u);
                });
              }
              if (f) f.addEventListener('submit', function (e) {
                e.preventDefault();
                go(document.getElementById('q').value.trim());
              });
              }
              window.chrome.webview.addEventListener('message', function (e) {
                var d = e.data;
                if (!d || d.type !== 'suggest' || !q || d.q !== q.value.trim()) return;
                items = d.items || []; if (sel >= items.length) sel = -1; render();
              });
              document.addEventListener('click', function (e) {
                var t = e.target.closest ? e.target.closest('.tile') : null;
                if (!t) return;
                e.preventDefault();
                if (t.getAttribute('data-add')) window.chrome.webview.postMessage('{{token}}|addsite');
                else go(t.getAttribute('data-url'));
              });
              // Kutucuğa sağ tık: resim seç / kaldır menüsü (tarayıcı tarafında açılır).
              document.addEventListener('contextmenu', function (e) {
                var t = e.target.closest ? e.target.closest('.tile') : null;
                if (!t || t.getAttribute('data-add')) return;
                e.preventDefault();
                window.chrome.webview.postMessage('{{token}}|tilemenu|' + t.getAttribute('data-url'));
              });
              {{StartWidgets.Script(token)}}
              var czTab = 0;
              function showTab(n) {
                var moved = n !== czTab; czTab = n;
                [].forEach.call(document.querySelectorAll('#czn button'), function (b, i) {
                  b.setAttribute('aria-selected', i === n);
                  var part = document.querySelector('#czc [data-tab="' + i + '"]');
                  b.classList.toggle('has', !!(part && part.querySelector('.new'))); // sekmede yeni bir şey varsa nokta
                  if (part) part.hidden = i !== n;
                });
                if (moved) document.getElementById('czc').scrollTop = 0;
              }
              document.getElementById('czn').addEventListener('click', function (e) { var b = e.target.closest('button'); if (b) showTab([].indexOf.call(this.children, b)); });
              // Özelleştir paneli: seçim tarayıcıya gider, tarayıcı sayfanın yeni hâlini gönderir ve yalnızca değişen yerler yenilenir.
              document.addEventListener('click', function (e) {
                var b = e.target.closest ? e.target.closest('#cz button[data-cz],.wx') : null;
                if (b) cz(b.getAttribute('data-cz'), b.getAttribute('data-v'));
              });
              document.addEventListener('change', function (e) { if (e.target.matches('#cz input[data-cz]')) cz(e.target.getAttribute('data-cz'), e.target.value); });
              document.addEventListener('keydown', function (e) {
                if (e.key === 'Escape' && document.body.classList.contains('czo')) cz('close');
                if (e.key === 'Enter' && e.target.matches && e.target.matches('#cz input')) e.target.blur();
              });
              window.chrome.webview.addEventListener('message', function (e) {
                var d = e.data;
                if (!d || d.type !== 'page') return;
                if (d.html) {
                  var doc = new DOMParser().parseFromString(d.html, 'text/html'), photo = doc.getElementById('ph'), typed = q ? q.value : '';
                  document.body.classList.add('still');
                  document.getElementById('st').textContent = doc.getElementById('st').textContent;
                  if (!photo.hasAttribute('data-keep')) document.getElementById('ph').textContent = photo.textContent;
                  document.getElementById('page').innerHTML = doc.getElementById('page').innerHTML;
                  items = []; bind();
                  if (q && typed) q.value = typed;
                }
                var opening = !document.body.classList.contains('czo') && d.open, c = document.getElementById('czc'), top = c.scrollTop, at = document.activeElement;
                var key = at && c.contains(at) && at.getAttribute('data-cz') ? '[data-cz="' + at.getAttribute('data-cz') + '"]' + (at.hasAttribute('data-v') ? '[data-v="' + at.getAttribute('data-v') + '"]' : '') : null;
                document.body.classList.toggle('czo', !!d.open); fits();
                if (typeof d.panel === 'string') c.innerHTML = d.panel;
                if (opening) { showTab(0); var mark = document.querySelector('#cust .new'); if (mark) mark.remove(); }
                else showTab(czTab);
                c.scrollTop = opening ? 0 : top;
                var again = key && c.querySelector(key); if (again) again.focus();
                if (opening) document.querySelector('#cz .czd').focus();
              });
              bind();
            </script>
            </body>
            </html>
            """;
    }
}
