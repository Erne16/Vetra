using System.IO;
using System.Text;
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
Test("site izinleri: varsayılan sor, engelle/izin ver saklanır, sor'a dönünce kayıt silinir, bozuk değer sor sayılır", () =>
{
    var p = new Prefs();
    Eq(p.GetPermission("camera"), "ask");
    p.SetPermission("camera", "block"); Eq(p.GetPermission("camera"), "block");
    p.SetPermission("camera", "allow"); Eq(p.GetPermission("camera"), "allow");
    p.SetPermission("camera", "ask"); Eq(p.GetPermission("camera"), "ask");
    False(p.SitePermissions.ContainsKey("camera"), "sor değeri kayıt bırakmamalı");
    p.SetPermission("geolocation", "herkes"); Eq(p.GetPermission("geolocation"), "ask");
    p.SitePermissions["microphone"] = "bozuk"; Eq(p.GetPermission("microphone"), "ask");
});
Test("ayarlar: varsayılanlar (açılışta sekmeler geri gelir, indirme uyarısı açık) ve kaydedip geri okuma", () =>
{
    CleanData();
    var d = new Prefs();
    Eq(d.StartupMode, "restore"); True(d.WarnRiskyDownloads);
    var p = new Prefs { StartupMode = "newtab", WarnRiskyDownloads = false, SettingsVersion = 2 };
    p.SetPermission("notifications", "block");
    p.Save();
    var q = Prefs.Load();
    Eq(q.StartupMode, "newtab"); False(q.WarnRiskyDownloads); Eq(q.GetPermission("notifications"), "block");
    // Eski sürümden kalan ayar dosyası bir kez "sekmeleri geri getir"e geçirilir.
    new Prefs { StartupMode = "newtab", SettingsVersion = 0 }.Save();
    Eq(Prefs.Load().StartupMode, "restore"); Eq(Prefs.Load().SettingsVersion, 2);
});
Test("ayarlar: CopyFrom ile varsayılana sıfırlama tüm değerleri ve listeleri geri alır", () =>
{
    var p = new Prefs { BlockAds = false, SearchEngine = "bing", StartupMode = "newtab", ClearHistoryOnExit = true };
    p.SetDisabledFor("a.com", true); p.SetPermission("camera", "allow");
    p.CopyFrom(new Prefs());
    True(p.BlockAds); Eq(p.SearchEngine, "google"); Eq(p.StartupMode, "restore"); False(p.ClearHistoryOnExit);
    Eq(p.DisabledHosts.Count, 0); Eq(p.GetPermission("camera"), "ask");
    var other = new Prefs(); p.SetDisabledFor("b.com", true);
    Eq(other.DisabledHosts.Count, 0); // kopyalanan listeler paylaşılmamalı
});
Test("oturum kaydı: yaz/oku, boşaltma ve bozuk dosya", () =>
{
    CleanData();
    Eq(SessionStore.Load().Urls.Count, 0);
    SessionStore.Save(new[] { "https://a.com/", "https://b.com/x?y=1" }, 1);
    var s = SessionStore.Load();
    Eq(s.Urls.Count, 2); Eq(s.Urls[1], "https://b.com/x?y=1"); Eq(s.Selected, 1);
    SessionStore.Clear();
    Eq(SessionStore.Load().Urls.Count, 0);
    File.WriteAllText(Path.Combine(dataDir, "session.json"), "{ bozuk");
    Eq(SessionStore.Load().Urls.Count, 0);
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

// ------------------------------------------------------------------ Şifre kasası
Console.WriteLine("Şifre kasası");
var fastKdf = new KdfParams(64, 1, 1); // testler hızlı olsun; gerçek ayarlar aşağıda ayrıca denenir
string VaultFile(string name) => Path.Combine(dataDir, "vault_" + name + ".vetra");
PasswordVault FreshVault(string name)
{
    var path = VaultFile(name);
    foreach (var f in new[] { path, path + ".bak", path + ".tmp" }) if (File.Exists(f)) File.Delete(f);
    return new PasswordVault(path, fastKdf);
}

Test("kasa: oluştur, kaydet, kilitle, doğru parolayla aç; kayıtlar geri gelir", () =>
{
    var v = FreshVault("a");
    False(v.Exists);
    v.Create("ana-parola-1");
    True(v.Exists && v.IsUnlocked);
    v.Add(new VaultEntry { Origin = "https://ornek.com", Title = "Örnek", Username = "ali", Password = "p@ss-1", Notes = "not" });
    v.Add(new VaultEntry { Origin = "https://baska.org", Username = "veli", Password = "p@ss-2" });
    v.Lock();
    False(v.IsUnlocked);
    var v2 = new PasswordVault(VaultFile("a"), fastKdf);
    True(v2.TryUnlock("ana-parola-1"));
    Eq(v2.Entries.Count, 2);
    var e = v2.Entries.First(x => x.Username == "ali");
    Eq(e.Password, "p@ss-1"); Eq(e.Notes, "not"); Eq(e.Origin, "https://ornek.com");
});
Test("kasa: yanlış parola açmaz, kilitliyken kayıtlara erişim hata verir", () =>
{
    var v = FreshVault("b");
    v.Create("dogru"); v.Add(new VaultEntry { Origin = "https://a.com", Username = "u", Password = "x" }); v.Lock();
    var v2 = new PasswordVault(VaultFile("b"), fastKdf);
    False(v2.TryUnlock("yanlis")); False(v2.IsUnlocked);
    False(v2.TryUnlock("")); False(v2.TryUnlock("Dogru")); // büyük/küçük harf duyarlı
    bool threw = false; try { _ = v2.Entries; } catch (InvalidOperationException) { threw = true; }
    True(threw, "kilitliyken Entries hata vermeli");
    threw = false; try { v2.Add(new VaultEntry()); } catch (InvalidOperationException) { threw = true; }
    True(threw, "kilitliyken Add hata vermeli");
    True(v2.TryUnlock("dogru"));
});
Test("kasa: dosyada düz metin yok (kullanıcı adı, şifre, site, not)", () =>
{
    var v = FreshVault("c");
    v.Create("ana");
    v.Add(new VaultEntry { Origin = "https://gizlisite.example", Title = "GizliBaslik", Username = "gizli_kullanici_42", Password = "cok-gizli-sifre-99", Notes = "gizli-not-77" });
    v.Lock();
    var text = File.ReadAllText(VaultFile("c"));
    var bytes = File.ReadAllBytes(VaultFile("c"));
    foreach (var secret in new[] { "gizlisite", "GizliBaslik", "gizli_kullanici_42", "cok-gizli-sifre-99", "gizli-not-77" })
    {
        False(text.Contains(secret), "düz metin sızdı: " + secret);
        False(Encoding.UTF8.GetString(bytes).Contains(secret));
    }
});
Test("kasa: kurcalama algılanır (şifreli metin, etiket, tuz, nonce, Argon2 ayarları, biçim)", () =>
{
    var v = FreshVault("d"); v.Create("ana"); v.Add(new VaultEntry { Origin = "https://a.com", Username = "u", Password = "x" }); v.Lock();
    var original = File.ReadAllText(VaultFile("d"));

    string Mutate(string key, Func<System.Text.Json.Nodes.JsonNode, System.Text.Json.Nodes.JsonNode> change)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        node[key] = change(node[key]!);
        return node.ToJsonString();
    }
    string MutateP(string key, Func<System.Text.Json.Nodes.JsonNode, System.Text.Json.Nodes.JsonNode> change)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        node["Password"]![key] = change(node["Password"]![key]!);
        return node.ToJsonString();
    }
    string FlipB64(System.Text.Json.Nodes.JsonNode n)
    {
        var raw = Convert.FromBase64String((string)n!); raw[0] ^= 0x01; return Convert.ToBase64String(raw);
    }

    var cases = new Dictionary<string, string>
    {
        ["şifreli metin"] = Mutate("Ciphertext", n => FlipB64(n)),
        ["etiket"] = Mutate("Tag", n => FlipB64(n)),
        ["tuz"] = MutateP("Salt", n => FlipB64(n)),
        ["nonce"] = Mutate("Nonce", n => FlipB64(n)),
        ["sarılı anahtar"] = MutateP("Ciphertext", n => FlipB64(n)),
        ["sarma etiketi"] = MutateP("Tag", n => FlipB64(n)),
        ["sarma nonce"] = MutateP("Nonce", n => FlipB64(n)),
        ["yineleme"] = MutateP("Iterations", n => (int)n + 1),
        ["bellek"] = MutateP("MemoryKiB", n => (int)n + 8),
        ["paralellik"] = MutateP("Parallelism", n => (int)n + 1),
        ["sürüm"] = Mutate("Version", n => 3),
        ["biçim adı"] = Mutate("Format", n => "baska"),
        ["kdf adı"] = MutateP("Kdf", n => "pbkdf2"),
        ["bozuk json"] = "{ bozuk",
        ["boş dosya"] = "",
        ["saçma bellek"] = MutateP("MemoryKiB", n => 2000000000),
    };
    foreach (var (name, content) in cases)
    {
        File.WriteAllText(VaultFile("d"), content);
        False(new PasswordVault(VaultFile("d"), fastKdf).TryUnlock("ana"), "kurcalanmış dosya açıldı: " + name);
    }
    File.WriteAllText(VaultFile("d"), original);
    True(new PasswordVault(VaultFile("d"), fastKdf).TryUnlock("ana"), "orijinal dosya açılmalı");
});
Test("kasa: her kaydetmede yeni nonce, şifreli metin değişir", () =>
{
    var v = FreshVault("e"); v.Create("ana");
    var json1 = File.ReadAllText(VaultFile("e"));
    v.Add(new VaultEntry { Origin = "https://a.com", Username = "u", Password = "x" });
    v.Remove(v.Entries[0].Id);
    var json2 = File.ReadAllText(VaultFile("e"));
    var n1 = System.Text.Json.Nodes.JsonNode.Parse(json1)!["Nonce"]!.ToString();
    var n2 = System.Text.Json.Nodes.JsonNode.Parse(json2)!["Nonce"]!.ToString();
    True(n1 != n2, "nonce tekrarlandı");
});
Test("kasa: Create var olan kasanın üzerine yazmaz", () =>
{
    var v = FreshVault("f"); v.Create("ana"); v.Lock();
    var v2 = new PasswordVault(VaultFile("f"), fastKdf);
    bool threw = false; try { v2.Create("baska"); } catch (InvalidOperationException) { threw = true; }
    True(threw);
    True(new PasswordVault(VaultFile("f"), fastKdf).TryUnlock("ana"), "eski kasa bozulmamalı");
});
Test("kasa: kayıt ekle/güncelle/sil kalıcıdır; AddOrUpdate aynı kaynak+kullanıcıyı günceller", () =>
{
    var v = FreshVault("g"); v.Create("ana");
    True(v.AddOrUpdate("https://a.com", "ali", "1")); False(v.AddOrUpdate("https://a.com", "ali", "2"));
    True(v.AddOrUpdate("https://a.com", "veli", "3")); True(v.AddOrUpdate("https://B.com", "ali", "4"));
    Eq(v.Entries.Count, 3);
    var id = v.Entries.First(e => e.Username == "veli").Id;
    var edit = v.Entries.First(e => e.Id == id).Clone(); edit.Password = "yeni"; v.Update(edit);
    True(v.Remove(v.Entries.First(e => e.Origin == "https://b.com").Id)); False(v.Remove("yok"));
    v.Lock();
    var v2 = new PasswordVault(VaultFile("g"), fastKdf); True(v2.TryUnlock("ana"));
    Eq(v2.Entries.Count, 2);
    Eq(v2.Entries.First(e => e.Username == "ali").Password, "2");
    Eq(v2.Entries.First(e => e.Id == id).Password, "yeni");
});
Test("kasa: FindForOrigin yalnızca birebir aynı kaynakta eşleşir (şema, alan adı, port)", () =>
{
    var v = FreshVault("h"); v.Create("ana");
    v.AddOrUpdate("https://ornek.com", "a", "1"); v.AddOrUpdate("https://ornek.com:8443", "b", "2");
    v.AddOrUpdate("http://ornek.com", "c", "3"); v.AddOrUpdate("https://alt.ornek.com", "d", "4");
    Eq(v.FindForOrigin("https://ornek.com").Count, 1);
    Eq(v.FindForOrigin("https://ORNEK.com").Count, 1);
    Eq(v.FindForOrigin("https://ornek.com:8443").Single().Username, "b");
    Eq(v.FindForOrigin("http://ornek.com").Single().Username, "c");
    Eq(v.FindForOrigin("https://ornek.com.evil.com").Count, 0);
    Eq(v.FindForOrigin("https://evilornek.com").Count, 0);
    Eq(v.FindForOrigin("").Count, 0);
});
Test("kasa: ana parola değişir, eski parola geçersiz olur, yanlış eski parola reddedilir", () =>
{
    var v = FreshVault("i"); v.Create("eski"); v.AddOrUpdate("https://a.com", "u", "x");
    False(v.ChangeMasterPassword("yanlis", "yeni"));
    True(v.ChangeMasterPassword("eski", "yeni")); v.Lock();
    var v2 = new PasswordVault(VaultFile("i"), fastKdf);
    False(v2.TryUnlock("eski")); True(v2.TryUnlock("yeni")); Eq(v2.Entries.Single().Password, "x");
});
Test("kasa: Unicode parola normalleştirilir (birleşik/ayrık ö aynı parola)", () =>
{
    var composed = "p" + (char)0x00F6 + "rt1";          // ö tek karakter
    var decomposed = "po" + (char)0x0308 + "rt1";       // o + birleştirici nokta
    var v = FreshVault("j"); v.Create(composed); v.Lock();
    True(new PasswordVault(VaultFile("j"), fastKdf).TryUnlock(decomposed));
});
Test("kasa: şifreli yedek aynı ana parolayla açılır, düz metin içermez", () =>
{
    var v = FreshVault("k"); v.Create("ana"); v.AddOrUpdate("https://a.com", "yedek_kullanici", "yedek-sifre-123");
    var backup = Path.Combine(dataDir, "yedek.vetra");
    v.ExportEncrypted(backup);
    False(File.ReadAllText(backup).Contains("yedek-sifre-123"));
    var restored = new PasswordVault(backup, fastKdf);
    True(restored.TryUnlock("ana")); Eq(restored.Entries.Single().Password, "yedek-sifre-123");
});
Test("kasa: Argon2id gerçek ayarlarla yavaştır (deneme başına ~0,1-5 sn), kaçınılmaz olarak tuzlu", () =>
{
    var path = Path.Combine(dataDir, "vault_real.vetra");
    foreach (var f in new[] { path, path + ".bak" }) if (File.Exists(f)) File.Delete(f);
    var v = new PasswordVault(path); // varsayılan (güçlü) ayarlar
    var sw = System.Diagnostics.Stopwatch.StartNew(); v.Create("ana"); var create = sw.ElapsedMilliseconds; v.Lock();
    sw.Restart(); True(new PasswordVault(path).TryUnlock("ana")); var unlock = sw.ElapsedMilliseconds;
    sw.Restart(); False(new PasswordVault(path).TryUnlock("yanlis")); var wrong = sw.ElapsedMilliseconds;
    Console.WriteLine($"        oluşturma {create} ms, doğru parola {unlock} ms, yanlış parola {wrong} ms (Argon2id 128 MiB, 3 tur)");
    True(wrong > 80, "çok hızlı: kaba kuvvet denemesi ucuz olurdu");
    True(unlock < 8000, "çok yavaş");
    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
    var pw = node["Password"]!;
    Eq((int)pw["MemoryKiB"]!, 131072); Eq((int)pw["Iterations"]!, 3); Eq((int)pw["Parallelism"]!, 2);
    var v2 = new PasswordVault(path + "2"); v2.Create("ana"); // aynı parola, farklı tuz
    True(pw["Salt"]!.ToString() != System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path + "2"))!["Password"]!["Salt"]!.ToString(), "tuz tekrarlandı");
    File.Delete(path + "2");
});

