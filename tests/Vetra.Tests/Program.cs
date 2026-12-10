using System.IO;
using Vetra;

// Gerçek kullanıcı verisine asla dokunma: tüm testler geçici bir klasörde çalışır.
var dataDir = Path.Combine(Path.GetTempPath(), "tarayici-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dataDir);
Environment.SetEnvironmentVariable("TARAYICI_DATA", dataDir);

var failures = new List<string>();
var passed = 0;

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"  ok    {name}"); }
    catch (Exception ex) { failures.Add(name); Console.WriteLine($"  HATA  {name}\n        {ex.Message}"); }
}

void True(bool cond, string msg = "koşul sağlanmadı") { if (!cond) throw new Exception(msg); }
void False(bool cond, string msg = "koşul beklenmedik şekilde sağlandı") { if (cond) throw new Exception(msg); }
void Eq<T>(T actual, T expected) { if (!EqualityComparer<T>.Default.Equals(actual, expected)) throw new Exception($"beklenen '{expected}', gelen '{actual}'"); }
void CleanData() { foreach (var f in Directory.GetFiles(dataDir)) File.Delete(f); }

FilterEngine Engine(params string[] rules) { var e = new FilterEngine(); e.Load(rules); return e; }

// ------------------------------------------------------------------ Filtre motoru
Console.WriteLine("Filtre motoru");
var builtin = new FilterEngine();
builtin.Load(BuiltinRules.Text.Split('\n'));
Test("yerleşik: üçüncü taraf izleyici engellenir", () => True(builtin.ShouldBlock("https://stats.g.doubleclick.net/x.js", "news.com", ResType.Script)));
Test("yerleşik: sitenin kendi alanı engellenmez", () => False(builtin.ShouldBlock("https://doubleclick.net/x", "doubleclick.net", ResType.Script)));
Test("yerleşik: normal siteler engellenmez", () =>
{
    foreach (var u in new[] { "https://www.wikipedia.org/", "https://www.google.com/search?q=a", "https://github.com/", "https://example.com/app.js" })
        False(builtin.ShouldBlock(u, "site.com", ResType.Document), u);
});