// ---- CSV
Test("CSV: Chrome biçimi (tırnak, virgül, satır sonu, iki tırnak, BOM) doğru okunur", () =>
{
    var csv = "﻿name,url,username,password,note\r\n" +
              "ornek.com,https://ornek.com/giris,ali,\"p,a\"\"s\"\"s\",\"satir1\nsatir2\"\r\n" +
              "baska,https://baska.org,veli,sifre2,\r\n";
    var rows = VaultCsv.Parse(csv);
    Eq(rows.Count, 2);
    Eq(rows[0].Name, "ornek.com"); Eq(rows[0].Url, "https://ornek.com/giris"); Eq(rows[0].Username, "ali");
    Eq(rows[0].Password, "p,a\"s\"s"); Eq(rows[0].Note, "satir1\nsatir2");
    Eq(rows[1].Password, "sifre2"); Eq(rows[1].Note, "");
});
Test("CSV: Firefox başlıkları, Edge (not sütunu yok) ve sırası farklı sütunlar", () =>
{
    var ff = "\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\"\r\n\"https://a.com\",\"u1\",\"p1\",\"\",\"https://a.com\",\"{x}\"\r\n";
    Eq(VaultCsv.Parse(ff).Single().Password, "p1");
    var edge = "name,url,username,password\r\nsite,https://b.com,u2,p2\r\n";
    Eq(VaultCsv.Parse(edge).Single().Username, "u2");
    var shuffled = "password,username,url\r\np3,u3,https://c.com\r\n";
    var r = VaultCsv.Parse(shuffled).Single(); Eq(r.Url, "https://c.com"); Eq(r.Password, "p3");
});
Test("CSV: parola dışa aktarması olmayan ya da bozuk içerik çökertmez", () =>
{
    Eq(VaultCsv.Parse("").Count, 0);
    Eq(VaultCsv.Parse("a,b,c\r\n1,2,3\r\n").Count, 0);
    Eq(VaultCsv.Parse("name,url,username,password\r\n\"kapanmayan,https://a.com,u,p").Count, 1); // kapanmayan tırnak: yine de sonlanır
    Eq(VaultCsv.Parse("name,url,username,password\r\nx").Count, 1);
    Eq(VaultCsv.Parse("\r\n\r\n\r\n").Count, 0);
});
Test("CSV: yaz → oku gidiş dönüş aynı veriyi verir (özel karakterlerle)", () =>
{
    var entries = new[]
    {
        new VaultEntry { Title = "A, B", Origin = "https://a.com", Username = "ali\"x", Password = "p,1\"2\r\n3", Notes = "n\nm" },
        new VaultEntry { Title = "", Origin = "https://b.com", Username = "", Password = "düz" },
    };
    var rows = VaultCsv.Parse(VaultCsv.Write(entries));
    Eq(rows.Count, 2);
    Eq(rows[0].Name, "A, B"); Eq(rows[0].Username, "ali\"x"); Eq(rows[0].Password, "p,1\"2\r\n3"); Eq(rows[0].Note, "n\nm");
    Eq(rows[1].Password, "düz");
});
Test("kasa: CSV içe aktarma (eklenen/güncellenen/atlanan) ve dışa aktarma gidiş dönüşü", () =>
{
    var v = FreshVault("l"); v.Create("ana");
    v.AddOrUpdate("https://a.com", "ali", "eski");
    var csv = Path.Combine(dataDir, "giris.csv");
    File.WriteAllText(csv, "name,url,username,password,note\r\n" +
        "a,https://a.com/login,ali,yeni,\r\n" +        // aynı kaynak+kullanıcı: güncelle
        "b,https://b.com,veli,sifre,not\r\n" +          // ekle
        "c,https://c.com,hic,,\r\n" +                   // şifresiz: atla
        "d,https://b.com,veli,sifre,\r\n");             // zaten var, aynı şifre: atla
    var (added, updated, skipped) = v.ImportCsv(csv);
    Eq(added, 1); Eq(updated, 1); Eq(skipped, 2);
    Eq(v.Entries.Count, 2);
    var outCsv = Path.Combine(dataDir, "cikis.csv"); v.ExportCsv(outCsv);
    var again = VaultCsv.Parse(File.ReadAllText(outCsv));
    True(again.Any(r => r.Username == "ali" && r.Password == "yeni") && again.Any(r => r.Username == "veli" && r.Password == "sifre"));
});

// ---- Üretici ve analiz
Test("üretici: uzunluk, her seçili tür en az bir kez, karışabilen karakter yok, tekrar etmez", () =>
{
    var seen = new HashSet<string>();
    for (var i = 0; i < 500; i++)
    {
        var p = PasswordTools.Generate(20);
        Eq(p.Length, 20);
        True(p.Any(char.IsLower) && p.Any(char.IsUpper) && p.Any(char.IsDigit) && p.Any(c => !char.IsLetterOrDigit(c)), "tür eksik: " + p);
        False(p.IndexOfAny(new[] { 'l', 'I', 'O', '0', '1' }) >= 0, "karışabilen karakter: " + p);
        True(seen.Add(p), "aynı parola tekrar üretildi");
    }
    Eq(PasswordTools.Generate(5, symbols: false).Length, 5);
    True(PasswordTools.Generate(12, lower: false, upper: false, symbols: false).All(char.IsDigit));
    True(PasswordTools.Generate(12, upper: false, digits: false, symbols: false).All(char.IsLower));
    Eq(PasswordTools.Generate(1000).Length, 128); Eq(PasswordTools.Generate(1).Length >= 4, true);
});
Test("üretici: dağılım dengeli (her karakter yaklaşık eşit sıklıkta, belirgin sapma yok)", () =>
{
    var counts = new Dictionary<char, int>();
    for (var i = 0; i < 400; i++) foreach (var c in PasswordTools.Generate(24, symbols: false, upper: false, digits: false)) counts[c] = counts.GetValueOrDefault(c) + 1;
    var avg = counts.Values.Average();
    True(counts.Values.All(c => c > avg * 0.7 && c < avg * 1.3), "dağılım dengesiz");
});
Test("analiz: parola gücü ve tekrar kullanılan şifreler", () =>
{
    Eq(PasswordTools.Strength(""), 0); Eq(PasswordTools.Strength("aaaaaaaaaaaa"), 0); True(PasswordTools.Strength("abc") <= 1);
    True(PasswordTools.Strength("Tr0ub4dor&3xYz") >= 2); Eq(PasswordTools.Strength(PasswordTools.Generate(24)), 4);
    var a = new VaultEntry { Password = "ayni" }; var b = new VaultEntry { Password = "ayni" }; var c2 = new VaultEntry { Password = "farkli" };
    var reused = PasswordTools.FindReused(new[] { a, b, c2 });
    True(reused.Contains(a.Id) && reused.Contains(b.Id) && !reused.Contains(c2.Id));
});
Test("kaynak (origin) üretimi: yalnızca http(s), alan adı küçük harf, varsayılan port atılır", () =>
{
    Eq(VaultEntry.OriginOf("https://Ornek.COM/yol?x=1#f"), "https://ornek.com");
    Eq(VaultEntry.OriginOf("https://ornek.com:443/a"), "https://ornek.com");
    Eq(VaultEntry.OriginOf("http://ornek.com:8080/a"), "http://ornek.com:8080");
    Eq(VaultEntry.OriginOf("ftp://ornek.com"), ""); Eq(VaultEntry.OriginOf("javascript:alert(1)"), "");
    Eq(VaultEntry.OriginOf(""), ""); Eq(VaultEntry.OriginOf(null), ""); Eq(VaultEntry.OriginOf("not a url"), "");
    Eq(VaultEntry.OriginOf("https://user:pass@ornek.com/"), "https://ornek.com");
});