Test("alan çapası alt alanları kapsar, benzer adı kapsamaz", () =>
{
    var e = Engine("||ads.example.com^");
    True(e.ShouldBlock("https://ads.example.com/a", "s.com", ResType.Script));
    True(e.ShouldBlock("https://x.ads.example.com/", "s.com", ResType.Image));
    False(e.ShouldBlock("https://notads.example.com/", "s.com", ResType.Image));
});
Test("@@ istisnası engeli geçersiz kılar", () =>
{
    var e = Engine("||ads.example.com^", "@@||ads.example.com/ok^");
    True(e.ShouldBlock("https://ads.example.com/a.js", "s.com", ResType.Script));
    False(e.ShouldBlock("https://ads.example.com/ok/a.js", "s.com", ResType.Script));
});
Test("yol kuralı: * ve ^", () =>
{
    var e = Engine("/banner/*/img^");
    True(e.ShouldBlock("https://site.com/banner/728/img?x=1", "site.com", ResType.Image));
    False(e.ShouldBlock("https://site.com/banners/728/img", "site.com", ResType.Image));
});
Test("$third-party yalnızca üçüncü tarafı engeller", () =>
{
    var e = Engine("||tracker.test^$third-party");
    True(e.ShouldBlock("https://tracker.test/p", "a.com", ResType.Image));
    False(e.ShouldBlock("https://tracker.test/p", "tracker.test", ResType.Image));
});
Test("kaynak türü seçenekleri", () =>
{
    var e = Engine("||script-only.test^$script", "||noimg.test^$~image");
    True(e.ShouldBlock("https://script-only.test/a", "x.com", ResType.Script));
    False(e.ShouldBlock("https://script-only.test/a", "x.com", ResType.Image));
    True(e.ShouldBlock("https://noimg.test/a", "x.com", ResType.Script));
    False(e.ShouldBlock("https://noimg.test/a", "x.com", ResType.Image));
});
Test("$domain= dahil ve hariç siteler", () =>
{
    var e = Engine("||img.test^$image,domain=a.com|~b.a.com");
    True(e.ShouldBlock("https://img.test/a.png", "a.com", ResType.Image));
    False(e.ShouldBlock("https://img.test/a.png", "b.a.com", ResType.Image));
    False(e.ShouldBlock("https://img.test/a.png", "c.com", ResType.Image));
});
Test("başlangıç ve bitiş çapaları", () =>
{
    var e = Engine("|https://start.test/", "||cdn.site.com/ad.js|");
    True(e.ShouldBlock("https://start.test/x", "c.com", ResType.Other));
    False(e.ShouldBlock("https://other.test/?u=https://start.test/", "c.com", ResType.Other));
    True(e.ShouldBlock("https://cdn.site.com/ad.js", "x.com", ResType.Script));
    False(e.ShouldBlock("https://cdn.site.com/ad.js?v=2", "x.com", ResType.Script));
});
Test("desteklenmeyen seçenekli, kozmetik, regex ve yorum satırları atlanır", () =>
{
    var e = Engine("! yorum", "[Adblock Plus 2.0]", "example.com##.reklam", "example.com#@#.x", "||x.test^$csp=foo",
                   "||y.test^$removeparam=a", "/regex[0-9]+/", "||z.test^$popup", "||w.test^$document");
    Eq(e.RuleCount, 0);
    False(e.ShouldBlock("https://x.test/a", "y.com", ResType.Script));
});
Test("büyük/küçük harf duyarsız", () => True(Engine("||ADS.Example.COM^").ShouldBlock("HTTPS://Ads.EXAMPLE.com/A.JS", "s.com", ResType.Script)));
Test("garip girdiler çökertmez ve engellemez", () =>
{
    var e = Engine("||ads.example.com^");
    foreach (var u in new[] { "", "about:blank", "data:text/html,<b>x", "javascript:alert(1)", "https://", "http:///", "file:///c:/x", "ftp://ads.example.com/", "not a url", "https://[::1]/" })
        False(e.ShouldBlock(u, "s.com", ResType.Script), u);
});
Test("rastgele çöp kurallar yüklenirken hata vermez", () =>
{
    var rnd = new Random(7);
    var chars = "|@$*^/.-~=,!#abcdefghijklmnopqrstuvwxyz0123456789 ";
    var lines = Enumerable.Range(0, 20000).Select(_ => new string(Enumerable.Range(0, rnd.Next(0, 60)).Select(_ => chars[rnd.Next(chars.Length)]).ToArray())).ToList();
    var e = Engine(lines.ToArray());
    for (var i = 0; i < 2000; i++) e.ShouldBlock($"https://h{i}.example.com/p{i}?q={i}", "page.com", ResType.Script);
});
Test("üçüncü taraf tespiti (co.uk, com.tr)", () =>
{
    False(FilterEngine.IsThirdParty("static.bbc.co.uk", "www.bbc.co.uk"));
    True(FilterEngine.IsThirdParty("cdn.other.com", "www.bbc.co.uk"));
    False(FilterEngine.IsThirdParty("img.site.com.tr", "www.site.com.tr"));
    True(FilterEngine.IsThirdParty("a.com.tr", "b.com.tr"));
    False(FilterEngine.IsThirdParty("127.0.0.1", "127.0.0.1"));
});
Test("hız: 60 bin kural yükle, 20 bin sorgu", () =>
{
    var rnd = new Random(1);
    var lines = new List<string>();
    for (var i = 0; i < 60000; i++)
        lines.Add(i % 3 == 0 ? $"||host{rnd.Next(99999)}.example{i % 50}.com^$third-party" : $"/ad{rnd.Next(99999)}/img{i}.*^");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var e = Engine(lines.ToArray());
    var load = sw.ElapsedMilliseconds;
    sw.Restart();
    for (var i = 0; i < 20000; i++) e.ShouldBlock($"https://cdn{i}.site{i % 7}.com/assets/app{i}.js?x={i}", "page.com", ResType.Script);
    var query = sw.ElapsedMilliseconds;
    Console.WriteLine($"        yükleme {load} ms, 20 bin sorgu {query} ms");
    True(load < 3000, $"yükleme çok yavaş: {load} ms");
    True(query < 2000, $"sorgu çok yavaş: {query} ms");
});