Test("çerez kasası: şifrele-aç gidiş dönüş, düz metin dosyada görünmez", () =>
{
    var f = Path.Combine(dataDir, "c1.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var list = new List<StoredCookie> { new() { Name = "sid", Value = "GIZLI-OTURUM-DEGERI", Domain = ".ornek.com", Path = "/", Expires = 4102444800, Secure = true, HttpOnly = true, SameSite = "Strict" },
                                        new() { Name = "t", Value = "x", Domain = "a.com" } };
    CookieVault.Save(f, key, list);
    var raw = File.ReadAllText(f); False(raw.Contains("GIZLI-OTURUM-DEGERI")); False(raw.Contains("ornek.com")); False(raw.Contains("Strict")); // kısa dizgiler rastgele base64 içinde tesadüfen geçebilir, bu yüzden yalnızca uzun/ayırt edici olanlar denenir
    var back = CookieVault.Load(f, key); True(back is not null); Eq(back!.Count, 2);
    Eq(back[0].Value, "GIZLI-OTURUM-DEGERI"); Eq(back[0].Domain, ".ornek.com"); True(back[0].Secure && back[0].HttpOnly); Eq(back[0].SameSite, "Strict"); True(back[1].Expires is null);
});
Test("çerez kasası: yanlış anahtar, kurcalama ve bozuk dosya açılmaz", () =>
{
    var f = Path.Combine(dataDir, "c2.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    CookieVault.Save(f, key, new List<StoredCookie> { new() { Name = "a", Value = "b", Domain = "x.com" } });
    True(CookieVault.Load(f, System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)) is null);
    var raw = File.ReadAllText(f); var i = raw.IndexOf("Ciphertext") + 16;
    var chars = raw.ToCharArray(); chars[i] = chars[i] == 'A' ? 'B' : 'A'; File.WriteAllText(f, new string(chars));
    True(CookieVault.Load(f, key) is null);
    File.WriteAllText(f, "{ bozuk"); True(CookieVault.Load(f, key) is null);
    True(CookieVault.Load(Path.Combine(dataDir, "yok.vetra"), key) is null);
});
Test("çerez kasası: aynı veri iki kez farklı şifreli metin üretir (nonce)", () =>
{
    var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32); var l = new List<StoredCookie> { new() { Name = "a", Value = "b", Domain = "x" } };
    var f1 = Path.Combine(dataDir, "c3a.vetra"); var f2 = Path.Combine(dataDir, "c3b.vetra");
    CookieVault.Save(f1, key, l); CookieVault.Save(f2, key, l); True(File.ReadAllText(f1) != File.ReadAllText(f2));
});
Test("çerez kasası: süresi dolanlar ayıklanır, kasa alt anahtarı kasaya bağlıdır", () =>
{
    var now = DateTimeOffset.UtcNow;
    var kept = CookieVault.DropExpired(new[] { new StoredCookie { Name = "eski", Expires = now.ToUnixTimeSeconds() - 5 }, new StoredCookie { Name = "oturum" }, new StoredCookie { Name = "yeni", Expires = now.ToUnixTimeSeconds() + 999 } }, now);
    Eq(kept.Count, 2); True(kept.All(c => c.Name != "eski"));
    var vf = Path.Combine(dataDir, "sub.vetra"); var v = new PasswordVault(vf, new KdfParams(8192, 1, 1)); v.Create("ana-parola-1");
    var k1 = v.DeriveSubKey(CookieVault.KeyPurpose); Eq(k1.Length, 32); True(!k1.SequenceEqual(v.DeriveSubKey("baska-amac")));
    v.Lock(); var v2 = new PasswordVault(vf); True(v2.TryUnlock("ana-parola-1")); True(k1.SequenceEqual(v2.DeriveSubKey(CookieVault.KeyPurpose)));
    var v3 = new PasswordVault(Path.Combine(dataDir, "sub2.vetra"), new KdfParams(8192, 1, 1)); v3.Create("ana-parola-1");
    True(!k1.SequenceEqual(v3.DeriveSubKey(CookieVault.KeyPurpose))); // aynı parola, farklı tuz: farklı anahtar
    var threw = false; try { new PasswordVault(Path.Combine(dataDir, "sub3.vetra")).DeriveSubKey("x"); } catch (InvalidOperationException) { threw = true; }
    True(threw, "kilitliyken alt anahtar verilmemeli");
});