// ------------------------------------------------------------------ Kozmetik filtre
Console.WriteLine("Kozmetik filtre");
CosmeticFilter Cos(params string[] rules) { var c = new CosmeticFilter(); c.Load(rules); return c; }
const string Hide = "{display:none!important}";

Test("genel kural her siteye uygulanır", () =>
{
    var c = Cos("##.ad-box");
    True(c.BuildCss("example.com").Contains(".ad-box" + Hide));
    True(c.BuildCss("baska.org").Contains(".ad-box" + Hide));
});
Test("siteye özel kural: alt alanlara uygulanır, benzer/başka alanlara uygulanmaz", () =>
{
    var c = Cos("example.com##.banner");
    True(c.BuildCss("example.com").Contains(".banner" + Hide));
    True(c.BuildCss("www.example.com").Contains(".banner" + Hide));
    True(c.BuildCss("a.b.example.com").Contains(".banner" + Hide));
    Eq(c.BuildCss("notexample.com"), "");
    Eq(c.BuildCss("example.org"), "");
    Eq(c.BuildCss("com"), "");
});
Test("birden çok alan ve ~hariç tutma", () =>
{
    var c = Cos("a.com,b.com,~sub.a.com##.x");
    True(c.BuildCss("a.com").Contains(".x"));
    True(c.BuildCss("b.com").Contains(".x"));
    Eq(c.BuildCss("sub.a.com"), "");
    Eq(c.BuildCss("x.sub.a.com"), "");
    True(c.BuildCss("other.a.com").Contains(".x"));
});
Test("yalnızca hariç tutmalı genel kural (~a.com##sel)", () =>
{
    var c = Cos("~a.com##.y");
    Eq(c.BuildCss("a.com"), "");
    Eq(c.BuildCss("www.a.com"), "");
    True(c.BuildCss("b.com").Contains(".y"));
});
Test("alan.* (tüm TLD'ler) doğru eşleşir", () =>
{
    var c = Cos("google.*##.gad");
    True(c.BuildCss("google.com").Contains(".gad"));
    True(c.BuildCss("www.google.com").Contains(".gad"));
    True(c.BuildCss("google.co.uk").Contains(".gad"));
    True(c.BuildCss("www.google.com.tr").Contains(".gad"));
    Eq(c.BuildCss("google.example.com"), "");
    Eq(c.BuildCss("notgoogle.com"), "");
    Eq(c.BuildCss("google"), "");
});
Test("#@# istisnası: o sitede seçiciyi kaldırır, diğerlerinde bırakır", () =>
{
    var c = Cos("##.ad", "##.keep", "example.com#@#.ad");
    var ex = c.BuildCss("example.com");
    False(ex.Contains(".ad" + Hide)); True(ex.Contains(".keep" + Hide));
    True(c.BuildCss("www.example.com").Contains(".keep" + Hide));
    False(c.BuildCss("sub.example.com").Contains(".ad" + Hide));
    True(c.BuildCss("other.com").Contains(".ad" + Hide));
});
Test("istisna siteye özel kuralı da kaldırır", () =>
{
    var c = Cos("example.com##.s", "example.com#@#.s");
    Eq(c.BuildCss("example.com"), "");
});
Test("istisna: ~hariç tutma (genel istisna, hariç tutulan sitede geçerli olmaz)", () =>
{
    var c = Cos("##.x", "~a.com#@#.x");
    True(c.BuildCss("a.com").Contains(".x" + Hide), "a.com hariç tutulmuş, kural orada hâlâ gizlemeli");
    True(c.BuildCss("www.a.com").Contains(".x" + Hide));
    False(c.BuildCss("b.com").Contains(".x" + Hide), "diğer sitelerde istisna geçerli");
});
Test("istisna: alan listesi içinde ~alt alan hariç tutma", () =>
{
    var c = Cos("##.x", "a.com,~b.a.com#@#.x");
    False(c.BuildCss("a.com").Contains(".x" + Hide));
    False(c.BuildCss("c.a.com").Contains(".x" + Hide));
    True(c.BuildCss("b.a.com").Contains(".x" + Hide), "b.a.com istisnadan hariç, gizleme sürmeli");
    True(c.BuildCss("x.b.a.com").Contains(".x" + Hide));
});
Test("istisna: alan.* (tüm TLD) istisnası", () =>
{
    var c = Cos("##.ad", "google.*#@#.ad");
    False(c.BuildCss("google.com").Contains(".ad" + Hide));
    False(c.BuildCss("www.google.co.uk").Contains(".ad" + Hide));
    True(c.BuildCss("google.example.com").Contains(".ad" + Hide));
    True(c.BuildCss("baska.com").Contains(".ad" + Hide));
});
Test("istisna siteye özel kuralı alan.* biçimiyle de kaldırır", () =>
{
    var c = Cos("google.*##.s", "google.*#@#.s");
    Eq(c.BuildCss("google.com"), "");
});
Test("siteye özel ek kural yoksa hazır CSS nesnesi aynen döner (önbelleğe uygun)", () =>
{
    var c = Cos("##.g", "a.com##.s");
    True(ReferenceEquals(c.BuildCss("x.com"), c.BuildCss("y.org")), "genel CSS aynı nesne olmalı");
    False(ReferenceEquals(c.BuildCss("a.com"), c.BuildCss("x.com")));
});
Test("desteklenmeyen kurallar atlanır ve sayılır", () =>
{
    var c = Cos("a.com#?#div:-abp-has(.x)", "a.com#$#body{x}", "a.com#%#//scriptlet('x')", "a.com##+js(aopr, x)",
                "a.com##div:has-text(Reklam)", "a.com##div:-abp-contains(Ad)", "a.com##:xpath(//div)", "a.com##div:matches-css(color: red)",
                "a.com##div:upward(2)", "a.com#@?#div:-abp-has(.x)");
    Eq(c.RuleCount, 0);
    Eq(c.BuildCss("a.com"), "");
    Eq(c.SkippedCount, 10);
});
Test("yorum, başlık, boş ve ağ kuralı satırları yok sayılır", () =>
{
    var c = Cos("! yorum", "[Adblock Plus 2.0]", "", "  ", "||ads.example.com^", "@@||x.com^$script", "#", "##", "a#b");
    Eq(c.RuleCount, 0); Eq(c.SkippedCount, 0);
});
Test("güvenli seçici: kabul edilenler", () =>
{
    foreach (var s in new[] { "#reklam", ".a.b", "div.ad", "a[href]", """div[class*="ad-"]""", "a:not(.x)", """a[href*="x:y"]""", "div:has(> .x)",
                              """[style="height:280px;"]""", """div[id^="st"][style^="z-index: 999999999;"]""", "li:nth-child(2n+1)", "div:first-child", ".a-b_c", """[id^='div-gpt-ad']""", ".kaçış\\:x", "ins.adsbygoogle" })
        True(CosmeticFilter.IsSafeSelector(s), "kabul edilmeliydi: " + s);
});
Test("güvenli seçici: reddedilenler (CSS enjeksiyonu, dengesiz yapı, uzantılar)", () =>
{
    var lineSep = new string((char)0x2028, 1);
    foreach (var s in new[] { "a{b}", "a}", "a{", "a;b", "a { color:red }", "a<b", "a)", "a(", "a[href", "a]", """a[href="x""", """a[href='x"]""", "a\\",
                              "url(x)", "a[href=url(x)]", "a/*x*/", "a\nb", "a\rb", "a" + lineSep + "b", "a\0b", "", "+a", ">a", "~a", ",a", "@import 'x'",
                              "a::before", "a:hover", "a:-abp-has(b)", "a:has-text(x)", "a:xpath(//b)", "a:matches-css(x)", "a:contains(x)", "a:upward(1)",
                              "a:", ":", "a:not(:has-text(x))", new string('a', 1001),
                              """a[style="x"];b""", """a[style='x;"]""", """a[x="y;"]; color:red""" })
        False(CosmeticFilter.IsSafeSelector(s), "reddedilmeliydi: " + s.Replace("\n", "\\n"));
});
Test("kötü niyetli liste satırı kural dışına çıkıp CSS enjekte edemez", () =>
{
    var c = Cos("##a{} body{display:none}", "##a,b{x:y}", "##x}@import url(https://kotu.test/x.css);{", "##.ok", """##a[x="}"]""", "##a;b");
    var css = c.BuildCss("example.com");
    False(css.Contains("body")); False(css.Contains("@import")); False(css.Contains("kotu"));
    True(css.Contains(".ok" + Hide));
});
Test("tekrarlanan seçiciler tek kez yazılır", () =>
{
    var c = Cos("##.d", "##.d", "a.com##.e", "a.com##.e", "a.com##.d");
    var css = c.BuildCss("a.com");
    Eq(css.Split(".d" + Hide).Length - 1, 1);
    Eq(css.Split(".e" + Hide).Length - 1, 1);
});
Test("her kural ayrı satır ve ayrı blok (biri geçersiz olsa da diğerleri etkilenmez)", () =>
{
    var c = Cos("##.a", "##:::bozuk", "##.b", "x.com##.c");
    foreach (var line in c.BuildCss("x.com").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        True(line.EndsWith(Hide) && line.Count(ch => ch == '{') == 1 && line.Count(ch => ch == '}') == 1, "bozuk satır: " + line);
});
Test("büyük/küçük harf duyarsız alan, boş alan güvenli", () =>
{
    var c = Cos("Example.COM##.x");
    True(c.BuildCss("WWW.EXAMPLE.com").Contains(".x"));
    Eq(c.BuildCss(""), "");
    Eq(c.BuildCss("."), "");
    Eq(c.BuildCss("a..b"), "");
});
Test("yeniden yükleme eski kuralları atar", () =>
{
    var c = Cos("##.eski");
    c.Load(new[] { "##.yeni" });
    var css = c.BuildCss("a.com");
    False(css.Contains(".eski")); True(css.Contains(".yeni"));
});
Test("yerleşik kurallar reklam kutularını gizler", () =>
{
    var c = new CosmeticFilter();
    c.Load(BuiltinRules.Text.Split('\n'));
    var css = c.BuildCss("haber.com");
    True(css.Contains("ins.adsbygoogle" + Hide)); True(css.Contains("#google_ads_frame1" + Hide));
    True(c.RuleCount >= 5);
});
Test("rastgele çöp satırlar: hiçbir zaman bozuk CSS üretmez", () =>
{
    var rnd = new Random(11);
    var chars = "#@$?%*.,~-_:;(){}[]\"'\\/<>=+!^| abcdefghijklmnopqrstuvwxyz0123456789\n\r\t";
    var lines = Enumerable.Range(0, 30000).Select(_ => new string(Enumerable.Range(0, rnd.Next(1, 80)).Select(_ => chars[rnd.Next(chars.Length)]).ToArray())).ToList();
    var c = Cos(lines.ToArray());
    foreach (var host in new[] { "a.com", "x.y.z.org", "google.co.uk", "localhost", "1.2.3.4" })
        foreach (var line in c.BuildCss(host).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            True(line.EndsWith(Hide) && line.IndexOf('{') == line.Length - Hide.Length && !line.Contains(';') && !line.Contains('<'), "bozuk: " + line);
});
Test("hız: 15 bin genel + 60 bin siteye özel kural", () =>
{
    var rnd = new Random(3);
    var lines = new List<string>();
    for (var i = 0; i < 15000; i++) lines.Add($"##.reklam-{rnd.Next(99999)}-{i}");
    for (var i = 0; i < 60000; i++) lines.Add($"site{rnd.Next(5000)}.com##div[id^=\"ad{i}\"]");
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var c = Cos(lines.ToArray());
    var load = sw.ElapsedMilliseconds;
    sw.Restart();
    var bytes = 0;
    for (var i = 0; i < 2000; i++) bytes += c.BuildCss($"www.site{i}.com").Length;
    var build = sw.ElapsedMilliseconds;
    Console.WriteLine($"        yükleme {load} ms, 2000 sayfa için CSS üretimi {build} ms (sayfa başı ort. {bytes / 2000 / 1024} KB)");
    True(load < 4000, "yükleme yavaş");
    True(build < 3000, "CSS üretimi yavaş");
});

// ------------------------------------------------------------------ Adres temizleyici
Console.WriteLine("Adres temizleyici");
Test("utm_ ve bilinen izleyiciler silinir, diğerleri korunur", () =>
{
    Eq(UrlCleaner.Clean("https://a.com/p?utm_source=x&id=5&fbclid=abc#top"), "https://a.com/p?id=5#top");
    Eq(UrlCleaner.Clean("https://a.com/p?utm_source=x&gclid=1"), "https://a.com/p");
    Eq(UrlCleaner.Clean("https://a.com/p?UTM_Medium=x&id=1"), "https://a.com/p?id=1");
});
Test("değişiklik yoksa girdi aynen döner", () =>
{
    foreach (var u in new[] { "https://a.com/p?id=5&x=utm_y", "https://a.com/", "https://a.com/#frag", "http://a.com/p?a=1&b=2" })
        Eq(UrlCleaner.Clean(u), u);
});
Test("Google yönlendirmesi çözülür ve hedef de temizlenir", () =>
    Eq(UrlCleaner.Clean("https://www.google.com/url?q=https%3A%2F%2Fexample.com%2Fa%3Futm_medium%3Dz&sa=t"), "https://example.com/a"));
Test("Google yönlendirmesi güvensiz hedefe götürmez", () =>
{
    var u = "https://www.google.com/url?q=javascript%3Aalert(1)";
    Eq(UrlCleaner.Clean(u), u);
});
Test("http(s) olmayan ve bozuk adresler dokunulmadan döner", () =>
{
    foreach (var u in new[] { "javascript:alert(1)", "data:text/html,x", "about:blank", "", "ht!tp://x", "https://a.com/p?utm_source" })
        Eq(UrlCleaner.Clean(u), u == "https://a.com/p?utm_source" ? "https://a.com/p" : u);
});

// ------------------------------------------------------------------ Adres çubuğu
Console.WriteLine("Adres çubuğu");
Omnibox.SearchTemplate = "https://www.google.com/search?q={0}";
Test("adres mi arama mı", () =>
{
    Eq(Omnibox.Resolve("github.com"), "https://github.com");
    Eq(Omnibox.Resolve("tr.wikipedia.org"), "https://tr.wikipedia.org");
    Eq(Omnibox.Resolve("https://example.com/a?b=1"), "https://example.com/a?b=1");
    Eq(Omnibox.Resolve("hava durumu"), "https://www.google.com/search?q=hava%20durumu");
    Eq(Omnibox.Resolve("www.google.com/search?q=x"), "https://www.google.com/search?q=x");
});
Test("yerel adresler http ile açılır", () =>
{
    Eq(Omnibox.Resolve("localhost:3000"), "http://localhost:3000");
    Eq(Omnibox.Resolve("192.168.1.1"), "http://192.168.1.1");
});
Test("tehlikeli şemalar arama sayılır, boş girdi null", () =>
{
    True(Omnibox.Resolve("javascript:alert(1)")!.StartsWith("https://www.google.com/search?q="));
    True(Omnibox.Resolve("file:///c:/windows/win.ini")!.StartsWith("https://www.google.com/search?q="));
    Eq(Omnibox.Resolve("   "), null);
    Eq(Omnibox.Resolve(null), null);
});
Test("arama sorgusundaki özel karakterler kodlanır", () =>
    Eq(Omnibox.Resolve("a&b=c#d"), "https://www.google.com/search?q=a%26b%3Dc%23d"));
Test("sorgudaki {0} şablonu bozmaz", () => Eq(Omnibox.Resolve("x {0} y"), "https://www.google.com/search?q=x%20%7B0%7D%20y"));

// ------------------------------------------------------------------ Arama motorları
Console.WriteLine("Arama motorları");
Test("varsayılan Google, bilinmeyen anahtar Google'a döner", () =>
{
    Eq(SearchEngines.TemplateFor(new Prefs()), "https://www.google.com/search?q={0}");
    Eq(SearchEngines.TemplateFor(new Prefs { SearchEngine = "yok" }), "https://www.google.com/search?q={0}");
    Eq(SearchEngines.NameFor(new Prefs { SearchEngine = "duckduckgo" }), "DuckDuckGo");
});
Test("özel şablon doğrulaması", () =>
{
    True(SearchEngines.IsValidCustom("https://ornek.com/ara?q={0}"));
    False(SearchEngines.IsValidCustom("https://ornek.com/ara"));
    False(SearchEngines.IsValidCustom("javascript:alert({0})"));
    False(SearchEngines.IsValidCustom("ftp://x.com/{0}"));
    False(SearchEngines.IsValidCustom(""));
    False(SearchEngines.IsValidCustom(null));
    Eq(SearchEngines.TemplateFor(new Prefs { SearchEngine = "custom", CustomSearchTemplate = "javascript:{0}" }), "https://www.google.com/search?q={0}");
    Eq(SearchEngines.TemplateFor(new Prefs { SearchEngine = "custom", CustomSearchTemplate = "https://ornek.com/?q={0}" }), "https://ornek.com/?q={0}");
});

// ------------------------------------------------------------------ Ayarlar ve depolama
Console.WriteLine("Ayarlar ve depolama");
Test("site istisnası büyük/küçük harf duyarsız, tekrar eklenmez", () =>
{
    var p = new Prefs();
    p.SetDisabledFor("Example.COM", true);
    p.SetDisabledFor("example.com", true);
    True(p.IsDisabledFor("EXAMPLE.com"));
    Eq(p.DisabledHosts.Count, 1);
    p.SetDisabledFor("example.com", false);
    False(p.IsDisabledFor("example.com"));
    False(p.IsDisabledFor(null));
});
Test("ayarlar kaydedilip geri okunur", () =>
{
    CleanData();
    var p = new Prefs { SearchEngine = "bing", ClearCookiesOnExit = true, BlockAds = false };
    p.SetDisabledFor("a.com", true);
    p.Save();
    var q = Prefs.Load();
    Eq(q.SearchEngine, "bing"); True(q.ClearCookiesOnExit); False(q.BlockAds); True(q.IsDisabledFor("a.com"));
});
Test("bozuk ayar/geçmiş/yer imi dosyası çökertmez, varsayılana döner", () =>
{
    CleanData();
    File.WriteAllText(Path.Combine(dataDir, "settings.json"), "{ bozuk json");
    File.WriteAllText(Path.Combine(dataDir, "history.json"), "\0\0\0");
    File.WriteAllText(Path.Combine(dataDir, "bookmarks.json"), "[1,2,");
    var p = Prefs.Load();
    True(p.BlockAds && p.UpgradeToHttps);
    Eq(new HistoryStore().Items.Count, 0);
    Eq(new BookmarkStore().Items.Count, 0);
});
Test("yer imi ekle/kaldır ve kalıcılık", () =>
{
    CleanData();
    var b = new BookmarkStore();
    True(b.Toggle("https://a.com/", "A"));
    True(b.Contains("https://a.com/"));
    Eq(new BookmarkStore().Items.Count, 1);
    False(b.Toggle("https://a.com/", "A"));
    Eq(new BookmarkStore().Items.Count, 0);
});
Test("geçmiş: ardışık aynı adres tekrarlanmaz, başlık güncellenir, sınır uygulanır", () =>
{
    CleanData();
    var h = new HistoryStore();
    h.Add("https://a.com/", "");
    h.Add("https://a.com/", "Başlık");
    Eq(h.Items.Count, 1); Eq(h.Items[0].Title, "Başlık");
    h.UpdateTitle("https://a.com/", "Yeni");
    Eq(h.Items[0].Title, "Yeni");
    for (var i = 0; i < 5200; i++) h.Add($"https://s.com/{i}", "x");
    Eq(h.Items.Count, 5000);
    Eq(h.Items[0].Url, "https://s.com/5199");
    h.Flush();
    Eq(new HistoryStore().Items.Count, 5000);
    h.Clear();
    Eq(new HistoryStore().Items.Count, 0);
});
Test("eski ad (Tarayici) veri klasörü ilk açılışta Vetra'ya taşınır, içerik korunur", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "vetra-mig-" + Guid.NewGuid().ToString("N"));
    try
    {
        var legacy = Path.Combine(root, "Tarayici");
        Directory.CreateDirectory(Path.Combine(legacy, "alt"));
        File.WriteAllText(Path.Combine(legacy, "history.json"), "[]");
        File.WriteAllText(Path.Combine(legacy, "alt", "x.txt"), "x");

        var folder = AppData.ResolveFolder(root, null);
        Eq(folder, Path.Combine(root, "Vetra"));
        True(File.Exists(Path.Combine(folder, "history.json")) && File.Exists(Path.Combine(folder, "alt", "x.txt")), "dosyalar taşınmalı");
        False(Directory.Exists(legacy), "eski klasör kalmamalı");
        Eq(AppData.ResolveFolder(root, null), folder); // ikinci çağrı aynı yeri verir, bir şeyi bozmaz
    }
    finally { try { Directory.Delete(root, true); } catch { } }
});
Test("veri klasörü: özel yol önceliklidir; ikisi de varsa Vetra seçilir ve eskiye dokunulmaz; hiçbiri yoksa oluşturulmaz", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "vetra-mig-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(root);
        Eq(AppData.ResolveFolder(root, "C:/ozel/yol"), "C:/ozel/yol");
        Eq(AppData.ResolveFolder(root, ""), Path.Combine(root, "Vetra"));
        False(Directory.Exists(Path.Combine(root, "Vetra")), "yalnızca yol hesaplanır, klasör oluşturulmaz");

        Directory.CreateDirectory(Path.Combine(root, "Vetra"));
        Directory.CreateDirectory(Path.Combine(root, "Tarayici"));
        File.WriteAllText(Path.Combine(root, "Tarayici", "history.json"), "[1]");
        Eq(AppData.ResolveFolder(root, null), Path.Combine(root, "Vetra"));
        True(File.Exists(Path.Combine(root, "Tarayici", "history.json")), "eski veri silinmemeli");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
});
Test("yazma sırasında .tmp dosyası kalmaz", () =>
{
    CleanData();
    new Prefs().Save();
    Eq(Directory.GetFiles(dataDir, "*.tmp").Length, 0);
});

// ------------------------------------------------------------------ Sonuç
try { Directory.Delete(dataDir, recursive: true); } catch { }
Console.WriteLine();
Console.WriteLine(failures.Count == 0
    ? $"TÜMÜ GEÇTİ ({passed} test)"
    : $"{failures.Count} TEST BAŞARISIZ, {passed} geçti: {string.Join(", ", failures)}");
return failures.Count == 0 ? 0 : 1;