Test("kasa: anahtarla açma (Windows yolu); ana parola değişince anahtar yenilenir ve .bak silinir", () =>
{
    var f = Path.Combine(dataDir, "hello.vetra"); var v = new PasswordVault(f, new KdfParams(8192, 1, 1)); v.Create("ana-parola-1");
    v.Add(new VaultEntry { Origin = "https://a.com", Username = "u", Password = "p" });
    True(File.Exists(f + ".bak")); // Add sırasında oluşmuş yedek
    var key = v.CopyKeyForSealing(); Eq(key.Length, 32); v.Lock();
    var v2 = new PasswordVault(f); False(v2.TryUnlockWithKey(new byte[32])); False(v2.IsUnlocked);
    False(v2.TryUnlockWithKey(new byte[5]));
    byte[]? rotatedOld = null, rotatedNew = null;
    v2.KeyRotated += (o, n) => { rotatedOld = (byte[])o.Clone(); rotatedNew = (byte[])n.Clone(); };
    True(v2.TryUnlockWithKey(key)); Eq(v2.Entries.Count, 1); Eq(v2.Entries[0].Password, "p");
    True(v2.ChangeMasterPassword("ana-parola-1", "yeni-parola-22"));
    True(rotatedOld is not null && rotatedOld.SequenceEqual(key));
    True(rotatedNew is not null && !rotatedNew.SequenceEqual(key));
    False(File.Exists(f + ".bak"), "ana parola değişince eski .bak silinmeli");
    v2.Lock(); var v3 = new PasswordVault(f);
    False(v3.TryUnlockWithKey(key), "eski anahtar yeni dosyayı açmamalı");
    True(v3.TryUnlockWithKey(rotatedNew!), "yeni anahtarla açılmalı"); v3.Lock();
    False(v3.TryUnlock("ana-parola-1")); True(v3.TryUnlock("yeni-parola-22"));
});
Test("kasa: SetPassword ve RemovePassword eski .bak dosyasını temizler", () =>
{
    var f = Path.Combine(dataDir, "bakclean.vetra"); var v = new PasswordVault(f, new KdfParams(8192, 1, 1));
    v.BeginCreate(); v.FinishCreate();
    v.Add(new VaultEntry { Origin = "https://x.com", Username = "u", Password = "p" });
    True(File.Exists(f + ".bak"));
    v.SetPassword("parola-ekle-1");
    False(File.Exists(f + ".bak"));
    v.Add(new VaultEntry { Origin = "https://y.com", Username = "u", Password = "p2" });
    True(File.Exists(f + ".bak"));
    v.RemovePassword();
    False(File.Exists(f + ".bak"));
});
Test("uzantılar: manifest.json olmayan CRX artığı silinir ve izinler doğru okunur", () =>
{
    using var ms = new MemoryStream();
    using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
    {
        var e = zip.CreateEntry("dummy.txt");
        using var w = new StreamWriter(e.Open());
        w.Write("yok");
    }
    var zipBytes = ms.ToArray();
    var crx = new byte[12 + zipBytes.Length];
    crx[0] = (byte)'C'; crx[1] = (byte)'r'; crx[2] = (byte)'2'; crx[3] = (byte)'4';
    BitConverter.GetBytes(3u).CopyTo(crx, 4);
    BitConverter.GetBytes(0u).CopyTo(crx, 8);
    Buffer.BlockCopy(zipBytes, 0, crx, 12, zipBytes.Length);

    var badDir = Path.Combine(dataDir, "bad-crx");
    var threw = false;
    try { Extensions.ExtractCrx(crx, badDir); } catch (InvalidDataException) { threw = true; }
    True(threw, "manifest.json yoksa hata fırlatılmalı");
    False(Directory.Exists(badDir), "başarısız CRX açımından sonra yarım klasör kalmamalı");

    var goodDir = Path.Combine(dataDir, "good-ext");
    Directory.CreateDirectory(goodDir);
    File.WriteAllText(Path.Combine(goodDir, "manifest.json"), """
        {
          "name": "Test Uzantı",
          "permissions": ["storage", "tabs", "storage"],
          "host_permissions": ["https://*.example.com/*", "tabs"]
        }
        """);
    var (name, perms) = Extensions.ReadManifestInfo(goodDir);
    Eq(name, "Test Uzantı");
    Eq(perms.Count, 3);
    True(perms.Contains("storage") && perms.Contains("tabs") && perms.Contains("https://*.example.com/*"));

    var corruptDir = Path.Combine(dataDir, "corrupt-ext");
    Directory.CreateDirectory(corruptDir);
    File.WriteAllText(Path.Combine(corruptDir, "manifest.json"), "{ bozuk");
    var (cname, cperms) = Extensions.ReadManifestInfo(corruptDir);
    Eq(cname, "corrupt-ext");
    Eq(cperms.Count, 0);
});
Test("kilit açma bekleme sayacı (UnlockThrottle): 3. hatada gecikme başlar, sıfırlanınca kalkar", () =>
{
    var throttle = new UnlockThrottle();
    var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    Eq(throttle.RetryRemaining(t0), TimeSpan.Zero);
    throttle.RecordFailure(t0);
    throttle.RecordFailure(t0);
    Eq(throttle.RetryRemaining(t0), TimeSpan.Zero);
    throttle.RecordFailure(t0);
    True(throttle.RetryRemaining(t0) >= TimeSpan.FromSeconds(1));
    Eq(throttle.RetryRemaining(t0.AddSeconds(2)), TimeSpan.Zero);
    throttle.RecordFailure(t0);
    True(throttle.RetryRemaining(t0) >= TimeSpan.FromSeconds(2));
    throttle.Reset();
    Eq(throttle.RetryRemaining(t0), TimeSpan.Zero);
});
Test("kasa: ana parolasız (yalnızca Windows) oluşturma, sonradan parola ekleme ve kaldırma", () =>
{
    var f = Path.Combine(dataDir, "pinonly.vetra"); var v = new PasswordVault(f, new KdfParams(8192, 1, 1));
    v.BeginCreate(); False(v.Exists); // Windows kaydı bitmeden dosya yazılmaz
    var key = v.CopyKeyForSealing(); v.FinishCreate(); True(v.Exists); False(v.HasPassword);
    v.Add(new VaultEntry { Origin = "https://b.com", Username = "x", Password = "GIZLI-Q" });
    False(File.ReadAllText(f).Contains("GIZLI-Q"));
    v.Lock(); False(v.HasPassword);
    var v2 = new PasswordVault(f); False(v2.TryUnlock("herhangi")); True(v2.TryUnlockWithKey(key)); Eq(v2.Entries[0].Password, "GIZLI-Q");
    v2.SetPassword("eklenen-parola-1"); True(v2.HasPassword); True(v2.VerifyMasterPassword("eklenen-parola-1")); v2.Lock();
    var v3 = new PasswordVault(f); True(v3.HasPassword); True(v3.TryUnlock("eklenen-parola-1")); v3.RemovePassword(); v3.Lock();
    var v4 = new PasswordVault(f); False(v4.HasPassword); False(v4.TryUnlock("eklenen-parola-1")); True(v4.TryUnlockWithKey(key));
    // vazgeçilen oluşturma iz bırakmaz
    var g = Path.Combine(dataDir, "vazgec.vetra"); var w = new PasswordVault(g); w.BeginCreate(); w.Lock(); False(File.Exists(g));
});
Test("kasa: parolasız kasanın yedeği yalnızca yedek parolasıyla açılır", () =>
{
    var f = Path.Combine(dataDir, "yedekkaynak.vetra"); var v = new PasswordVault(f, new KdfParams(8192, 1, 1));
    v.BeginCreate(); v.FinishCreate(); v.Add(new VaultEntry { Origin = "https://c.com", Username = "y", Password = "z" });
    var threw = false; try { v.ExportEncrypted(Path.Combine(dataDir, "y0.vetra")); } catch (InvalidOperationException) { threw = true; }
    True(threw, "parolasız kasanın yedeği parolasız alınmamalı");
    var b = Path.Combine(dataDir, "y1.vetra"); v.ExportEncrypted(b, "yedek-parolasi-9");
    var r = new PasswordVault(b); True(r.TryUnlock("yedek-parolasi-9")); Eq(r.Entries[0].Password, "z");
});
Test("kasa: eski biçim (sürüm 1) ana parolayla açılır ve yeni biçime taşınır", () =>
{
    // Sürüm 1 dosyasını elle üret: anahtar = Argon2id(parola), AAD eski biçim.
    var f = Path.Combine(dataDir, "eski.vetra");
    var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
    var saltB64 = Convert.ToBase64String(salt);
    byte[] k;
    using (var argon = new Konscious.Security.Cryptography.Argon2id(System.Text.Encoding.UTF8.GetBytes("eski-parola-1")) { Salt = salt, MemorySize = 8192, Iterations = 1, DegreeOfParallelism = 1 })
        k = argon.GetBytes(32);
    var plain = System.Text.Encoding.UTF8.GetBytes("{\"Entries\":[{\"Id\":\"1\",\"Origin\":\"https://eski.com\",\"Username\":\"e\",\"Password\":\"ESKI-SIFRE\"}]}");
    var nonce = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12); var cipher = new byte[plain.Length]; var tag = new byte[16];
    using (var aes = new System.Security.Cryptography.AesGcm(k, 16))
        aes.Encrypt(nonce, plain, cipher, tag, System.Text.Encoding.UTF8.GetBytes($"vetra-vault|1|argon2id|8192|1|1|{saltB64}"));
    File.WriteAllText(f, System.Text.Json.JsonSerializer.Serialize(new { Format = "vetra-vault", Version = 1, Kdf = "argon2id", MemoryKiB = 8192, Iterations = 1, Parallelism = 1,
        Salt = saltB64, Nonce = Convert.ToBase64String(nonce), Ciphertext = Convert.ToBase64String(cipher), Tag = Convert.ToBase64String(tag) }));
    var v = new PasswordVault(f, new KdfParams(8192, 1, 1)); True(v.HasPassword);
    byte[]? rotatedOld = null, rotatedNew = null; v.KeyRotated += (o, n) => { rotatedOld = (byte[])o.Clone(); rotatedNew = (byte[])n.Clone(); };
    False(v.TryUnlockWithKey(k)); // eski biçim anahtarla açılmaz
    True(v.TryUnlock("eski-parola-1")); Eq(v.Entries[0].Password, "ESKI-SIFRE");
    True(rotatedOld is not null && rotatedOld.SequenceEqual(k)); True(rotatedNew is not null && !rotatedNew.SequenceEqual(k));
    True(File.ReadAllText(f).Contains("\"Version\": 2")); v.Lock();
    var v2 = new PasswordVault(f); True(v2.TryUnlock("eski-parola-1")); v2.Lock(); True(new PasswordVault(f).TryUnlockWithKey(rotatedNew!));
});

Test("güvenli yollar: yalnızca klasörün kesin altı, '..' ve benzer adlı kardeş klasör geçmez", () =>
{
    var root = Path.Combine(dataDir, "kok");
    True(SafePaths.IsStrictlyUnder(Path.Combine(root, "a", "b"), root));
    False(SafePaths.IsStrictlyUnder(root, root)); // klasörün kendisi
    False(SafePaths.IsStrictlyUnder(root + "Eski", root)); // "kok" ile "kokEski"
    False(SafePaths.IsStrictlyUnder(Path.Combine(root, "..", "baska"), root));
    False(SafePaths.IsStrictlyUnder(Path.Combine(root, "a", "..", "..", "x"), root));
    False(SafePaths.IsStrictlyUnder(null, root)); False(SafePaths.IsStrictlyUnder(root, ""));
    False(SafePaths.IsStandardDataFolder(Path.Combine(dataDir, "ozel"))); // VETRA_DATA gibi özel klasör silinmez
    True(SafePaths.IsStandardDataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vetra")));
    False(SafePaths.IsStandardDataFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));
});
Test("indirilen dosya: riskli türler (exe, betik, lnk, makro) uyarılır, düz dosyalar uyarılmaz", () =>
{
    foreach (var f in new[] { "a.exe", "B.PS1", "c.lnk", "d.url", "e.msi", "f.js", "g.docm", "h.CMD" }) True(SafePaths.IsRisky(f), f);
    foreach (var f in new[] { "a.pdf", "b.png", "c.zip", "d.txt", "e.mp4", "arsiv", "" }) False(SafePaths.IsRisky(f), f);
});
Test("arama önerisi: adres benzeri girdiler motora gönderilmez, normal aramalar gönderilir", () =>
{
    foreach (var s in new[] { "github.com", "sirket.local/panel", "192.168.1.1:8080", "localhost:3000", "https://x.com/a", "ornek.com/yol?x=1", "www.banka.com.tr" })
        True(Omnibox.IsAddressLike(s), s);
    foreach (var s in new[] { "hava durumu", "github", "kedi videoları", "nasıl yapılır", "", "a b.com" })
        False(Omnibox.IsAddressLike(s), s);
});
Test("uzantı paketi: zip bombası ve yol kaçırma reddedilir, geçerli paket açılır", () =>
{
    byte[] Crx(Action<System.IO.Compression.ZipArchive> fill)
    {
        using var zipStream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(zipStream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true)) fill(zip);
        var body = zipStream.ToArray();
        var header = new byte[12]; "Cr24"u8.ToArray().CopyTo(header, 0); BitConverter.GetBytes(3u).CopyTo(header, 4); BitConverter.GetBytes(0u).CopyTo(header, 8);
        return header.Concat(body).ToArray();
    }
    void Put(System.IO.Compression.ZipArchive z, string name, byte[] data)
    {
        using var s = z.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal).Open(); s.Write(data, 0, data.Length);
    }
    var good = Path.Combine(dataDir, "ext-iyi");
    Extensions.ExtractCrx(Crx(z => Put(z, "manifest.json", System.Text.Encoding.UTF8.GetBytes("{\"name\":\"t\",\"manifest_version\":3}"))), good);
    True(File.Exists(Path.Combine(good, "manifest.json")));

    var bomb = Path.Combine(dataDir, "ext-bomba");
    var threw = false;
    try { Extensions.ExtractCrx(Crx(z => { Put(z, "manifest.json", System.Text.Encoding.UTF8.GetBytes("{}")); Put(z, "buyuk.bin", new byte[320 * 1024 * 1024]); }), bomb); }
    catch (InvalidDataException) { threw = true; }
    True(threw, "zip bombası reddedilmeli"); False(Directory.Exists(bomb), "yarım klasör kalmamalı");

    var escape = Path.Combine(dataDir, "ext-kacis");
    threw = false;
    try { Extensions.ExtractCrx(Crx(z => { Put(z, "manifest.json", System.Text.Encoding.UTF8.GetBytes("{}")); Put(z, "../../kacti.txt", new byte[] { 1 }); }), escape); }
    catch (Exception) { threw = true; }
    True(threw, "klasör dışına yazma reddedilmeli"); False(File.Exists(Path.Combine(dataDir, "kacti.txt")));
});

// ------------------------------------------------------------------ Sonuç
try { Directory.Delete(dataDir, recursive: true); } catch { }
Console.WriteLine();
Console.WriteLine(failures.Count == 0
    ? $"TÜMÜ GEÇTİ ({passed} test)"
    : $"{failures.Count} TEST BAŞARISIZ, {passed} geçti: {string.Join(", ", failures)}");
return failures.Count == 0 ? 0 : 1;
