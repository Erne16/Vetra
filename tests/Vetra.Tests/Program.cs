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
                   "||y.test^$removeparam=a", "/regex[0-9]+/", "||z.test^$redirect=bilinmeyen.js", "||w.test^$document");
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

Test("$popup kuralları yalnızca açılır pencereye uygulanır; türsüz kural pencereyi engellemez", () =>
{
    var e = Engine("||reklam.com^$popup", "||izleyici.com^", "||ikisi.com^$popup,script", "@@||reklam.com/izinli^$popup");
    True(e.ShouldBlock("https://reklam.com/ac", "film.com", ResType.Popup)); False(e.ShouldBlock("https://reklam.com/a.js", "film.com", ResType.Script));
    False(e.ShouldBlock("https://izleyici.com/", "film.com", ResType.Popup)); True(e.ShouldBlock("https://izleyici.com/a.js", "film.com", ResType.Script));
    True(e.ShouldBlock("https://ikisi.com/", "film.com", ResType.Popup)); True(e.ShouldBlock("https://ikisi.com/x", "film.com", ResType.Script));
    False(e.ShouldBlock("https://ikisi.com/x.png", "film.com", ResType.Image)); False(e.ShouldBlock("https://reklam.com/izinli/1", "film.com", ResType.Popup));
});
Test("$important istisnayı aşar, $redirect boş yanıt adı verir, bilinmeyen yanıtlı kural atlanır", () =>
{
    var e = Engine("||ads.com/a.js$script,redirect=noop.js,domain=film.com,important", "||ads.com^", "@@||ads.com/a.js$script",
        "||cdn.com/ima3.js$script,redirect=google-ima.js", "$image,redirect-rule=1x1.gif,domain=tv.com", "||vid.com/r.mp4$media,redirect=noop-1s.mp4:100", "||vid.com/s.mp3$rewrite=abp-resource:blank-mp3,media");
    True(e.ShouldBlock("https://ads.com/a.js", "film.com", ResType.Script, out var r)); Eq(r, "noop.js");
    False(e.ShouldBlock("https://ads.com/a.js", "baska.com", ResType.Script, out r)); Eq(r, null);          // istisna geçerli
    True(e.ShouldBlock("https://ads.com/b.js", "film.com", ResType.Script, out r)); Eq(r, null);            // düz engelleme
    False(e.ShouldBlock("https://cdn.com/ima3.js", "film.com", ResType.Script));                            // karşılığı olmayan yanıt: dokunulmaz
    True(e.ShouldBlock("https://ads.com/x.gif", "tv.com", ResType.Image, out r)); Eq(r, "1x1.gif");
    False(e.ShouldBlock("https://tv.com/afis.jpg", "tv.com", ResType.Image));                               // redirect-rule tek başına engellemez
    True(e.ShouldBlock("https://vid.com/r.mp4", "tv.com", ResType.Media, out r)); Eq(r, "noop-1s.mp4");
    True(e.ShouldBlock("https://vid.com/s.mp3", "tv.com", ResType.Media, out r)); Eq(r, "blank-mp3");
    foreach (var name in new[] { "noop.js", "1x1.gif", "noop-1s.mp4", "googlesyndication_adsbygoogle.js" }) True(RequestStubs.Find(name) is not null, name);
    True(RequestStubs.Find("google-ima.js") is null); True(RequestStubs.Find(null) is null);
    var wav = RequestStubs.Find("noop-0.1s.mp3")!; Eq(wav.Mime, "audio/wav"); Eq(wav.Body.Length, 44 + 800);
});
Test("$generichide: o sitede genel gizleme kapanır, siteye özel gizleme sürer", () =>
{
    var e = Engine("@@||oyun.com^$generichide", "@@$generichide,domain=a.com|b.com", "||site.com^$generichide");
    True(e.SkipsGenericHiding("https://www.oyun.com/x")); True(e.SkipsGenericHiding("https://b.com/")); True(e.SkipsGenericHiding("https://x.a.com/"));
    False(e.SkipsGenericHiding("https://c.com/?a.com")); False(e.SkipsGenericHiding("https://site.com/")); False(e.SkipsGenericHiding("about:blank"));
    Eq(e.RuleCount, 0); False(e.ShouldBlock("https://site.com/a.js", "c.com", ResType.Script));             // hiçbir isteği engellemez ya da serbest bırakmaz
    var c = Cos("##.reklam", "oyun.com##.afis", "oyun.com##.reklam", "~c.com##.genel");
    Eq(c.BuildCss("oyun.com", generic: false), ".afis{display:none!important}\n.reklam{display:none!important}\n"); Eq(c.BuildCss("d.com", generic: false), "");
    True(c.BuildCss("oyun.com").Contains(".genel{"));
});

// ------------------------------------------------------------------ Siteye özel kural betikleri (##+js)
Console.WriteLine("Siteye özel kurallar (##+js)");
ScriptletRules Js(params string[] rules) { var s = new ScriptletRules(); s.Load(rules); return s; }
Test("+js değerleri: virgül, kaçış ve tırnaklar", () =>
{
    string P(string x) => string.Join('|', ScriptletRules.ParseArgs(x));
    Eq(P("set-constant, a.b, ''"), "set-constant|a.b|"); Eq(P("no-window-open-if, , 1"), "no-window-open-if||1"); Eq(P(""), "");
    Eq(P(@"nostif, /a{1\,3}\d/"), @"nostif|/a{1,3}\d/"); Eq(P("rmnt, script, '\"data-adm\"'"), "rmnt|script|\"data-adm\"");
    Eq(P("nosiif, .addClass('getir')"), "nosiif|.addClass('getir')"); Eq(P("ra, x, input[id=\"y\"]"), "ra|x|input[id=\"y\"]"); // ortadaki tırnak değerin parçasıdır
    Eq(P("acs, $, 'a, b'"), "acs|$|a, b"); Eq(P("acs, $, 'yarım"), "acs|$|'yarım");
});
Test("+js kuralları: siteye bağlanır, kısa adlar açılır, aynı kural bir kez saklanır", () =>
{
    var s = Js("a.com,b.*##+js(set, x.y, true)", "c.com##+js(set-constant, x.y, true)", @"/^tv\d+\.(com\|live)$/##+js(aopr, popns)", "a.com##.afis", "! yorum", "||a.com^");
    Eq(s.RuleCount, 2); Eq(s.SkippedCount, 0);
    True(s.Script.Contains("set-constant")); True(s.Script.Contains("(com|live)")); True(s.Script.Contains("abort-on-property-read"));
    False(s.Script.Contains("__DATA__")); False(s.Script.Contains("__ANY__")); Eq(Js("a.com##.x").Script, "");
});
Test("+js: tek bir bozuk satır diğer kuralları ve koruma betiğini durduramaz", () =>
{
    // .NET'in kabul edip JavaScript'in "geçersiz grup" dediği desenler alınmaz; kaçışlı ve köşeli parantez içindeki "(?" serbesttir.
    foreach (var bad in new[] { "(?i)^film", "(?m)a", "(?#x)a", "(?>a)b", "(?<ad>a)", "(?'q'a)", "(?i:a)b" }) { var b = Js($"/{bad}/##+js(aopr, a)"); True(b.RuleCount == 0, bad); }
    foreach (var good in new[] { @"^(?:www\.)?film\d+", "(?=a)a", "(?!b)a", "(?<=a)b", "(?<!a)b", @"\(?a", "[(?]a" }) { var g = Js($"/{good}/##+js(aopr, a)"); True(g.RuleCount == 1, good); }
    // Yer tutucunun adını taşıyan değer olduğu gibi veri kalır.
    var s = Js("a.com##+js(rmnt, script, __ANY__)", "a.com##+js(rmnt, script, __DATA__)", @"/^tv\d+/##+js(aopr, popns)");
    Eq(s.RuleCount, 3); True(s.Script.Contains("__ANY__")); True(s.Script.Contains("__DATA__"));
    var plain = Js("a.com##+js(rmnt, script, __XYZ__)", "a.com##+js(rmnt, script, __UVWX__)", @"/^tv\d+/##+js(aopr, popns)");
    Eq(s.Script.Replace("__ANY__", "__XYZ__").Replace("__DATA__", "__UVWX__"), plain.Script);
});
Test("+js güvenliği: site adı olmayan, tanınmayan ya da serbest değerli kurallar alınmaz", () =>
{
    foreach (var bad in new[]
    {
        "##+js(set-constant, a, true)", "~a.com##+js(set-constant, a, true)", "a.com##+js(trusted-set-cookie, a, b)", "a.com##+js(kod, alert)", "a.com##+js()",
        "a.com##+js(set-constant, a, alert(1))", "a.com##+js(set-constant, a, 99999)", "a.com##+js(set-constant, a[0]();, true)", "a.com##+js(set-constant, a)",
        "a.com##+js(set-cookie, oturum, calinti-deger)", "a.com##+js(set-cookie, a, 1, /, domain, kotu.com)", "a.com##+js(set-cookie, a;b, 1)",
        "a.com##+js(set-local-storage-item, rol, admin)", "a.com##+js(remove-attr, integrity, script)", "a.com##+js(ra, sandbox|x, iframe)",
        "a.com##+js(set-attr, a, href, 1)x", "a.com##+js(set-attr, a, onclick, 1)", "a.com##+js(set-attr, a, data-x, kotu)", "a.com##+js(aeld)", "a.com##+js(aeld, , )",
        "a.com##+js(nostif)", "a.com##+js(prevent-fetch)", "a.com##+js(json-prune, $.a[?(@.b)])", "/[/##+js(aopr, a)", "a b.com##+js(aopr, a)", "*##+js(aopr, a)", ".*##+js(aopr, a)",
    }) { var s = Js(bad); True(s.RuleCount == 0 && s.Script == "", bad); }
    foreach (var good in new[]
    {
        "a.com##+js(set-constant, a.b, noopFunc)", "a.com##+js(set, a, '')", "a.com##+js(set-cookie, GPC, 1, , reload, 1)", "a.com##+js(set-local-storage-item, /^x/, $remove$)",
        "a.com##+js(nowoif)", "a.com##+js(aeld, click)", "a.com##+js(aeld, , popup)", "a.com##+js(ra, style, body, stay)", "a.com##+js(nano-sib, sayac, *, 0.02)", "a.com##+js(json-prune, ads [].x.*, y)",
        "a.com##+js(set-attr, .p, data-ad, false)", "a.com##+js(rmnt, script, x)", "a.com##+js(acs, $, x)", "a.com##+js(no-xhr-if, /a|b/)",
    }) True(Js(good).RuleCount == 1, good);
});
Test("+js istisnası: #@#+js o sitede tek kuralı ya da hepsini kapatır; değişince haber verir", () =>
{
    var s = Js("a.com##+js(aopr, x)", "b.com##+js(aopr, y)", "alt.a.com#@#+js(aopr, x)", "c.b.com#@#+js()");
    True(s.Script.Contains("\\\"n\\\":{\\\"0\\\":[\\\"alt.a.com\\\",\\\"c.b.com\\\"],\\\"1\\\":[\\\"c.b.com\\\"]}"));
    var changes = 0; s.Changed += () => changes++;
    s.Load(new[] { "a.com##+js(aopr, x)" }); s.Load(new[] { "a.com##+js(aopr, x)", "! yorum" }); Eq(changes, 1); s.Load(Array.Empty<string>()); Eq(changes, 2); Eq(s.Script, "");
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

Test("posta ve reklam ağlarının bütün izleme ekleri silinir", () =>
{
    foreach (var p in "__hsfp __hssc __hstc __s _hsenc _openstat dclid fbclid gclid hsCtaTracking mc_eid mkt_tok ml_subscriber ml_subscriber_hash msclkid oly_anon_id oly_enc_id rb_clickid s_cid vero_conv vero_id wickedid yclid".Split(' '))
        Eq(UrlCleaner.Clean($"https://a.com/p?{p}=1&id=2"), "https://a.com/p?id=2");
});
Test("tıklamayı kaydeden ara sayfa atlanır, hedef de temizlenir", () =>
{
    const string want = "https://example.com/a?id=1", enc = "https%3A%2F%2Fexample.com%2Fa%3Fid%3D1%26fbclid%3Dz";
    foreach (var u in new[] { "https://l.facebook.com/l.php?u=" + enc + "&h=AT0", "https://l.instagram.com/?u=" + enc + "&e=x", "https://www.youtube.com/redirect?event=d&q=" + enc,
                 "https://out.reddit.com/t3_ab?url=" + enc + "&token=1", "https://duckduckgo.com/l/?uddg=" + enc + "&rut=1",
                 "https://www.bing.com/ck/a?!&&p=1&u=a1aHR0cHM6Ly9leGFtcGxlLmNvbS9hP2lkPTE&ntb=1" })
        Eq(UrlCleaner.Clean(u), want);
});
Test("ara sayfa: başka sayfalar, güvensiz ya da bozuk hedefler olduğu gibi kalır", () =>
{
    foreach (var u in new[] { "https://www.youtube.com/watch?v=1&q=https%3A%2F%2Fa.com", "https://l.facebook.com/l.php?u=javascript%3Aalert(1)", "https://l.facebook.com/l.php?h=1",
                 "https://l.facebook.com.kotu.com/l.php?u=https%3A%2F%2Fa.com", "https://www.bing.com/ck/a?u=a1!!!", "https://www.bing.com/search?q=https%3A%2F%2Fa.com",
                 "https://steamcommunity.com/linkfilter/?u=https%3A%2F%2Fa.com" })
        Eq(UrlCleaner.Clean(u), u);
});

// ------------------------------------------------------------------ Cihazın tanınması
Console.WriteLine("Cihazın tanınması");
Test("yazı tipleri: Windows'unkiler açık kalır, sonradan yüklenenler gizlenir", () =>
{
    var extra = InstalledFonts.Extra(new[] { "Arial", "Segoe UI Semibold", "Sitka Text", "Yu Gothic UI", "@SimSun", "Algerian", "algerian", "Arial Narrow", "Benim Fontum", "" });
    Eq(string.Join("|", extra), "Algerian|Arial Narrow|Benim Fontum");
    True(InstalledFonts.Read().Contains("Arial"), "yüklü yazı tipleri okunamadı");
});
Test("robot doğrulamasının işçilerine dokunulmaz, sitenin kendi işçilerine dokunulur", () =>
{
    foreach (var u in new[] { "blob:https://challenges.cloudflare.com/1-2", "https://newassets.hcaptcha.com/w.js", "https://www.google.com/recaptcha/api2/webworker.js", "blob:https://www.google.com/1" })
        True(FingerprintGuard.IsCaptcha(u), u);
    foreach (var u in new[] { "https://a.com/w.js", "blob:https://a.com/1", "https://hcaptcha.com.kotu.com/w.js", "https://www.google.com/w.js", "blob:null/1", "", null })
        False(FingerprintGuard.IsCaptcha(u));
});
Test("sayfa ve işçi betiği aynı anahtarı ve yazı tiplerini taşır, adlar betiği bozmaz", () =>
{
    var fonts = new[] { "Tuhaf \"Ad\" </script>" };
    var page = FingerprintGuard.PageScript(fonts); var worker = FingerprintGuard.WorkerScript("a.com", fonts);
    string Head(string s) => s.Split('\n').Single(l => l.Contains("var key = "));
    Eq(Head(page), Head(worker));
    False(page.Contains("</script>"));
    True(worker.Contains("})(\"a.com\");") && !worker.Contains("window."), "işçide pencere yoktur");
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
    Eq(Omnibox.Resolve("youtube"), "https://www.google.com/search?q=youtube");      // tek kelime: Brave/Chrome gibi arama yapılır
    Eq(Omnibox.Resolve("hdfilmcehennemi"), "https://www.google.com/search?q=hdfilmcehennemi");
    Eq(Omnibox.Resolve("youtube.com"), "https://youtube.com");
    // Gizli kısayol yoktur: "yt music" yazan YouTube'a değil arama motoruna gider.
    foreach (var q in new[] { "yt m", "gh vetra", "w harfi", "so what", "maps ankara" }) Eq(Omnibox.Resolve(q), "https://www.google.com/search?q=" + Uri.EscapeDataString(q));
    Eq(Omnibox.Resolve("yt"), "https://www.google.com/search?q=yt");
    Eq(Omnibox.Resolve("ytx kedi"), "https://www.google.com/search?q=ytx%20kedi");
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
Test("kalkan bir sitede kapatılınca www, mobil ve alt alanlarında da kapanır; başka siteler etkilenmez", () =>
{
    var p = new Prefs();
    p.SetDisabledFor("www.site.com.tr", true); Eq(p.DisabledHosts.Single(), "site.com.tr");
    foreach (var h in new[] { "site.com.tr", "WWW.site.com.tr", "m.site.com.tr", "haber.site.com.tr", "a.b.site.com.tr" }) True(p.IsDisabledFor(h), h);
    foreach (var h in new[] { "kotusite.com.tr", "com.tr", "site.com", "site.com.tr.kotu.com", "", null }) False(p.IsDisabledFor(h), h ?? "null");
    p.SetDisabledFor("haber.site.com.tr", true); Eq(p.DisabledHosts.Count, 1); // zaten kapsanıyor, daraltmaz
    p.SetDisabledFor("m.site.com.tr", false); Eq(p.DisabledHosts.Count, 0);   // aynı siteden açmak hepsini açar
    // Alt alanda kapatmak ana siteyi kapatmaz; sonra ana site kapatılırsa tek kayıt kalır.
    p.SetDisabledFor("oyun.site.com", true); False(p.IsDisabledFor("site.com")); True(p.IsDisabledFor("x.oyun.site.com"));
    p.SetDisabledFor("www.site.com", true); Eq(string.Join(",", p.DisabledHosts), "site.com");
    // Eski sürümün tam adla kaydettiği siteler de artık bütün siteyi kapsar.
    var old = new Prefs { DisabledHosts = { "www.eski.com" } }; True(old.IsDisabledFor("eski.com")); True(old.IsDisabledFor("www.eski.com"));
    old.SetDisabledFor("eski.com", false); Eq(old.DisabledHosts.Count, 0);
    // Ortak uzantılar ve kısa adlar yanlışlıkla genişlemez.
    Eq(Prefs.SiteScope("www.com.tr"), "www.com.tr"); Eq(Prefs.SiteScope("m.co.uk"), "m.co.uk"); Eq(Prefs.SiteScope("www.localhost"), "www.localhost");
    foreach (var h in new[] { "mobile.github.io", "m.web.app", "amp.pages.dev", "www.bel.tr", "m.blogspot.com" }) Eq(Prefs.SiteScope(h), h); // barındırma alanının tamamı kapanmaz
    Eq(Prefs.SiteScope("www.ankara.bel.tr"), "ankara.bel.tr"); Eq(ThirdParties.Registrable("a.ankara.bel.tr"), "ankara.bel.tr");
    Eq(Prefs.SiteScope("proje.github.io"), "proje.github.io"); Eq(Prefs.SiteScope("192.168.1.5"), "192.168.1.5"); Eq(Prefs.SiteScope("www.m.site.com"), "m.site.com");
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
    Eq(Prefs.Load().StartupMode, "restore"); Eq(Prefs.Load().SettingsVersion, 3);
    // 5 dakikalık eski uyutma varsayılanı bir kez uzatılır; kullanıcının seçtiği süre ve sonradan yaptığı seçim kalır.
    new Prefs { SleepTabsMinutes = 5, SettingsVersion = 2 }.Save(); Eq(Prefs.Load().SleepTabsMinutes, 120);
    new Prefs { SleepTabsMinutes = 30, SettingsVersion = 2 }.Save(); Eq(Prefs.Load().SleepTabsMinutes, 30);
    new Prefs { SleepTabsMinutes = 15, SettingsVersion = 3 }.Save(); Eq(Prefs.Load().SleepTabsMinutes, 15);
});
Test("varsayılan tarayıcı kaydı: kurulu Vetra eski kopyayı gösteren kaydı düzeltir, kayıt yoksa ya da kopya kurulu değilse dokunmaz", () =>
{
    const string installed = @"C:\Users\a\AppData\Local\Programs\Vetra\Vetra.exe", old = @"C:\kod\bin\Debug\Vetra.exe";
    Eq(BrowserRegistration.ExeOf($"\"{old}\" \"%1\""), old); Eq(BrowserRegistration.ExeOf(old + " %1"), old);
    True(BrowserRegistration.ExeOf(null) is null && BrowserRegistration.ExeOf("  ") is null && BrowserRegistration.ExeOf("\"yarım") is null);
    True(BrowserRegistration.NeedsRepair($"\"{old}\" \"%1\"", installed, installed));
    False(BrowserRegistration.NeedsRepair($"\"{installed.ToUpperInvariant()}\" \"%1\"", installed, installed));
    False(BrowserRegistration.NeedsRepair(null, installed, installed));
    False(BrowserRegistration.NeedsRepair($"\"{installed}\" \"%1\"", old, installed));
    Eq(BrowserRegistration.TargetExe(old, installed, true), installed); Eq(BrowserRegistration.TargetExe(old, installed, false), old);
});
Test("oturum: çalışırken kaydedilir; sırada kalan eski kayıt kapanışın son kaydının ve temizlemenin üzerine yazmaz", () =>
{
    CleanData();
    SessionTab T(string u) => new() { Url = u };
    SessionStore.SaveLater(new[] { T("https://a.example/") }, 0).Wait();
    Eq(SessionStore.Load().Urls.Count, 1);
    for (var i = 0; i < 40; i++)
    {
        var late = SessionStore.SaveLater(new[] { T("https://eski.example/" + i) }, 0);
        SessionStore.Save(new[] { T("https://son.example/"), T("https://b.example/") }, 1);
        late.Wait();
        Eq(SessionStore.Load().Urls[0], "https://son.example/");
    }
    var pending = SessionStore.SaveLater(new[] { T("https://gizlenecek.example/") }, 0);
    SessionStore.Clear(); pending.Wait();
    Eq(SessionStore.Load().Urls.Count, 0);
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
Test("veri klasörü geçişi: VetraCef ve Tarayici eski verisi Vetra'ya taşınır", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "vetra-mig-" + Guid.NewGuid().ToString("N"));
    try
    {
        var cefOld = Path.Combine(root, "VetraCef");
        Directory.CreateDirectory(cefOld);
        File.WriteAllText(Path.Combine(cefOld, "prefs.json"), "{\"Language\":\"en\"}");

        var folder = AppData.ResolveFolder(root, null);
        Eq(folder, Path.Combine(root, "Vetra"));
        True(File.Exists(Path.Combine(folder, "prefs.json")), "VetraCef verisi taşınmalı");
        False(Directory.Exists(cefOld), "taşınan VetraCef artık kalmamalı");
        Eq(AppData.ResolveFolder(root, null), folder);

        var root2 = Path.Combine(root, "r2");
        var legacy = Path.Combine(root2, "Tarayici");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "history.json"), "[]");
        var folder2 = AppData.ResolveFolder(root2, null);
        Eq(folder2, Path.Combine(root2, "Vetra"));
        True(File.Exists(Path.Combine(folder2, "history.json")), "Tarayici verisi taşınmalı");
    }
    finally { try { Directory.Delete(root, true); } catch { } }
});
Test("veri klasörü: özel yol önceliklidir ve hiçbiri yoksa klasör oluşturulmaz; DoH doğrulaması çalışır", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "vetra-mig-" + Guid.NewGuid().ToString("N"));
    try
    {
        Directory.CreateDirectory(root);
        Eq(AppData.ResolveFolder(root, "C:/ozel/yol"), "C:/ozel/yol");
        Eq(AppData.ResolveFolder(root, ""), Path.Combine(root, "Vetra"));
        False(Directory.Exists(Path.Combine(root, "Vetra")), "yalnızca yol hesaplanır, klasör oluşturulmaz");

        var p = new Prefs { DohMode = "quad9" };
        Eq(p.EffectiveDohTemplate(), "https://dns.quad9.net/dns-query");
        p.DohMode = "off";
        Eq(p.EffectiveDohTemplate(), "");
        Eq(Prefs.NormalizeDohTemplate("http://insecure.example/dns-query"), null);
        Eq(Prefs.NormalizeDohTemplate("https://dns.example.org/dns-query"), "https://dns.example.org/dns-query");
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
Test("şifre güncelleme: hangi kayda ait olduğu doğru bulunur, belirsizse sorulur, başka siteye karışmaz", () =>
{
    VaultEntry E(string o, string u, string p) => new() { Origin = o, Username = u, Password = p };
    var a = E("https://accounts.site.com", "ali@site.com", "eski"); var b = E("https://accounts.site.com", "veli@site.com", "v"); var other = E("https://baska.com", "ali@site.com", "x");
    PasswordMatch.Decision D(string o, string u, string p, params VaultEntry[] list) => PasswordMatch.Decide(list, o, u, p);
    var d = D("https://myaccount.site.com", "Ali@site.com", "yeni", other, b, a); Eq(d.Action, PasswordMatch.Action.Update); True(ReferenceEquals(d.Entry, a));
    Eq(D("https://accounts.site.com", "ali@site.com", "eski", a).Action, PasswordMatch.Action.None);
    d = D("https://myaccount.site.com", "", "yeni", a, other); Eq(d.Action, PasswordMatch.Action.Update); True(ReferenceEquals(d.Entry, a));
    d = D("https://myaccount.site.com", "", "yeni", a, b, other); Eq(d.Action, PasswordMatch.Action.Choose); Eq(d.Candidates.Count, 2);
    Eq(D("https://myaccount.site.com", "", "v", a, b).Action, PasswordMatch.Action.None);
    Eq(D("https://accounts.site.com", "ayşe", "1", a, b).Action, PasswordMatch.Action.Add); Eq(D("https://yeni.org", "", "1", a, b).Action, PasswordMatch.Action.Add);
    // Aynı adreste de kayıt varsa o değişir, kardeş adresteki değil.
    var here = E("https://myaccount.site.com", "ali@site.com", "e2"); True(ReferenceEquals(D("https://myaccount.site.com", "ali@site.com", "yeni", a, here).Entry, here));
    // Şifre değiştirme formu: eski şifre hesabı belli eder ve hatırlanan addan önce gelir; formda yazan ad ise ikisinden de önce.
    True(ReferenceEquals(PasswordMatch.Decide(new[] { a, b }, "https://myaccount.site.com", "", "yeni", "v", "ali@site.com").Entry, b));
    True(ReferenceEquals(PasswordMatch.Decide(new[] { a, b }, "https://myaccount.site.com", "ali@site.com", "yeni", "v").Entry, a));
    True(ReferenceEquals(PasswordMatch.Decide(new[] { a, b }, "https://myaccount.site.com", "", "yeni", "bilinmeyen", "ali@site.com").Entry, a));
    Eq(PasswordMatch.Decide(new[] { a, b }, "https://myaccount.site.com", "", "yeni", "", "can@site.com").Username, "can@site.com");
    True(PasswordMatch.SameSite("https://a.site.com.tr", "https://b.site.com.tr"));
    foreach (var (x, y) in new[] { ("https://ali.github.io", "https://veli.github.io"), ("https://a.com.ar", "https://b.com.ar"), ("https://a.com.tr", "https://b.com.tr"), ("http://a.site.com", "https://b.site.com"), ("https://site.com:8443", "https://site.com"), ("https://10.0.0.1", "https://10.0.0.2"), ("https://site.com.evil.com", "https://site.com"), ("", "") })
        False(PasswordMatch.SameSite(x, y), x + " ~ " + y);
    True(PasswordMatch.CanFill("https://www.site.com", "https://site.com")); True(PasswordMatch.CanFill("http://site.com", "http://site.com"));
    foreach (var (x, y) in new[] { ("https://accounts.site.com", "https://myaccount.site.com"), ("https://site.com", "https://login.site.com"), ("https://site.com", "http://site.com"), ("http://www.site.com", "http://site.com"), ("https://site.com", "https://www.site.com:444"), ("", "") })
        False(PasswordMatch.CanFill(x, y), x + " -> " + y);
});
Test("kasa: yalnızca şifre değiştirilince not ve doğrulama kodu kalır, yeni şifre dosyadan geri okunur", () =>
{
    var v = FreshVault("degis"); v.Create("ana"); var e = v.Add(new VaultEntry { Origin = "https://a.com", Username = "ali", Password = "eski", Notes = "not", TotpSecret = "JBSWY3DP" });
    True(v.ChangePassword(e.Id, "yeni")); False(v.ChangePassword("yok", "x")); v.Lock(); True(v.TryUnlock("ana"));
    var r = v.Entries.Single(); Eq(v.GetPassword(r.Id), "yeni"); Eq(r.Notes, "not"); Eq(r.TotpSecret, "JBSWY3DP");
});
Test("şifre önerisi: yazılan hesap, sonra en son kullanılan üstte; kullanım tarihi saklanır", () =>
{
    CleanData();
    var path = Path.Combine(dataDir, "son.vetra");
    var v = new PasswordVault(path, new KdfParams(8192, 1, 1));
    v.Create("deneme-parola-1");
    foreach (var u in new[] { "ali@x.com", "berk@x.com", "can@x.com" }) v.Add(new VaultEntry { Id = u[..1], Origin = "https://s.example", Username = u, Password = "p" + u[0] });
    string Names(string typed = "") => string.Concat(PasswordMatch.Order(v.FindForOrigin("https://s.example"), typed).Select(e => e.Id));
    Eq(Names(), "abc");                                  // hiç kullanılmadıysa eski sıra
    var modified = v.Entries.First(e => e.Id == "c").Modified;
    v.MarkUsed("c");
    Eq(Names(), "cab");
    Eq(v.Entries.First(e => e.Id == "c").Modified, modified);   // eşitlemede "değişti" sayılmasın
    Eq(Names("BERK@x.com"), "bca");                      // yazılan hesap, son kullanılandan önce gelir
    Eq(Names("al"), "acb");
    Eq(Names("baska@y.com"), "cab");
    v.MarkUsed("a");                                     // bir dakika geçmeden başka hesaba geçilse de sıra değişir
    Eq(Names(), "acb");
    var again = new PasswordVault(path, new KdfParams(8192, 1, 1));
    True(again.TryUnlock("deneme-parola-1"));
    True(again.Entries.First(e => e.Id == "a").LastUsed is not null, "kilitlenip açılınca unutulmasın");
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

Test("şifre taşıma: dört tarayıcının dosyası alınır, yanlış dosya şifre dosyası sayılmaz, ikinci alış çoğaltmaz", () =>
{
    var files = new Dictionary<string, string>
    {
        ["Brave"] = "name,url,username,password,note\r\nbrave.example,https://brave.example/giris,ali,\"p,1\",\r\n",
        ["Chrome"] = "name,url,username,password,note\r\nUygulama,android://abc@com.ornek/,ali,p2,\r\n",
        ["Edge"] = "\uFEFFname,url,username,password,note\r\nedge.example,https://edge.example/,ayşe,şifre,\r\n",
        ["Firefox"] = "\"url\",\"username\",\"password\",\"httpRealm\",\"formActionOrigin\",\"guid\",\"timeCreated\"\r\n\"https://ff.example\",\"u\",\"p4\",,\"https://ff.example\",\"{x}\",\"1\"\r\n",
    };
    True(PasswordMove.Browsers.Select(b => b.Name).SequenceEqual(files.Keys));
    var v = FreshVault("tasi"); v.Create("ana");
    var path = Path.Combine(dataDir, "tasi.csv");
    foreach (var (name, text) in files)
    {
        File.WriteAllText(path, text);
        var first = PasswordMove.Import(v, path);
        Eq(first.Result, PasswordMove.Result.Moved); Eq(first.Added, 1);
        Eq(PasswordMove.Import(v, path).Result, PasswordMove.Result.NothingNew);
    }
    Eq(v.Entries.Count, 4);
    Eq(v.Entries.Single(e => e.Username == "ayşe").Password, "şifre");
    Eq(v.Entries.Single(e => e.Origin == "https://brave.example").Password, "p,1");

    foreach (var wrong in new[] { "", "tarih,tutar\r\n2026,5\r\n", "merhaba dünya", "name,url,username,password\r\n" })
    {
        File.WriteAllText(path, wrong);
        Eq(PasswordMove.Import(v, path).Result, PasswordMove.Result.NotPasswords);
        True(File.Exists(path));
    }
    Eq(v.Entries.Count, 4);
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
    True(SafePaths.IsStandardDataFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VetraCef")));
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

    var idFromPath = Extensions.ComputeExtensionId(good);
    Eq(idFromPath.Length, 32); True(idFromPath.All(c => c is >= 'a' and <= 'p'));
    Eq(Extensions.ComputeExtensionId(good), idFromPath);
    var keyFolder = Path.Combine(dataDir, "ext-key"); Directory.CreateDirectory(keyFolder);
    File.WriteAllText(Path.Combine(keyFolder, "manifest.json"), "{\"name\":\"k\",\"manifest_version\":3,\"key\":\"" + Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }) + "\"}");
    var idFromKey = Extensions.ComputeExtensionId(keyFolder);
    Eq(idFromKey.Length, 32); True(idFromKey.All(c => c is >= 'a' and <= 'p'));
    True(idFromKey != Extensions.ComputeExtensionId(good), "manifest key kimliği farklı olmalı");
});

Test("çerez kasası: okuma durumları (yok / tamam / bozuk / yanlış anahtar) ayırt edilir", () =>
{
    var f = Path.Combine(dataDir, "ck-durum.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    Eq(CookieVault.Open(f, key).Status, CookieLoadStatus.Missing);
    CookieVault.Save(f, key, new List<StoredCookie> { new() { Name = "a", Value = "b", Domain = "x.com" } });
    var ok = CookieVault.Open(f, key); Eq(ok.Status, CookieLoadStatus.Ok); Eq(ok.Cookies!.Count, 1);
    Eq(CookieVault.Open(f, System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).Status, CookieLoadStatus.WrongKey);
    var raw = File.ReadAllText(f);
    File.WriteAllText(f, raw[..(raw.Length / 2)]); Eq(CookieVault.Open(f, key).Status, CookieLoadStatus.Corrupt); // yarım yazılmış
    File.WriteAllText(f, ""); Eq(CookieVault.Open(f, key).Status, CookieLoadStatus.Corrupt);                      // boş dosya
    File.WriteAllText(f, "{ bozuk"); Eq(CookieVault.Open(f, key).Status, CookieLoadStatus.Corrupt);
    File.WriteAllText(f, raw.Replace("\"Tag\":\"", "\"Tag\":\"AAAA")); True(CookieVault.Open(f, key).Status is CookieLoadStatus.Corrupt or CookieLoadStatus.WrongKey);
});
Test("çerez kasası: kayıt .bak yedeği alır; bozuk dosya iyi yedeğin yerine geçmez", () =>
{
    var f = Path.Combine(dataDir, "ck-yedek.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    CookieVault.Save(f, key, new List<StoredCookie> { new() { Name = "ilk", Value = "1", Domain = "x.com" } });
    False(File.Exists(f + ".bak")); // ilk kayıtta yedeklenecek bir şey yok
    CookieVault.Save(f, key, new List<StoredCookie> { new() { Name = "ikinci", Value = "2", Domain = "x.com" } });
    Eq(CookieVault.Open(f + ".bak", key).Cookies![0].Name, "ilk");
    File.WriteAllText(f, "bozuk içerik");
    CookieVault.Save(f, key, new List<StoredCookie> { new() { Name = "ucuncu", Value = "3", Domain = "x.com" } });
    Eq(CookieVault.Open(f + ".bak", key).Cookies![0].Name, "ilk"); // bozuk dosya yedeği ezmedi
    Eq(CookieVault.Open(f, key).Cookies![0].Name, "ucuncu");
    False(File.Exists(f + ".tmp"));
});
Test("çerez kasası: açılış planı: yoksa izin, tamsa geri yükle, bozuksa yedek, yanlış anahtarda KAYDETME", () =>
{
    var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var other = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var cookie = new StoredCookie { Name = "sid", Value = "v", Domain = "a.com" };

    var none = CookieVault.PlanRestore(Path.Combine(dataDir, "plan-yok.vetra"), key);
    True(none.AllowSave); Eq(none.ToRestore.Count, 0); True(none.Notice is null);

    var good = Path.Combine(dataDir, "plan-iyi.vetra"); CookieVault.Save(good, key, new List<StoredCookie> { cookie });
    var okPlan = CookieVault.PlanRestore(good, key); True(okPlan.AllowSave); Eq(okPlan.ToRestore.Count, 1);

    // yanlış anahtar: yükleme yok, kaydetme KAPALI (geçerli dosyanın üzerine yazılmasın), dosya yerinde
    var wrong = CookieVault.PlanRestore(good, other); False(wrong.AllowSave); Eq(wrong.ToRestore.Count, 0); True(wrong.Notice is not null);
    Eq(CookieVault.Open(good, key).Status, CookieLoadStatus.Ok);

    // bozuk ana dosya + geçerli yedek: yedekten döner, bozuk dosya kenara alınır
    var broken = Path.Combine(dataDir, "plan-bozuk.vetra");
    CookieVault.Save(broken, key, new List<StoredCookie> { cookie });
    CookieVault.Save(broken, key, new List<StoredCookie> { cookie, new() { Name = "ek", Value = "x", Domain = "a.com" } }); // yedek oluşur
    File.WriteAllText(broken, "{ yarım");
    var fromBak = CookieVault.PlanRestore(broken, key);
    True(fromBak.AllowSave); Eq(fromBak.ToRestore.Count, 1); True(fromBak.Notice is not null);
    False(File.Exists(broken)); True(Directory.GetFiles(dataDir, "plan-bozuk.vetra.bozuk-*").Length == 1);

    // bozuk ve yedek de yok: sıfırdan başla ama kaydetmeye izin (zaten kurtarılacak bir şey yok), dosya kenara alınır
    var lost = Path.Combine(dataDir, "plan-kayip.vetra"); File.WriteAllText(lost, "çöp");
    var fresh = CookieVault.PlanRestore(lost, key); True(fresh.AllowSave); Eq(fresh.ToRestore.Count, 0); True(fresh.Notice is not null);
});
Test("çerez kasası: kayıt anı, düzgün kapanış, öncelik ve oluşma zamanı saklanır; eski dosyada dosya tarihi kullanılır", () =>
{
    var f = Path.Combine(dataDir, "ck-an.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var one = new List<StoredCookie> { new() { Name = "sid", Value = "v", Domain = ".a.com", Priority = 1, SameSite = "Unspecified", Created = 1700000000123 } };
    CookieVault.Save(f, key, one, savedAt: 1700000000500, closed: true);
    var plan = CookieVault.PlanRestore(f, key); Eq(plan.SavedAt, 1700000000500L); True(plan.Closed);
    Eq(plan.ToRestore[0].Priority, 1); Eq(plan.ToRestore[0].Created, 1700000000123L); Eq(plan.ToRestore[0].SameSite, "Unspecified");
    CookieVault.Save(f, key, one); // eski sürüm böyle yazar
    var raw = File.ReadAllText(f); False(raw.Contains("SavedAt")); False(raw.Contains("Closed"));
    var when = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc); File.SetLastWriteTimeUtc(f, when);
    var old = CookieVault.PlanRestore(f, key); False(old.Closed); Eq(old.SavedAt, new DateTimeOffset(when).ToUnixTimeMilliseconds());
    True(CookieVault.PlanRestore(Path.Combine(dataDir, "ck-an-yok.vetra"), key).SavedAt is null);
});
Test("çerez kasası: yarım kapanıştan sonra her çerezin en yeni değeri kalır (Google çıkışı)", () =>
{
    static StoredCookie C(string name, string value, long? created, string domain = ".google.com") => new() { Name = name, Value = value, Domain = domain, Created = created };
    static string List(IEnumerable<StoredCookie> l) => string.Join(",", l.Select(c => c.Name + "=" + c.Value).OrderBy(x => x, StringComparer.Ordinal));
    const long start = 100_000;
    var vault = new List<StoredCookie> { C("SID", "s", 10), C("TS", "eski", 20), C("NID", "n", 10), C("CC", "kasada yeni", 45), C("silinen", "x", 10) };
    CookieRestorePlan Plan(bool closed = false, long? at = 50) => new(true, vault, null, at, closed);

    // Profil kayıttan sonra yazılmış: yenilenen anahtar korunur, kasada daha yeni olan geri konur, arada silinen geri gelmez, yeni giriş kalır.
    var live = new List<StoredCookie> { C("SID", "s", 10), C("TS", "yeni", 60), C("NID", "n", 10), C("CC", "profilde eski", 30), C("giris", "g", 70) };
    var m = CookieVault.Merge(Plan(), live, start);
    Eq(List(m.ToSet), "CC=kasada yeni"); Eq(m.ToDelete.Count, 0); Eq(m.KeptNewer, 2);

    // Profil dosyası kayıttan geride kalmış: yalnızca kasada olan yeni giriş geri konur, kasada artık olmayan silinir.
    var behind = CookieVault.Merge(Plan(), new[] { C("SID", "s", 10), C("TS", "daha eski", 5), C("NID", "n", 10), C("cikis", "c", 8) }, start);
    Eq(List(behind.ToSet), "CC=kasada yeni,TS=eski,silinen=x"); Eq(List(behind.ToDelete), "cikis=c");

    // Bu açılışta, geri yüklemeden önce gelen çerezsiz yanıt girişin yerine geçmez.
    var early = CookieVault.Merge(Plan(), new[] { C("SID", "misafir", start + 5), C("TS", "eski", 20), C("NID", "n", 10), C("CC", "kasada yeni", 45), C("silinen", "x", 10) }, start);
    Eq(List(early.ToSet), "SID=s"); Eq(early.ToDelete.Count, 0);
});
Test("çerez kasası: cihaza bağlı oturumun kapanışta profilde kalan çerezlerine eskisi yazılmaz", () =>
{
    static StoredCookie C(string name, string value, bool kept = false, string domain = ".google.com") => new() { Name = name, Value = value, Domain = domain, Kept = kept, Created = 10 };
    var vault = new List<StoredCookie> { C("SID", "s", true), C("__Secure-1PSIDTS", "eski", true), C("HSID", "h", true), C("a", "1", false, ".a.com") };
    var live = new[] { C("SID", "s"), C("__Secure-1PSIDTS", "açılışta yenilendi"), C("SIDCC", "yeni geldi", false, "accounts.google.com"), C("z", "kalıntı", false, ".z.com") };
    var m = CookieVault.Merge(new(true, vault, null, 50, Closed: true), live, 1000);
    Eq(string.Join(",", m.ToSet.Select(c => c.Name)), "HSID,a"); // profilde olmayan yine de geri konur
    Eq(m.ToDelete.Single().Name, "z"); Eq(m.KeptNewer, 2);
    // Çökmeden sonra da: motorun bu açılışta (başlangıç 1000) yenilediği anahtarın üzerine kasadaki eski değer yazılmaz.
    var renewed = C("__Secure-1PSIDTS", "açılışta yenilendi"); renewed.Created = 1005;
    var crash = CookieVault.Merge(new(true, vault, null, 50), new[] { C("SID", "s"), renewed, C("HSID", "h"), C("a", "1", false, ".a.com") }, 1000);
    Eq(crash.ToSet.Count, 0); Eq(crash.ToDelete.Count, 0); Eq(crash.KeptNewer, 1);
    False(System.Text.Json.JsonSerializer.Serialize(C("a", "1")).Contains("Kept")); // eski sürümler dosyayı okuyabilsin
});
Test("çerez kasası: düzgün kapanış, boş profil ve eski sürüm dosyasında kasa geçerlidir", () =>
{
    static StoredCookie C(string name, string value, long? created = null, string domain = ".a.com") => new() { Name = name, Value = value, Domain = domain, Created = created };
    var vault = new List<StoredCookie> { C("a", "1"), C("b", "2"), C("c", "3") };
    // Düzgün kapanış: kapanırken profile düşen kalıntı (aynı adlı ya da başka) kasanın yerine geçmez.
    var closed = CookieVault.Merge(new(true, vault, null, 50, Closed: true), new[] { C("a", "kalıntı", 60), C("z", "kalıntı", 60) }, 1000);
    Eq(closed.ToSet.Count, 3); Eq(closed.ToDelete.Single().Name, "z");
    // Profil boş (veritabanı bozulmuş ya da eski sürüm boşaltmış): hepsi geri konur.
    Eq(CookieVault.Merge(new(true, vault, null, 50), Array.Empty<StoredCookie>(), 1000).ToSet.Count, 3);
    // Eski sürümün dosyası (oluşma zamanı yok) + yarım kapanış: kayıttan sonra değişen profilde kalır, ötekiler kasadan gelir.
    var old = CookieVault.Merge(new(true, vault, null, 50), new[] { C("a", "yeni", 60), C("b", "eski", 40), C("c", "3", 40) }, 1000);
    Eq(old.ToSet.Single().Value, "2"); Eq(old.KeptNewer, 1);
    // Aynı adlı alan çerezi (.a.com) ile siteye özel çerez (a.com) ayrı çerezdir: eskiden kalan yanlış biçim silinir.
    var twin = CookieVault.Merge(new(true, new List<StoredCookie> { C("a", "1") }, null, 50), new[] { C("a", "1", 40), C("a", "9", 40, "a.com") }, 1000);
    Eq(twin.ToSet.Count, 0); Eq(twin.ToDelete.Single().Domain, "a.com");
    // Dosya yok ya da okunamadı: profile dokunulmaz.  Sayfalar açıkken geç yükleme: yalnızca eksikler eklenir.
    var none = CookieVault.Merge(new(true, new List<StoredCookie>(), null), new[] { C("a", "1", 40) }, 1000); Eq(none.ToSet.Count + none.ToDelete.Count, 0);
    var late = CookieVault.Merge(new(true, vault, null, 50, Closed: true), new[] { C("a", "açık", 60), C("z", "açık", 60) }, 1000, late: true);
    Eq(string.Join(",", late.ToSet.Select(c => c.Name)), "b,c"); Eq(late.ToDelete.Count, 0);
});
Test("çerez kasası: eşzamanlı kayıtlar dosyayı bozmaz", () =>
{
    var f = Path.Combine(dataDir, "ck-esz.vetra"); var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var tasks = Enumerable.Range(0, 12).Select(i => Task.Run(() =>
        CookieVault.Save(f, key, Enumerable.Range(0, 50).Select(n => new StoredCookie { Name = $"c{i}-{n}", Value = new string('x', 200), Domain = "x.com" }).ToList()))).ToArray();
    Task.WaitAll(tasks);
    var r = CookieVault.Open(f, key); Eq(r.Status, CookieLoadStatus.Ok); Eq(r.Cookies!.Count, 50);
    False(File.Exists(f + ".tmp"));
});

Test("filtre eşleştirici: doğrusal algoritma eski özyinelemeli sürümle birebir aynı sonuç verir", () =>
{
    // Eski (özyinelemeli) sürüm, karşılaştırma için testte tutulur.
    static bool IsSep(char ch) => !(char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' or '%');
    static bool Old(string p, int pi, string s, int si, bool end)
    {
        while (pi < p.Length)
        {
            var c = p[pi];
            if (c == '*')
            {
                while (pi < p.Length && p[pi] == '*') pi++;
                if (pi == p.Length) return true;
                for (var k = si; k <= s.Length; k++) if (Old(p, pi, s, k, end)) return true;
                return false;
            }
            if (c == '^') { if (si == s.Length) { pi++; continue; } if (!IsSep(s[si])) return false; si++; pi++; continue; }
            if (si >= s.Length || s[si] != c) return false;
            si++; pi++;
        }
        return !end || si == s.Length;
    }
    var rng = new Random(12345); const string pa = "ab/.*^*^"; const string sa = "ab/.-_1";
    var checkedCount = 0;
    for (var n = 0; n < 60000; n++)
    {
        var p = new string(Enumerable.Range(0, rng.Next(1, 9)).Select(_ => pa[rng.Next(pa.Length)]).ToArray());
        var s = new string(Enumerable.Range(0, rng.Next(0, 13)).Select(_ => sa[rng.Next(sa.Length)]).ToArray());
        var end = rng.Next(2) == 0; var start = rng.Next(0, s.Length + 1);
        var a = Old(p, 0, s, start, end); var b = FilterEngine.MatchHere(p, 0, s, start, end);
        if (a != b) throw new Exception($"fark: desen '{p}' adres '{s}' başlangıç {start} son {end}: eski {a}, yeni {b}");
        checkedCount++;
    }
    True(checkedCount == 60000);
});
Test("filtre eşleştirici: çok yıldızlı kötü desen uzun adreste hızlı biter", () =>
{
    var url = new string('a', 20000);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    False(FilterEngine.MatchHere("*a*a*a*a*a*a*a*a*a*a*b", 0, url, 0, false));
    True(FilterEngine.MatchHere("*a*a*a*a*a*a*a*a*a*a", 0, url, 0, true));
    sw.Stop();
    True(sw.ElapsedMilliseconds < 1500, $"çok yavaş: {sw.ElapsedMilliseconds} ms");
});

Test("ağ kapısı: istek kayda alınır, sorgu (?…) günlükte durmaz, sessizlik modunda kullanıcı başlatmayan istek HİÇ gitmez", () =>
{
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
    var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port; var served = 0;
    var server = Task.Run(() =>
    {
        while (true)
        {
            System.Net.Sockets.TcpClient c;
            try { c = listener.AcceptTcpClient(); } catch { return; }
            using (c) { var ns = c.GetStream(); var buf = new byte[4096]; ns.Read(buf, 0, buf.Length); Interlocked.Increment(ref served);
                var body = "ok"u8.ToArray(); var head = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                ns.Write(head); ns.Write(body); }
        }
    });
    try
    {
        AppNet.Clear(); AppNet.SilentMode = false;
        using (var http = AppNet.CreateClient("deneme", userInitiated: false, TimeSpan.FromSeconds(5)))
            Eq(http.GetStringAsync($"http://127.0.0.1:{port}/yol/dosya?gizli=sifre123&q=yazdigim").GetAwaiter().GetResult(), "ok");
        var log = AppNet.Snapshot(); Eq(log.Count, 1);
        True(log[0].Url.EndsWith("/yol/dosya")); False(log[0].Url.Contains("sifre123")); False(log[0].Url.Contains("?"));
        Eq(log[0].Purpose, "deneme"); False(log[0].UserInitiated); Eq(log[0].Outcome, "200");
        Eq(served, 1);

        // Sessizlik: kendiliğinden istek gönderilmez (sunucuya hiç ulaşmaz) ve günlüğe "gönderilmedi" yazılır
        AppNet.SilentMode = true;
        var threw = false;
        using (var http = AppNet.CreateClient("otomatik", userInitiated: false, TimeSpan.FromSeconds(5)))
        { try { http.GetStringAsync($"http://127.0.0.1:{port}/x").GetAwaiter().GetResult(); } catch (NetBlockedException) { threw = true; } }
        True(threw, "sessizlikte engellenmeli"); Eq(served, 1);
        True(AppNet.Snapshot().Last().Outcome.StartsWith("gönderilmedi"));

        // Kullanıcı başlatan istek sessizlik modunda da gider
        using (var http = AppNet.CreateClient("kullanıcı", userInitiated: true, TimeSpan.FromSeconds(5)))
            Eq(http.GetStringAsync($"http://127.0.0.1:{port}/y").GetAwaiter().GetResult(), "ok");
        Eq(served, 2); True(AppNet.Snapshot().Last().UserInitiated);
    }
    finally { AppNet.SilentMode = false; listener.Stop(); }
});
Test("ağ kapısı: günlük en çok 500 satır tutar, adres temizleme kullanıcı bilgisi/sorgu/parçayı atar", () =>
{
    AppNet.Clear();
    for (var i = 0; i < 620; i++) AppNet.LogManual("deneme", $"https://ornek.com/a{i}?x=1");
    var snap = AppNet.Snapshot(); Eq(snap.Count, 500); True(snap.Last().Url.EndsWith("/a619")); True(snap.First().Url.EndsWith("/a120"));
    Eq(AppNet.Sanitize("https://kullanici:parola@ornek.com:8443/yol?token=abc#bolum"), "https://ornek.com:8443/yol");
    False(AppNet.Sanitize("https://ornek.com/" + new string('z', 300)).Length > 120);
    Eq(AppNet.Sanitize("bozuk"), "(adres yok)"); Eq(AppNet.Sanitize(null), "(adres yok)");
    AppNet.Clear(); Eq(AppNet.Snapshot().Count, 0);
});

Test("yer imi HTML: Chrome biçimi okunur (çubuk köke, iç içe klasörler düzleşir, tehlikeli adresler atlanır)", () =>
{
    var html = """
    <!DOCTYPE NETSCAPE-Bookmark-file-1>
    <DL><p>
        <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks bar</H3>
        <DL><p>
            <DT><A HREF="https://ornek.com/a?x=1&amp;y=2" ADD_DATE="1">Örnek &amp; Site</A>
            <DT><H3>İş</H3>
            <DL><p>
                <DT><A HREF="https://is.example/panel">Panel</A>
                <DT><H3>Alt</H3>
                <DL><p>
                    <DT><A HREF='http://alt.example/x'>Alt <b>kalın</b> sayfa</A>
                </DL><p>
            </DL><p>
            <DT><A HREF="javascript:alert(1)">kötü</A>
            <DT><A HREF="place:sort=8">firefox</A>
            <DT><A HREF="file:///c:/x.txt">dosya</A>
            <DT><A HREF="">boş</A>
        </DL><p>
        <DT><H3>Diğer</H3>
        <DL><p>
            <DT><A HREF="https://diger.example/">Diğer yer imi</A>
        </DL><p>
    </DL><p>
    """;
    var items = BookmarkHtml.Parse(html);
    Eq(items.Count, 4);
    Eq(items[0].Url, "https://ornek.com/a?x=1&y=2"); Eq(items[0].Title, "Örnek & Site"); True(items[0].Folder is null);
    Eq(items[1].Folder, "İş"); Eq(items[1].Title, "Panel");
    Eq(items[2].Folder, "İş / Alt"); Eq(items[2].Title, "Alt kalın sayfa"); Eq(items[2].Url, "http://alt.example/x");
    Eq(items[3].Folder, "Diğer");
    Eq(BookmarkHtml.Parse("").Count, 0); Eq(BookmarkHtml.Parse("düz metin <a>bozuk").Count, 0);
});
Test("yer imi HTML: yaz → oku gidiş dönüş (kök, klasör, özel karakterler)", () =>
{
    var entries = new List<PageEntry>
    {
        new() { Url = "https://a.example/?q=1&r=%222%22", Title = "A <b> & \"c\"", Time = new DateTime(2026, 1, 2, 3, 4, 5) },
        new() { Url = "https://b.example/", Title = "", Folder = "Klasör 1" },
        new() { Url = "https://c.example/yol", Title = "C", Folder = "Klasör 1" },
        new() { Url = "https://d.example/", Title = "D", Folder = "İkinci" },
    };
    var back = BookmarkHtml.Parse(BookmarkHtml.Write(entries));
    Eq(back.Count, 4);
    Eq(back[0].Url, entries[0].Url); Eq(back[0].Title, entries[0].Title); True(back[0].Folder is null);
    Eq(back[1].Folder, "Klasör 1"); Eq(back[1].Title, "https://b.example/"); // başlıksız yer imi adresiyle yazılır
    Eq(back[2].Url, "https://c.example/yol"); Eq(back[3].Folder, "İkinci");
});
Test("yer imi deposu: klasör, içe aktarma (aynı adres atlanır), değişiklik olayı", () =>
{
    CleanData();
    var store = new BookmarkStore(); var changes = 0; store.Changed += () => changes++;
    store.Toggle("https://x.example/", "X"); Eq(changes, 1);
    var (added, skipped) = store.Import(new[] { new BookmarkHtml.Item("İş", "Y", "https://y.example/"), new BookmarkHtml.Item(null, "X yine", "https://x.example/") });
    Eq(added, 1); Eq(skipped, 1); Eq(changes, 2);
    Eq(store.Folders.Count, 1); Eq(store.Folders[0], "İş");
    var y = store.Items.First(i => i.Url == "https://y.example/"); store.SetFolder(y, "  "); True(y.Folder is null); Eq(store.Folders.Count, 0);
    store.SetFolder(y, "Yeni"); Eq(new BookmarkStore().Items.First(i => i.Url == "https://y.example/").Folder, "Yeni"); // kalıcı
});

Test("vekil adresi doğrulama", () =>
{
    Eq(Prefs.NormalizeProxy("127.0.0.1:8080"), "http://127.0.0.1:8080");
    Eq(Prefs.NormalizeProxy("socks5://proxy.example:1080"), "socks5://proxy.example:1080");
    True(Prefs.NormalizeProxy("user:pass@host:80") is null);
    True(Prefs.NormalizeProxy("http://user:pw@host:80") is null);
    True(Prefs.NormalizeProxy("host:80 --evil-flag") is null);
    True(Prefs.NormalizeProxy("ftp://host:21") is null);
    True(Prefs.NormalizeProxy("host:80/yol?x=1") is null);
    True(Prefs.NormalizeProxy("") is null); True(Prefs.NormalizeProxy("a;b:80") is null);
});

Test("TOTP: RFC 6238 test vektörleri (SHA1/SHA256/SHA512, 8 hane)", () =>
{
    // RFC 6238 Ek B: sırlar ASCII "12345678901234567890" (SHA1), ...32 bayt (SHA256), ...64 bayt (SHA512)
    string B32(string ascii) { const string a = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"; var bytes = System.Text.Encoding.ASCII.GetBytes(ascii); var sb = new System.Text.StringBuilder(); int buf = 0, bits = 0; foreach (var b in bytes) { buf = (buf << 8) | b; bits += 8; while (bits >= 5) { bits -= 5; sb.Append(a[(buf >> bits) & 31]); } } if (bits > 0) sb.Append(a[(buf << (5 - bits)) & 31]); return sb.ToString(); }
    var s1 = B32("12345678901234567890");
    var s256 = B32("12345678901234567890123456789012");
    var s512 = B32("1234567890123456789012345678901234567890123456789012345678901234");
    (long t, string sha1, string sha256, string sha512)[] v =
    {
        (59, "94287082", "46119246", "90693936"), (1111111109, "07081804", "68084774", "25091201"),
        (1111111111, "14050471", "67062674", "99943326"), (1234567890, "89005924", "91819424", "93441116"),
        (2000000000, "69279037", "90698825", "38618901"), (20000000000, "65353130", "77737706", "47863826"),
    };
    foreach (var x in v)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(x.t);
        Eq(Totp.Code(Totp.Parse($"otpauth://totp/x?secret={s1}&digits=8")!, now), x.sha1);
        Eq(Totp.Code(Totp.Parse($"otpauth://totp/x?secret={s256}&digits=8&algorithm=SHA256")!, now), x.sha256);
        Eq(Totp.Code(Totp.Parse($"otpauth://totp/x?secret={s512}&digits=8&algorithm=SHA512")!, now), x.sha512);
    }
});
Test("TOTP: ayrıştırma (düz sır, boşluklu, otpauth, geçersizler) ve geri sayım", () =>
{
    var c = Totp.Parse("jbsw y3dp ehpk 3pxp")!; Eq(c.Digits, 6); Eq(c.Period, 30);
    Eq(Totp.Code(c, DateTimeOffset.FromUnixTimeSeconds(59)).Length, 6);
    True(Totp.Parse("otpauth://hotp/x?secret=JBSWY3DPEHPK3PXP") is null);
    True(Totp.Parse("otpauth://totp/x?secret=JBSWY3DPEHPK3PXP&digits=12") is null);
    True(Totp.Parse("otpauth://totp/x?secret=JBSWY3DPEHPK3PXP&algorithm=MD5") is null);
    True(Totp.Parse("") is null); True(Totp.Parse("abc") is null); True(Totp.Parse("1111111111111111") is null);
    Eq(Totp.SecondsLeft(c, DateTimeOffset.FromUnixTimeSeconds(60)), 30); Eq(Totp.SecondsLeft(c, DateTimeOffset.FromUnixTimeSeconds(89)), 1);
});

Test("gerçek listeler (varsa): AdGuard Türkçe + çerez bildirimi hatasız yüklenir ve kural verir", () =>
{
    var dir = Environment.GetEnvironmentVariable("VETRA_LIST_DIR");
    if (dir is null) return; // yalnızca elle verilen klasörle çalışır (ağ kullanılmaz)
    var lines = new List<string>();
    foreach (var f in new[] { "tr.txt", "ck.txt" }) lines.AddRange(File.ReadLines(Path.Combine(dir, f)));
    var engine = new FilterEngine(); var cosmetic = new CosmeticFilter();
    var sw = System.Diagnostics.Stopwatch.StartNew(); engine.Load(lines); cosmetic.Load(lines); sw.Stop();
    Console.WriteLine($"        ({engine.RuleCount} ağ + {cosmetic.RuleCount} kozmetik kural, {sw.ElapsedMilliseconds} ms)");
    True(engine.RuleCount > 1000); True(sw.ElapsedMilliseconds < 20000);
});

Test("üçüncü taraf: kayıtlı alan adı, üçüncü taraf kararı, şirket gruplama", () =>
{
    Eq(ThirdParties.Registrable("www.ornek.com"), "ornek.com"); Eq(ThirdParties.Registrable("a.b.ornek.com.tr"), "ornek.com.tr");
    Eq(ThirdParties.Registrable("bbc.co.uk"), "bbc.co.uk"); Eq(ThirdParties.Registrable("127.0.0.1"), "127.0.0.1"); Eq(ThirdParties.Registrable(""), "");
    True(!ThirdParties.IsThirdParty("www.ornek.com", "cdn.ornek.com")); True(ThirdParties.IsThirdParty("ornek.com", "ornek.net"));
    True(!ThirdParties.IsThirdParty(null, "x.com"));
    True(ThirdParties.ShouldBlockThirdPartyCookie(true, "haber.example", "reklam.other", false));
    False(ThirdParties.ShouldBlockThirdPartyCookie(true, "www.ornek.com", "cdn.ornek.com", false));
    False(ThirdParties.ShouldBlockThirdPartyCookie(true, "haber.example", "reklam.other", true));
    // Google / Microsoft girişi kendi alan adları arasında çerez taşır: bunlar engellenmez; başka sitenin Google'a isteği engellenir.
    False(ThirdParties.ShouldBlockThirdPartyCookie(true, "accounts.google.com", "accounts.youtube.com", false));
    False(ThirdParties.ShouldBlockThirdPartyCookie(true, "mail.google.com", "www.google.com.tr", false));
    False(ThirdParties.ShouldBlockThirdPartyCookie(true, "login.live.com", "login.microsoftonline.com", false));
    True(ThirdParties.ShouldBlockThirdPartyCookie(true, "haber.example", "accounts.youtube.com", false));
    True(ThirdParties.ShouldBlockThirdPartyCookie(true, "accounts.google.com", "tracker.other", false));
    False(ThirdParties.ShouldBlockThirdPartyCookie(false, "haber.example", "reklam.other", false));
    Eq(ThirdParties.CompanyOf("www.google-analytics.com"), "Google"); True(ThirdParties.CompanyOf("bilinmeyen.example") is null);
    var g = ThirdParties.Group(new Dictionary<string, (int, int)> { ["doubleclick.net"] = (3, 3), ["google-analytics.com"] = (2, 0), ["tekil.example"] = (9, 1) });
    Eq(g[0].Name, "tekil.example"); Eq(g[1].Name, "Google"); Eq(g[1].Requests, 5); Eq(g[1].Blocked, 3); Eq(g[1].Domains.Count, 2);
});

Test("oturum izi: Google hesabının neden kapandığını yazar, değer ve sorgu yazmaz", () =>
{
    var t0 = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    StoredCookie C(string name, string value, double life, string domain = ".google.com") => new() { Name = name, Value = value, Domain = domain, Expires = t0.ToUnixTimeSeconds() + life };
    var open = new[] { C("SID", "GIZLI1", 1e7), C("__Secure-1PSIDTS", "GIZLI2", 600), C("NID", "x", 1e7), C("SID", "y", 1e7, ".example.com") };
    var trace = new SessionTrace();
    var first = trace.Update(open, t0)!;
    True(first.Contains("açık, 2 çerez") && first.Contains("yenilenen anahtar 10 dk"), first);
    True(trace.Update(open, t0.AddSeconds(30)) is null);
    True(trace.Update(new[] { open[0], C("__Secure-1PSIDTS", "GIZLI3", 660) }, t0.AddSeconds(60)) is null); // olağan yenileme yazılmaz
    trace.RefusedByShield("__Secure-1PSIDTS", t0.AddSeconds(650));
    var expired = trace.Update(new[] { open[0] }, t0.AddSeconds(700))!;
    True(expired.Contains("çerez kayboldu; __Secure-1PSIDTS: süresi doldu, yenilenmedi") && expired.Contains("kalkanın son almadığı __Secure-1PSIDTS"), expired);
    trace.RemovedBySite(".google.com", "SID", "https://accounts.google.com/Logout?continue=GIZLI4", t0.AddSeconds(701));
    var closed = trace.Update(Array.Empty<StoredCookie>(), t0.AddSeconds(705))!;
    True(closed.Contains("KAPANDI; SID: Google sildi (") && closed.Contains("accounts.google.com/Logout)"), closed);
    True(trace.Update(open, t0.AddSeconds(710))!.Contains("giriş yapıldı"));
    True(trace.Update(new[] { open[1] }, t0.AddSeconds(715))!.Contains("SID: süresi dolmadan silindi, silen bilinmiyor")); // eski "Google sildi" kaydı yeniden kullanılmaz
    False((first + expired + closed).Contains("GIZLI"));
    trace.Update(open, t0);
    trace.RemovedBySite(".google.com", "SID", "https://docs.google.com/document/d/BELGE/edit", t0);
    var elsewhere = trace.Update(new[] { open[1], C("SID", "z", 1e7, "accounts.google.com") }, t0.AddSeconds(1))!; // öteki alandaki aynı ad kaybı gizlemez
    True(elsewhere.Contains("KAPANDI; SID: Google sildi (") && elsewhere.Contains("docs.google.com)"), elsewhere);
    trace.Update(open, t0);
    trace.UserDeleting(t0);
    True(trace.Update(Array.Empty<StoredCookie>(), t0.AddSeconds(5))!.Contains("kullanıcı çerez silerken kayboldu"));
    trace.Reset();
    True(trace.Update(Array.Empty<StoredCookie>(), t0) is null);
    trace.Reset();
    trace.Restoring(open);
    True(trace.Update(new[] { open[0] }, t0)!.Contains("__Secure-1PSIDTS: açılışta geri konamadı"));
    trace.Reset();
    trace.Restoring(open);
    True(trace.Update(open, t0)!.StartsWith("Google oturumu: açık")); // her açılışta durum yazılır
    False(SessionTrace.Watches(".google.com.tr", "SID") || SessionTrace.Watches("evilgoogle.com", "SID") || SessionTrace.Watches(".google.com", "NID") || SessionTrace.Watches(null, null));
});
Test("üçüncü taraf çerezi: sayfa değişirken yenilenen oturum anahtarı kalır, yeni sayfaya sızmaz", () =>
{
    const string G = "www.google.com", H = "haber.example";
    bool Block(string? current, string? start, string? initiator, bool main = true)
        => ThirdParties.BlocksCookie(p => ThirdParties.ShouldBlockThirdPartyCookie(true, p, "accounts.google.com", false), current, start, initiator, main);
    False(Block(G, G, G)); False(Block(G, G, G, main: false));
    False(Block(H, G, G)); False(Block(H, G, G, main: false)); // istek Google'dayken başladı, yanıtı haber sitesindeyken geldi
    False(Block(H, H, G));                                     // sayfadan ayrılırken giden istek
    False(Block(G, H, G)); False(Block(G, H, null));           // yeni sayfanın ilk istekleri: motor başlangıçta eski adresi bildirdi
    True(Block(H, G, H)); True(Block(H, G, H, main: false));   // haber sitesinin ilk istekleri eski adrese güvenip çerez taşımaz
    True(Block(H, H, H)); True(Block(H, H, null));
    True(Block(H, H, G, main: false));                         // haber sitesine gömülü Google çerçevesi
    False(Block(G, G, "banka.example", main: false));          // gömülü banka sayfası siteye geri dönüyor
    False(Block(null, null, H));                               // sayfa bilinmiyor: eskisi gibi engellenmez
});

Test("komut paleti: bulanık eşleştirme (Türkçe harfler, sözcük başı, sıralı harfler, sıralama)", () =>
{
    True(Fuzzy.Score("gizli", "Gizli pencere aç") > 0); True(Fuzzy.Score("GİZLİ", "gizli pencere") > 0);
    True(Fuzzy.Score("sifre", "Şifre kasası") > 0); True(Fuzzy.Score("cerez", "Çerez ve site verilerini temizle") > 0);
    True(Fuzzy.Score("xyz", "Gizli pencere") == 0); True(Fuzzy.Score("gp", "Gizli pencere") == 0); // 2 harfli sıralı eşleşme gürültüdür
    True(Fuzzy.Score("gzlpncr", "Gizli pencere") > 0);
    True(Fuzzy.Score("", "herhangi") > 0); True(Fuzzy.Score("a", "") == 0);
    True(Fuzzy.Score("yer imi", "Yer imlerini içe aktar") > 0); True(Fuzzy.Score("yer xyz", "Yer imlerini içe aktar") == 0);
    var ranked = Fuzzy.Rank(new[] { "Ayarlar", "Sayfa kaydet", "Yeni sekme", "Yeni pencere" }, "yeni se", s => s, 5);
    Eq(ranked[0], "Yeni sekme");
    var ranked2 = Fuzzy.Rank(new[] { "Dosya ayarları", "Ayarlar" }, "ayar", s => s, 5); Eq(ranked2[0], "Ayarlar"); // başta eşleşen önde
});

Test("güncelleme: sürüm karşılaştırma ve sürüm yanıtı ayrıştırma (güvenilmez adres/taslak/ön sürüm reddedilir)", () =>
{
    True(Updater.ParseVersion("v0.6.1") is { } v && v == new Version(0, 6, 1)); True(Updater.ParseVersion("0.10.0")! > Updater.ParseVersion("0.9.9")!);
    True(Updater.ParseVersion("v1.0-beta") is null); True(Updater.ParseVersion("") is null); True(Updater.ParseVersion("evil") is null);
    True(Updater.IsNewer(new Version(0, 6, 0), new Version(0, 5, 0))); True(!Updater.IsNewer(new Version(0, 5, 0), new Version(0, 5, 0)));
    const string baseUrl = "https://github.com/Erne16/vetra/releases/download/v0.6.0/";
    string Rel(string exeUrl, bool draft = false, bool pre = false, string tag = "v0.6.0") =>
        "{\"tag_name\":\"" + tag + "\",\"draft\":" + (draft ? "true" : "false") + ",\"prerelease\":" + (pre ? "true" : "false") + ",\"body\":\"notlar\",\"assets\":[" +
        "{\"name\":\"Vetra-Kurulum-0.6.0.exe\",\"browser_download_url\":\"" + exeUrl + "\"}," +
        "{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"" + baseUrl + "SHA256SUMS.txt\"}," +
        "{\"name\":\"SHA256SUMS.txt.sig\",\"browser_download_url\":\"" + baseUrl + "SHA256SUMS.txt.sig\"}]}";
    var ok = Updater.ParseRelease(Rel(baseUrl + "Vetra-Kurulum-0.6.0.exe"));
    True(ok is not null); Eq(ok!.Notes, "notlar"); Eq(ok.InstallerName, "Vetra-Kurulum-0.6.0.exe");
    var zipJson = "{\"tag_name\":\"v0.8.0\",\"draft\":false,\"prerelease\":false,\"body\":\"cef\",\"assets\":[" +
        "{\"name\":\"Vetra-0.8.0-win-x64-fdd.zip\",\"browser_download_url\":\"https://github.com/Erne16/vetra/releases/download/v0.8.0/Vetra-0.8.0-win-x64-fdd.zip\"}," +
        "{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"" + baseUrl + "SHA256SUMS.txt\"}," +
        "{\"name\":\"SHA256SUMS.txt.sig\",\"browser_download_url\":\"" + baseUrl + "SHA256SUMS.txt.sig\"}]}";
    var okZip = Updater.ParseRelease(zipJson);
    True(okZip is not null); Eq(okZip!.InstallerName, "Vetra-0.8.0-win-x64-fdd.zip"); Eq(okZip.Version, new Version(0, 8, 0));
    True(Updater.ParseRelease(Rel("https://evil.example/Vetra-Kurulum-0.6.0.exe")) is null);
    True(Updater.ParseRelease(Rel("https://github.com/baska/depo/releases/download/v1/Vetra-Kurulum-0.6.0.exe")) is null);
    True(Updater.ParseRelease(Rel("http://github.com/Erne16/vetra/releases/download/v0.6.0/Vetra-Kurulum-0.6.0.exe")) is null);
    True(Updater.ParseRelease(Rel(baseUrl + "x.exe", draft: true)) is null); True(Updater.ParseRelease(Rel(baseUrl + "x.exe", pre: true)) is null);
    True(Updater.ParseRelease(Rel(baseUrl + "x.exe", tag: "sürüm")) is null); True(Updater.ParseRelease("{bozuk") is null);
    True(Updater.IsTrustedAssetUrl("https://github.com/erne16/VETRA/releases/download/v1/a.exe")); // büyük/küçük harf fark etmez
    True(!Updater.IsTrustedAssetUrl("https://user@github.com/Erne16/vetra/releases/download/v1/a.exe"));
});
Test("güncelleme: ECDSA imza + SHA-256 özet doğrulama (değiştirilmiş veri/imza/dosya reddedilir)", () =>
{
    using var ec = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
    var pub = Convert.ToBase64String(ec.ExportSubjectPublicKeyInfo());
    var dir = Path.Combine(Path.GetTempPath(), "vetra-upd-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    try
    {
        var exe = Path.Combine(dir, "Vetra-Kurulum-0.6.0.exe"); File.WriteAllBytes(exe, new byte[] { 1, 2, 3, 4, 5 });
        var sums = System.Text.Encoding.ASCII.GetBytes(Updater.Sha256Hex(exe) + "  Vetra-Kurulum-0.6.0.exe\n" + new string('a', 64) + "  baska.zip\n");
        var sig = ec.SignData(sums, System.Security.Cryptography.HashAlgorithmName.SHA256);
        True(Updater.VerifySignature(sums, sig, pub));
        var tampered = (byte[])sums.Clone(); tampered[0] ^= 1; True(!Updater.VerifySignature(tampered, sig, pub));
        var badSig = (byte[])sig.Clone(); badSig[5] ^= 1; True(!Updater.VerifySignature(sums, badSig, pub));
        True(!Updater.VerifySignature(sums, sig[..32], pub)); True(!Updater.VerifySignature(sums, sig, "bozuk-anahtar"));
        using var other = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        True(!Updater.VerifySignature(sums, sig, Convert.ToBase64String(other.ExportSubjectPublicKeyInfo()))); // başka anahtar
        True(!Updater.VerifySignature(sums, sig)); // gömülü gerçek anahtar bu sahte imzayı kabul etmez
        var text = System.Text.Encoding.ASCII.GetString(sums);
        var want = Updater.ExpectedHash(text, "Vetra-Kurulum-0.6.0.exe")!; True(Updater.HashMatches(exe, want));
        Eq(Updater.ExpectedHash(text, "yok.exe"), null); File.WriteAllBytes(exe, new byte[] { 9 }); True(!Updater.HashMatches(exe, want));
    }
    finally { Directory.Delete(dir, true); }
});

Test("dil: dil seçimi, sözlük ayrıştırma, önek çevirisi, Türkçede dokunmama", () =>
{
    Eq(Loc.Resolve("tr", "en"), "tr"); Eq(Loc.Resolve("en", "tr"), "en"); Eq(Loc.Resolve("auto", "tr"), "tr"); Eq(Loc.Resolve("auto", "de"), "en"); Eq(Loc.Resolve(null, "fr"), "en"); Eq(Loc.Resolve("xx", "tr"), "tr");
    var d = Loc.Parse("# yorum\nYeni sekme\tNew tab\nİki\\nsatır\tTwo\\nlines\nbozuk satır\n\tboş anahtar\nHata: \tError: \n");
    Eq(d.Count, 3); Eq(d["İki\nsatır"], "Two\nlines"); Eq(d["Yeni sekme"], "New tab");
    Loc.SetDictionary(d, "en");
    Eq(Loc.T("Yeni sekme"), "New tab"); Eq(Loc.T("Bilinmeyen metin"), "Bilinmeyen metin"); Eq(Loc.T("Hata: dosya yok"), "Error: dosya yok"); Eq(Loc.T(""), "");
    Eq(Loc.T("Hata: "), "Error: ");
    Loc.SetDictionary(d, "tr"); Eq(Loc.T("Yeni sekme"), "Yeni sekme"); Eq(Loc.T("Hata: x"), "Hata: x");
});
Test("dil: gömülü İngilizce sözlük sağlam (boş çeviri yok, yer tutucular ve satır sonları korunmuş, XAML metinlerinin çoğu çevrili)", () =>
{
    var root = AppContext.BaseDirectory;
    string? path = null; for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent) { var c = Path.Combine(dir.FullName, "src", "Vetra", "Assets", "Strings.en.tsv"); if (File.Exists(c)) { path = c; break; } }
    True(path is not null); var text = File.ReadAllText(path!);
    var lines = text.Replace("\r", "").Split('\n').Where(l => l.Length > 0 && l[0] != '#').ToList();
    var d = Loc.Parse(text); Eq(d.Count, lines.Count); // yinelenen ya da bozuk satır yok
    True(d.Count > 500);
    foreach (var (k, v) in d)
    {
        True(v.Trim().Length > 0);
        Eq(System.Text.RegularExpressions.Regex.Matches(k, @"\{\d\}").Count, System.Text.RegularExpressions.Regex.Matches(v, @"\{\d\}").Count); // {0} sayısı aynı
        Eq(k.Split("\n").Length, v.Split("\n").Length); // satır sonu sayısı aynı
        True(!v.Contains('\t'));
    }
    // XAML'daki sabit metinlerin hemen hepsi sözlükte olmalı
    var xaml = Directory.GetFiles(Path.GetDirectoryName(path!)!.Replace("Assets", ""), "*.xaml").Where(f => !f.EndsWith("Theme.xaml") && !f.EndsWith("App.xaml"));
    int total = 0, missing = 0; var miss = new List<string>();
    foreach (var f in xaml)
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\\b(?:Text|Content|Header|ToolTip|Title|Description|AutomationProperties\\.Name)=\"([^\"{][^\"]*)\""))
        {
            var v = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(v, "[A-Za-zÇĞİÖŞÜçğıöşü]{3}") || v.StartsWith("M ") || v.StartsWith("#")) continue;
            total++; if (!d.ContainsKey(v.Replace("\n", "\\n")) && !d.ContainsKey(v)) { missing++; if (miss.Count < 8) miss.Add(v); }
        }
    Console.WriteLine($"        (XAML metni {total}, çevirisi olmayan {missing}: {string.Join(" | ", miss)})");
    True(missing * 20 <= total); // en fazla %5
});

Test("dil: koddaki her Loc.Fmt metninin İngilizce karşılığı var ve yer tutucuları aynı", () =>
{
    string? root = null; for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent) { var c = Path.Combine(dir.FullName, "src", "Vetra"); if (Directory.Exists(c)) { root = c; break; } }
    True(root is not null);
    var dict = Loc.Parse(File.ReadAllText(Path.Combine(root!, "Assets", "Strings.en.tsv")));
    int checkedCount = 0; var problems = new List<string>();
    foreach (var f in Directory.GetFiles(root!, "*.cs"))
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "Loc\\.Fmt\\(\"((?:[^\"\\\\\\n]|\\\\.)*)\""))
        {
            var key = m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\n", "\n");
            checkedCount++;
            if (!dict.TryGetValue(key, out var en)) { problems.Add("eksik: " + key); continue; }
            var a = System.Text.RegularExpressions.Regex.Matches(key, @"\{(\d+)").Select(x => x.Groups[1].Value).OrderBy(x => x).ToList();
            var b = System.Text.RegularExpressions.Regex.Matches(en, @"\{(\d+)").Select(x => x.Groups[1].Value).OrderBy(x => x).ToList();
            if (!a.SequenceEqual(b)) problems.Add("yer tutucu: " + key);
        }
    if (problems.Count > 0) Console.WriteLine("        " + string.Join("\n        ", problems.Take(10)));
    True(checkedCount > 40); Eq(problems.Count, 0);
});

Test("oturum: gruplu ve sabitlenmiş sekmeler kaydedilip geri okunur", () =>
{
    CleanData();
    SessionStore.Save(new[]
    {
        new SessionTab { Url = "https://a.example/", GroupName = "İş", GroupColor = "#4C8BF5", Pinned = true },
        new SessionTab { Url = "https://b.example/" },
    }, selected: 1);
    var loaded = SessionStore.Load();
    Eq(loaded.Selected, 1);
    Eq(loaded.Urls.Count, 2);
    True(loaded.Tabs is not null && loaded.Tabs.Count == 2);
    Eq(loaded.Tabs![0].GroupName, "İş");
    Eq(loaded.Tabs[0].GroupColor, "#4C8BF5");
    True(loaded.Tabs[0].Pinned);
    True(!loaded.Tabs[1].Pinned && loaded.Tabs[1].GroupName is null);
});

Test("okuma listesi: ekleme, çevrimdışı HTML, okundu, not ve silme kalıcıdır", () =>
{
    CleanData();
    var store = new ReadingListStore();
    var item = store.Add("https://makale.example/1", "Başlık");
    store.SaveOfflineHtml(item, "<html><body>Merhaba</body></html>");
    True(item.HasOfflineCopy);
    True(store.ReadOfflineHtml(item)!.Contains("Merhaba"));
    store.ToggleRead(item); True(item.IsRead);
    store.UpdateNote(item, "Önemli");
    var reloaded = new ReadingListStore();
    Eq(reloaded.Items.Count, 1);
    True(reloaded.Items[0].IsRead);
    Eq(reloaded.Items[0].Note, "Önemli");
    var clipPath = reloaded.OfflinePath(item.Id);
    True(File.Exists(clipPath));
    reloaded.Remove(reloaded.Items[0]);
    False(File.Exists(clipPath));
    Eq(new ReadingListStore().Items.Count, 0);
});

Test("bellek içi gizleme: ProtectInMemory ve UnprotectInMemory anahtar sıfırlanınca açılmaz", () =>
{
    var mk = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
    var blob = PasswordVault.ProtectInMemory(mk, "cok-gizli-sifre");
    False(System.Text.Encoding.UTF8.GetString(blob).Contains("cok-gizli-sifre"));
    Eq(PasswordVault.UnprotectInMemory(mk, blob), "cok-gizli-sifre");
    System.Security.Cryptography.CryptographicOperations.ZeroMemory(mk);
    var threw = false;
    try { PasswordVault.UnprotectInMemory(mk, blob); } catch (System.Security.Cryptography.CryptographicException) { threw = true; }
    True(threw, "sıfırlanan bellek anahtarı eski veriyi çözmemeli");
});

Test("klasör eşitleme: şifreler ve yer imleri şifreli birleşir, düz metin yazılmaz", () =>
{
    CleanData();
    var syncDir = Path.Combine(dataDir, "sync-cloud");
    var v1Path = Path.Combine(dataDir, "v1.vetra");
    var v1 = new PasswordVault(v1Path, new KdfParams(8192, 1, 1));
    v1.Create("sync-parola-1");
    v1.Add(new VaultEntry { Origin = "https://site1.example", Username = "u1", Password = "SIFRE-1" });
    var b1 = new BookmarkStore();
    b1.Toggle("https://bm1.example/", "BM1");

    var msg1 = FolderSync.SyncNow(v1, b1, syncDir);
    True(File.Exists(Path.Combine(syncDir, FolderSync.VaultFileName)));
    True(File.Exists(Path.Combine(syncDir, FolderSync.BookmarksFileName)));
    False(File.ReadAllText(Path.Combine(syncDir, FolderSync.VaultFileName)).Contains("SIFRE-1"));
    False(File.ReadAllText(Path.Combine(syncDir, FolderSync.BookmarksFileName)).Contains("bm1.example"));

    // İkinci cihaz: aynı şifreli yedekten kurulmuş kasa
    var v2Path = Path.Combine(dataDir, "v2.vetra");
    v1.ExportEncrypted(v2Path);
    var v2 = new PasswordVault(v2Path, new KdfParams(8192, 1, 1));
    True(v2.TryUnlock("sync-parola-1"));
    v2.Add(new VaultEntry { Origin = "https://site2.example", Username = "u2", Password = "SIFRE-2" });
    CleanData();
    var b2 = new BookmarkStore();
    b2.Toggle("https://bm2.example/", "BM2");

    FolderSync.SyncNow(v2, b2, syncDir);
    True(b2.Contains("https://bm1.example/"));
    True(b2.Contains("https://bm2.example/"));
    Eq(v2.Entries.Count, 2);

    FolderSync.SyncNow(v1, b1, syncDir);
    True(b1.Contains("https://bm2.example/"));
    Eq(v1.Entries.Count, 2);
});

Test("klasör eşitleme: silinen yer imi ve şifre geri gelmez, sonradan yeniden eklenen kalır", () =>
{
    CleanData();
    var dir = Path.Combine(dataDir, "sync-sil");
    if (Directory.Exists(dir)) Directory.Delete(dir, true);
    SyncDeletes.Enabled = true;
    try
    {
        // İki bilgisayar aynı veri klasörünü kullanamaz: her birinin silme kaydı elle saklanıp geri konur.
        var v1 = new PasswordVault(Path.Combine(dataDir, "s1.vetra"), new KdfParams(8192, 1, 1));
        v1.Create("sync-parola-1");
        v1.Add(new VaultEntry { Id = "aaa", Origin = "https://a.example", Username = "u", Password = "P-A" });
        v1.Add(new VaultEntry { Id = "bbb", Origin = "https://b.example", Username = "u", Password = "P-B" });
        var b1 = new BookmarkStore();
        b1.Toggle("https://kalsin.example/", "K");
        b1.Toggle("https://sil.example/", "S");
        FolderSync.SyncNow(v1, b1, dir);
        CleanData();
        v1.ExportEncrypted(Path.Combine(dataDir, "s2.vetra"));
        var v2 = new PasswordVault(Path.Combine(dataDir, "s2.vetra"), new KdfParams(8192, 1, 1));
        True(v2.TryUnlock("sync-parola-1"));
        var b2 = new BookmarkStore();
        FolderSync.SyncNow(v2, b2, dir);
        Eq(b2.Items.Count, 2);

        // Birinci bilgisayar siler ve eşitler: klasörden geri gelmemeli
        SyncDeletes.Save(new());
        System.Threading.Thread.Sleep(20);
        b1.Remove(b1.Find("https://sil.example/")!);
        v1.Remove("bbb");
        False(File.ReadAllText(Path.Combine(AppData.Folder, "sync-deleted.json")).Contains("sil.example"), "silinen adres düz yazıyla kalmamalı");
        FolderSync.SyncNow(v1, b1, dir);
        False(b1.Contains("https://sil.example/"));
        Eq(v1.Entries.Count, 1);
        False(File.ReadAllText(Path.Combine(dir, FolderSync.DeletedFileName)).Contains("bbb"));

        // İkinci bilgisayar silmeyi öğrenir
        SyncDeletes.Save(new());
        FolderSync.SyncNow(v2, b2, dir);
        False(b2.Contains("https://sil.example/"));
        True(b2.Contains("https://kalsin.example/"));
        Eq(v2.Entries.Single().Id, "aaa");

        // Yeniden eklenirse iki yanda da kalır
        System.Threading.Thread.Sleep(20);
        b2.Toggle("https://sil.example/", "S2");
        FolderSync.SyncNow(v2, b2, dir);
        FolderSync.SyncNow(v1, b1, dir);
        True(b1.Contains("https://sil.example/"));
        True(b2.Contains("https://sil.example/"));
    }
    finally { SyncDeletes.Enabled = false; CleanData(); }
});

Test("güncelleme: klasör bir anda değişir; içinden program çalışıyorsa eskisi bozulmadan kalır", () =>
{
    var root = Path.Combine(dataDir, "degis");
    if (Directory.Exists(root)) Directory.Delete(root, true);
    var target = Path.Combine(root, "Vetra");
    void Fill(string f, string v) { Directory.CreateDirectory(Path.Combine(f, "locales")); File.WriteAllText(Path.Combine(f, "a.txt"), v); File.WriteAllText(Path.Combine(f, "locales", "b.txt"), v); }
    string State() => File.ReadAllText(Path.Combine(target, "a.txt")) + File.ReadAllText(Path.Combine(target, "locales", "b.txt"));
    True(FolderSwap.Replace(target, f => Fill(f, "1")));          // ilk kurulum
    File.WriteAllText(Path.Combine(target, "artik.dll"), "x");
    True(FolderSwap.Replace(target, f => Fill(f, "2")));
    Eq(State(), "22");
    False(File.Exists(Path.Combine(target, "artik.dll")), "eski sürümden dosya kalmamalı");
    Eq(Directory.GetDirectories(root).Length, 1);

    // Klasörün içinden bir program çalışıyor (kurulum sırasında açılan Vetra gibi)
    var exe = Path.Combine(target, "calisan.exe");
    File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
    using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = root })!)
    {
        try
        {
            False(FolderSwap.Replace(target, f => Fill(f, "3"), attempts: 2, waitMs: 20));
            Eq(State(), "22");
            True(File.Exists(exe));
        }
        finally { p.Kill(); p.WaitForExit(); }
    }

    // Kopyalama yarıda kalırsa eski kurulum durur
    var threw = false;
    try { FolderSwap.Replace(target, f => { File.WriteAllText(Path.Combine(f, "a.txt"), "yarım"); throw new IOException("disk dolu"); }); } catch (IOException) { threw = true; }
    True(threw);
    Eq(State(), "22");

    // Ad değişirken bilgisayar kapandı: yalnızca ".eski" kaldı
    Directory.Move(target, FolderSwap.OldOf(target));
    FolderSwap.Recover(target);
    Eq(State(), "22");
    Directory.Delete(root, true);
});

Test("uzantı güncelleme: yanıt, sürüm, izin karşılaştırması ve yerine koyma", () =>
{
    Eq(Extensions.ParseUpdateCheck("<gupdate><app appid=\"x\" status=\"ok\"><updatecheck codebase=\"https://a/b.crx\" status=\"ok\" version=\"1.10.2\"/></app></gupdate>"), "1.10.2");
    True(Extensions.ParseUpdateCheck("<gupdate><app><updatecheck status=\"noupdate\"/></app></gupdate>") is null);
    True(Extensions.ParseUpdateCheck("<gupdate><app status=\"error-unknownApplication\"/></gupdate>") is null);
    True(Extensions.IsNewerVersion("1.10", "1.9.9"));
    False(Extensions.IsNewerVersion("1.0", "1.0.0.0"));
    False(Extensions.IsNewerVersion("2.0-beta", "1.0"));

    var root = Path.Combine(dataDir, "uz");
    if (Directory.Exists(root)) Directory.Delete(root, true);
    string Make(string path, string version, string extra = "")
    {
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "manifest.json"), $"{{\"name\":\"d\",\"version\":\"{version}\",\"permissions\":[\"storage\"]{extra}}}");
        return path;
    }
    var a = new string('a', 32); var b = new string('b', 32); var c = new string('c', 32);
    var ia = Make(Path.Combine(root, a), "1.0"); var ib = Make(Path.Combine(root, b), "1.0");
    var na = Make(Path.Combine(root, ".yeni", a), "1.1");
    var nb = Make(Path.Combine(root, ".yeni", b), "1.1", ",\"host_permissions\":[\"<all_urls>\"]");
    var nc = Make(Path.Combine(root, ".yeni", c), "9.0");
    False(Extensions.AsksForMore(ia, na));
    True(Extensions.AsksForMore(ib, nb), "yeni site erişimi sorulmalı");
    True(Extensions.AsksForMore(ia, Make(Path.Combine(root, "x"), "1.1", ",\"content_scripts\":[{\"matches\":[\"https://*/*\"]}]")), "yeni sayfalarda çalışan betik sorulmalı");
    Extensions.MarkReady(na); Extensions.MarkReady(nc);
    Eq(Extensions.ApplyPending(root, new[] { ia.Replace('\\', '/'), ib }), 1);
    Eq(Extensions.VersionOf(ia), "1.1");
    Eq(Extensions.VersionOf(ib), "1.0");
    False(Directory.Exists(Path.Combine(root, c)), "kaldırılmış uzantı geri gelmemeli");
    Eq(Directory.GetDirectories(Path.Combine(root, ".yeni")).Length, 0);

    var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
    True(Extensions.ShouldCheckUpdates(true, false, false, now.AddHours(-25), now));
    False(Extensions.ShouldCheckUpdates(true, true, false, now.AddHours(-25), now));
    False(Extensions.ShouldCheckUpdates(true, false, true, now.AddHours(-25), now));
    False(Extensions.ShouldCheckUpdates(false, false, false, now.AddHours(-25), now));
    False(Extensions.ShouldCheckUpdates(true, false, false, now.AddHours(-2), now));
});

Test("güncellemeler: son denetimin zamanı takvim gününe göre yazılır, bilinmeyen zaman uydurulmaz", () =>
{
    static DateTime Local(int day, int hour, int minute) => new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Local).ToUniversalTime();
    var now = Local(31, 0, 30);
    Eq(UpdateTimes.Last(Local(31, 0, 5), now), "bugün 00:05");
    Eq(UpdateTimes.Last(Local(30, 23, 50), now), "dün 23:50"); // 40 dakika önce ama dün
    Eq(UpdateTimes.Last(Local(26, 12, 0), now), "5 gün önce");
    True(UpdateTimes.Last(default, now) is null);
    True(UpdateTimes.Last(DateTime.FromFileTimeUtc(0), now) is null); // olmayan dosyanın zamanı
    True(UpdateTimes.Last(now.AddDays(2), now) is null);              // saat geri alınmış
});

Test("gelinen sayfa bilgisi: gömülü oynatıcının isteği oynatıcının adıyla gider, yol ve sorgu başka siteye sızmaz", () =>
{
    const string player = "https://oynatici.example/embed/12?anahtar=1", site = "https://www.film.example/film/ornek?u=1";
    Eq(ThirdParties.ShortReferer(player, "cdn.video.net", false), "https://oynatici.example/"); // dış sayfanın adı değil
    True(ThirdParties.ShortReferer("https://oynatici.example/", "cdn.video.net", false) is null); // zaten kısa
    True(ThirdParties.ShortReferer(player, "api.oynatici.example", false) is null);               // kendi sitesine tam gider
    True(ThirdParties.ShortReferer(player, "api.oynatici.example", true) is null);
    Eq(ThirdParties.ShortReferer(site, "cdn.video.net", false), "https://www.film.example/");
    Eq(ThirdParties.ShortReferer(site, "cdn.video.net", true), "");
    True(ThirdParties.ShortReferer(null, "cdn.video.net", true) is null); True(ThirdParties.ShortReferer("", "a.com", false) is null);
});

Test("ana sayfa kutuları: baştan kapalı, gizli pencerede kişisel olan görünmez, yazılan metin sayfaya kod olarak girmez", () =>
{
    var p = new Prefs(); var now = new DateTime(2026, 12, 31, 9, 0, 0, DateTimeKind.Utc);
    var todos = new List<TodoItem> { new() { Id = "a", Text = "<img src=x onerror=alert(1)>", Done = true }, new() { Id = "b", Text = "Ekmek al" } };
    var notes = new List<NoteItem> { new() { Id = "zz\"><b>", Title = "<script>1</script>", Body = "\n  ilk satır \nikinci" } };
    var report = new WeatherReport { Place = "<i>Ankara", Temperature = -0.4, Code = 0, FetchedUtc = now.AddMinutes(-5), Days = { new() { Date = now.Date.AddDays(1), Code = 71, Min = -2.5, Max = 6.5 } } };
    string Html(bool isPrivate) => StartWidgets.Section(p, isPrivate, new(todos, notes, report, new(), new[] { new StartWidgets.Link("<u>kapalı", "https://ornek.com/a") }, Array.Empty<StartWidgets.Link>(), new()), now);
    Eq(Html(false), ""); // hiçbiri açılmadı
    foreach (var box in StartCustomize.Boxes) box.Set(p, true);
    p.StartCountdownName = "<s>Tatil"; p.StartCountdownDate = "2027-01-10";
    var html = Html(false);
    foreach (var bad in new[] { "<img", "<script", "<i>Ankara", "zz\"><b>", "<u>", "<s>" }) False(html.Contains(bad));
    True(html.IndexOf("Ekmek al") < html.IndexOf("onerror")); // bitenler altta
    True(html.Contains("ilk satır") && !html.Contains("ikinci"));
    True(html.Contains("<b>10</b><span>g") && html.Contains("data-cz=\"toggle\"") && html.Contains("closed-open"));
    True(html.Contains("<b>0°</b>") && html.Contains("Karlı") && html.Contains(Weather.SourceUrl));
    var hidden = Html(true);
    True(hidden.Contains("w-calendar")); False(hidden.Contains("w-todo") || hidden.Contains("w-notes") || hidden.Contains("w-weather") || hidden.Contains("w-closed") || hidden.Contains("w-countdown"));
    False(StartWidgets.WeatherBody(report, new(), now.AddHours(25)).Contains("0°")); // eski hava "şimdi" diye gösterilmez
});

Test("özelleştir paneli: düzen, sıra ve manzara işler; sayfadan gelen tanınmayan değer hiçbir ayarı değiştirmez", () =>
{
    var p = new Prefs { StartShortcuts = { new() { Title = "A", Url = "https://a.com/" }, new() { Title = "B", Url = "https://b.com/" } } };
    var before = StartCustomize.Snapshot(p);
    True(StartCustomize.Apply(p, "preset", "daily"));
    True(p.StartShowTodo && p.StartShowGreeting && !p.StartShowLogo && !p.StartShowFocus);
    StartCustomize.Restore(p, before);
    True(p.StartShowLogo && !p.StartShowTodo && !p.StartShowGreeting); // "Önceki düzene dön"
    True(StartCustomize.Apply(p, "toggle", "focus")); True(p.StartShowFocus);

    True(StartCustomize.Apply(p, "boxes", "focus,bilinmeyen,todo,focus"));
    Eq(string.Join(",", StartCustomize.BoxOrder(p).Take(3)), "focus,todo,notes"); Eq(StartCustomize.BoxOrder(p).Count, StartCustomize.Boxes.Length);
    True(StartCustomize.Apply(p, "tiles", "[\"https://b.com/\",\"https://kotu.example/\",\"https://a.com/\"]"));
    Eq(string.Join(",", p.StartShortcuts.Select(s => s.Title)), "B,A"); // yalnızca sıra değişir, dışarıdan adres eklenemez

    True(StartCustomize.Apply(p, "daily", "")); True(p.StartWallpaperDaily && p.StartBackground == "wallpaper");
    var day = new DateTime(2026, 12, 31); var seen = Enumerable.Range(0, 8).Select(i => StartPage.WallpaperFor(p, day.AddDays(i))).ToHashSet();
    Eq(seen.Count, 8); Eq(StartPage.WallpaperFor(p, day.AddHours(3)), StartPage.WallpaperFor(p, day.AddHours(22))); // gün içinde değişmez
    True(StartCustomize.Apply(p, "bg", "forest-mist")); False(p.StartWallpaperDaily); Eq(StartPage.WallpaperFor(p, day), "forest-mist");
    True(StartCustomize.Apply(p, "name", "  Eren   \"><img> ")); Eq(p.StartName, "Eren \"><img>");
    p.StartShowGreeting = true;
    var page = StartPage.Build("t", "Google", Array.Empty<(string, string)>(), 0, p, isPrivate: false);
    False(page.Contains("\"><img>")); True(page.Contains("data-name=\"Eren"));
    True(StartPage.Build("t", "Google", Array.Empty<(string, string)>(), 0, p, isPrivate: true).Contains("data-name=\"\"")); // ad gizli pencerede görünmez
    True(StartPage.Build("t", "Google", Array.Empty<(string, string)>(), 0, p, knownPhoto: StartPage.PhotoKey(p)).Contains("data-keep"));

    var json = System.Text.Json.JsonSerializer.Serialize(p);
    foreach (var (action, value) in new[] { ("toggle", "SilentMode"), ("preset", "x"), ("size", "9"), ("bg", "../a"), ("tiles", "{bozuk"), ("boxes", "x"), ("countdown", "yarın|a"), ("countdown", "a"), ("SilentMode", "true"), ("accent", "#123456"), ("accent", "red;}"), ("clock", "x"), ("look", "x"), ("shape", "x"), ("mine", "") })
        False(StartCustomize.Apply(p, action, value));
    Eq(System.Text.Json.JsonSerializer.Serialize(p), json);
    var panel = StartCustomize.Panel(p, canUndo: true, hasPhoto: false, DateTime.UtcNow);
    True(panel.Contains("data-cz=\"undo\"") && panel.Contains("data:image/jpeg")); False(panel.Contains("\"><img>"));
});

Test("özelleştir: paneldeki her seçenek Ayarlar > Ana sayfa'da da var", () =>
{
    string? dir = AppContext.BaseDirectory; while (dir != null && !File.Exists(Path.Combine(dir, "src", "Vetra", "SettingsPage.Home.cs"))) dir = Path.GetDirectoryName(dir);
    var settings = File.ReadAllText(Path.Combine(dir!, "src", "Vetra", "SettingsPage.Home.cs")) + File.ReadAllText(Path.Combine(dir!, "src", "Vetra", "SettingsPage.xaml.cs"));
    var p = new Prefs { StartBackground = "wallpaper", StartShowGreeting = true, StartShowTodo = true, StartMine = new StartLayout() };
    var actions = System.Text.RegularExpressions.Regex.Matches(StartCustomize.Panel(p, true, true, DateTime.UtcNow), "data-cz=\"([a-z-]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();
    True(actions.Count > 14);
    // "all" bu sayfanın kendisini açar; "undo" ve "photo" düğmeleri kendi yordamlarıyla çalışır.
    foreach (var action in actions.Where(a => a != "all"))
        True(settings.Contains(action switch { "undo" => "HomeUndo_Click", "photo" => "PickPhoto_Click", _ => $"\"{action}\"" }));
    // Düzene dönüş kutuları, biçimi ve arka planı da geri getirir.
    var before = StartCustomize.Capture(p); True(StartCustomize.Apply(p, "preset", "focus") || StartCustomize.Apply(p, "preset", StartCustomize.Presets[2].Id)); StartCustomize.Use(p, before);
    Eq(System.Text.Json.JsonSerializer.Serialize(StartCustomize.Capture(p)), System.Text.Json.JsonSerializer.Serialize(before));
});

Test("özelleştir: \"Yeni\" etiketi kullanınca ya da bir haftada kalkar, ilk kez kurana hiç çıkmaz; benim düzenim aynen geri gelir", () =>
{
    var now = new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc); var p = new Prefs();
    bool Labelled(DateTime at) => StartCustomize.Panel(p, false, false, at).Contains("class=\"new\"");
    True(StartCustomize.ButtonBadge(p).Length > 0); True(Labelled(now));
    StartCustomize.MarkShown(p, now);
    Eq(StartCustomize.ButtonBadge(p), ""); True(Labelled(now.AddDays(6))); False(Labelled(now.AddDays(8)));
    True(StartCustomize.IsNew(p, "look", now)); True(StartCustomize.Apply(p, "look", "outline")); False(StartCustomize.IsNew(p, "look", now)); // kullanıldı
    True(StartCustomize.IsNew(p, "boxes", now)); True(StartCustomize.Apply(p, "toggle", "logo")); True(StartCustomize.IsNew(p, "boxes", now));
    True(StartCustomize.Apply(p, "toggle", "todo")); False(StartCustomize.IsNew(p, "boxes", now));
    var fresh = new Prefs(); StartCustomize.HideNew(fresh); Eq(StartCustomize.ButtonBadge(fresh), ""); False(StartCustomize.IsNew(fresh, "look", now));

    True(StartCustomize.Apply(p, "bg", "forest-mist")); True(StartCustomize.Apply(p, "shape", "round")); True(StartCustomize.Apply(p, "mine-save", ""));
    var mine = System.Text.Json.JsonSerializer.Serialize(StartCustomize.Capture(p));
    p = System.Text.Json.JsonSerializer.Deserialize<Prefs>(System.Text.Json.JsonSerializer.Serialize(p))!; // ayar dosyasından geçince de korunur
    foreach (var (a, v) in new[] { ("preset", "plain"), ("bg", "gradient"), ("shape", "square"), ("look", "clear"), ("clock", "neon"), ("labels", ""), ("size", "l") }) True(StartCustomize.Apply(p, a, v));
    False(System.Text.Json.JsonSerializer.Serialize(StartCustomize.Capture(p)) == mine);
    True(StartCustomize.Apply(p, "mine", "")); Eq(System.Text.Json.JsonSerializer.Serialize(StartCustomize.Capture(p)), mine);
});

Test("fotoğraftan renk: manzaranın baskın rengi bulunur ve koyu zeminde okunur, renksiz fotoğrafta uydurulmaz", () =>
{
    static double Hue(System.Windows.Media.Color c) { double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)), d = max - min; return ((max == c.R ? (c.G - c.B) / d : max == c.G ? 2 + (c.B - c.R) / d : 4 + (c.R - c.G) / d) * 60 + 360) % 360; }
    var desert = ThemeManager.DominantAccent(StartPage.BuiltinWallpaperBytes("desert-dunes")!)!.Value; True(Hue(desert) is > 15 and < 55, "çöl turuncu olmalı: " + desert);
    var aurora = ThemeManager.DominantAccent(StartPage.BuiltinWallpaperBytes("aurora-alaska")!)!.Value; True(Hue(aurora) is > 90 and < 185, "kuzey ışıkları yeşil olmalı: " + aurora); // geniş ama karanlık mavi gökyüzü değil
    foreach (var (id, _) in StartPage.BuiltinWallpapers)
        if (ThemeManager.DominantAccent(StartPage.BuiltinWallpaperBytes(id)!) is { } c) True(ThemeManager.Contrast(c, System.Windows.Media.Color.FromRgb(0x1C, 0x1E, 0x24)) > 4.5, id + " okunmuyor: " + c);

    var gray = new System.Windows.Media.Imaging.WriteableBitmap(8, 8, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
    gray.WritePixels(new System.Windows.Int32Rect(0, 0, 8, 8), Enumerable.Repeat((byte)150, 8 * 8 * 4).ToArray(), 32, 0);
    var png = new System.Windows.Media.Imaging.PngBitmapEncoder(); png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(gray));
    using var file = new MemoryStream(); png.Save(file);
    True(ThemeManager.DominantAccent(file.ToArray()) is null); True(ThemeManager.DominantAccent(new byte[20]) is null); // bozuk dosya da hata vermez

    var p = new Prefs { AccentColor = "#FF2A5F", StartAutoAccent = true };
    True(ThemeManager.StartCss(p, false).Contains("#FF2A5F", StringComparison.OrdinalIgnoreCase)); // fotoğraf yoksa Vetra'nın rengi
    p.StartBackground = "wallpaper"; p.StartWallpaper = "desert-dunes"; False(ThemeManager.StartCss(p, true).Contains("#FF2A5F", StringComparison.OrdinalIgnoreCase));
});

Test("şifre simgeleri: kilitli dosyada durur, site adları okunmaz, kilitlenince bellekten silinir", () =>
{
    Eq(string.Join(" ", SiteIcons.SameSite("accounts.google.com")), "accounts.google.com www.accounts.google.com google.com www.google.com");
    Eq(string.Join(" ", SiteIcons.SameSite("ali.github.io")), "ali.github.io"); // ortak alan adı başkasınındır

    var dir = Path.Combine(Path.GetTempPath(), "vetra-simge-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    try
    {
        var path = Path.Combine(dir, "vault.icons");
        var vault = new PasswordVault(Path.Combine(dir, "vault.vetra")); vault.Create("deneme parolasi 1");
        var icons = new VaultIcons(vault, path);
        var png = StartPage.BuiltinWallpaperBytes("forest-mist")!; // herhangi bir resim
        var sites = new[] { "https://gizli-banka.example", "https://gizli-banka.example", "https://simgesiz.example", "https://kapali.example" };
        Eq(icons.Missing(sites).Count, 3);
        icons.FetchAsync(icons.Missing(sites), o => o.Contains("banka") ? Task.FromResult<byte[]?>(png) : o.Contains("kapali") ? throw new System.Net.Http.HttpRequestException() : Task.FromResult<byte[]?>(null)).GetAwaiter().GetResult();
        True(icons.ImageFor(sites[0]) is not null); True(icons.ImageFor(sites[2]) is null);
        Eq(string.Join(" ", icons.Missing(sites)), "https://kapali.example"); // bulunamayan yeniden sorulmaz, ulaşılamayan sorulur
        Eq(icons.Missing(sites, again: true).Count, 2);
        False(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path)).Contains("banka"));
        vault.Lock();
        True(icons.ImageFor(sites[0]) is null); Eq(icons.Missing(sites).Count, 0);
        True(vault.TryUnlock("deneme parolasi 1")); True(new VaultIcons(vault, path).ImageFor(sites[0]) is not null); // yeniden açılınca okunur
        File.WriteAllBytes(path, new byte[5]); True(new VaultIcons(vault, path).ImageFor(sites[0]) is null); // bozuk dosya hata vermez
    }
    finally { Directory.Delete(dir, true); }
});

Test("hava durumu: şehir adı güvenle gider, konum yuvarlanır, yanıt okunur, bulunamayan yer hata sayılmaz", () =>
{
    True(Weather.PlaceUrl(" Şile&x=1 ").EndsWith("&name=%C5%9Eile%26x%3D1"));
    True(Weather.ForecastUrl(39.91987, 32.85427).Contains("latitude=39.92&longitude=32.85&")); // virgül değil nokta, yaklaşık 1 km
    var place = Weather.ParsePlace("""{"results":[{"name":"Çankaya","latitude":39.9,"longitude":32.8,"country_code":"TR","country":"Türkiye Cumhuriyeti","admin1":"Ankara"}]}""");
    Eq(place!.Value.Name, "Çankaya, Ankara");
    Eq(Weather.ParsePlace("""{"results":[{"name":"Ankara","latitude":39.9,"longitude":32.8,"country_code":"TR","admin1":"Ankara"}]}""")!.Value.Name, "Ankara");
    Eq(Weather.ParsePlace("""{"results":[{"name":"Paris","latitude":48.8,"longitude":2.3,"country_code":"FR","country":"Fransa","admin1":"Ile"}]}""")!.Value.Name, "Paris, Fransa");
    True(Weather.ParsePlace("""{"generationtime_ms":0.07}""") is null);
    var r = Weather.ParseForecast("""{"current":{"time":"2026-12-31T11:15","temperature_2m":1.2,"weather_code":3},"daily":{"time":["2026-12-31","2027-01-01"],"weather_code":[2,95],"temperature_2m_max":[4.8,6.5],"temperature_2m_min":[-2.6,-2.3]}}""", "Ankara", 39.9, 32.8, DateTime.UtcNow);
    Eq(r.Code, 3); Eq(r.Days.Count, 2); Eq(r.Days[1].Date, new DateTime(2027, 1, 1)); Eq(r.Days[1].Max, 6.5);
    Eq(Weather.Describe(95), "Gök gürültülü"); Eq(Weather.Describe(12), "Bilinmiyor");
});

Test("adres çubuğu: dosya yolu açılır, ağ yolu açılmaz ve hiçbiri arama motoruna gitmez", () =>
{
    Eq(Omnibox.ResolveTyped(@"C:\Belgeler\not 1.pdf"), "file:///C:/Belgeler/not%201.pdf");
    Eq(Omnibox.ResolveTyped("\"C:\\a#b.html\""), "file:///C:/a%23b.html");
    Eq(Omnibox.ResolveTyped("file:///C:/a.txt"), "file:///C:/a.txt");
    True(Omnibox.LocalFile(@"\\sunucu\pay\a.txt") is null);
    True(Omnibox.LocalFile("file://sunucu/pay/a.txt") is null);
    True(Omnibox.LocalFile("file:////sunucu/pay/a.txt") is null, "dört eğik çizgi de ağ yoludur");
    True(Omnibox.LocalFile("c: sürücüsü") is null);
    Eq(Omnibox.ResolveTyped("github.com"), "https://github.com");
    True(Omnibox.IsAddressLike(@"C:\Belgeler\gizli.pdf"));
    True(Omnibox.IsAddressLike(@"\\sunucu\pay"));
});

Test("başlangıç sayfası: İngilizce ve Türkçe başlık ile dil etiketi doğru üretilir", () =>
{
    var p = new Prefs();
    try
    {
        Loc.SetDictionary(new(), "en");
        var enHtml = StartPage.Build("tok1", "DuckDuckGo", Array.Empty<(string, string)>(), 0, p);
        True(enHtml.Contains("<html lang=\"en\">", StringComparison.Ordinal));
        True(enHtml.Contains("<title>New tab</title>", StringComparison.Ordinal));
        False(enHtml.Contains("{(Loc.IsEnglish", StringComparison.Ordinal));

        Loc.SetDictionary(new(), "tr");
        var trHtml = StartPage.Build("tok2", "DuckDuckGo", Array.Empty<(string, string)>(), 0, p);
        True(trHtml.Contains("<html lang=\"tr\">", StringComparison.Ordinal));
        True(trHtml.Contains("<title>Yeni sekme</title>", StringComparison.Ordinal));
    }
    finally
    {
        Loc.SetDictionary(new(), "tr");
    }
});

Test("çerez anahtar deposu (DPAPI): anahtar üretilir, kaydedilir ve aynı anahtar geri okunur", () =>
{
    CleanData();
    False(CookieKeyStore.Exists);
    var k1 = CookieKeyStore.GetOrCreate();
    Eq(k1.Length, 32);
    True(CookieKeyStore.Exists);
    var k2 = CookieKeyStore.Load();
    True(k2 is not null);
    True(k1.SequenceEqual(k2!));
    var k3 = CookieKeyStore.GetOrCreate();
    True(k1.SequenceEqual(k3));
});

Test("tuzak dosyalar: yalnızca olmayan tarayıcı klasörüne kurulur, gerçek veriye dokunmaz, kapatınca temizler", () =>
{
    var root = Path.Combine(dataDir, "honey");
    try { Directory.Delete(root, true); } catch { }
    var local = Path.Combine(root, "local"); var roaming = Path.Combine(root, "roaming");
    // Gerçek bir Chrome varmış gibi: dokunulmamalı
    var realChrome = Path.Combine(local, "Google", "Chrome", "User Data", "Default");
    Directory.CreateDirectory(realChrome);
    File.WriteAllText(Path.Combine(realChrome, "Login Data"), "GERCEK");
    var h = new Honeypot(local, roaming, Path.Combine(root, "m.txt"), Path.Combine(root, "log.txt"));
    var n = h.Arm();
    True(n >= 12); // Edge, Brave, Vivaldi, Opera: 4 x 3
    Eq(File.ReadAllText(Path.Combine(realChrome, "Login Data")), "GERCEK");
    False(File.Exists(Path.Combine(realChrome, "Network", "Cookies")));
    var edgeRoot = Path.Combine(local, "Microsoft", "Edge", "User Data");
    var edge = Path.Combine(edgeRoot, "Default", "Login Data");
    var edgeLocalState = Path.Combine(edgeRoot, "Local State");
    True(File.Exists(edge));
    True(File.Exists(edgeLocalState));
    True(File.ReadAllText(edgeLocalState).Contains("\"os_crypt\"", StringComparison.Ordinal));
    True(File.ReadAllBytes(edge).Length > 20000);
    Eq(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(edge), 0, 15), "SQLite format 3");
    Eq(h.ActiveWatcherCount, 4);
    // Değişince uyarı gelir
    var hits = new List<string>();
    h.Triggered += (p, k) => { lock (hits) hits.Add(k + "|" + p); };
    File.AppendAllText(edge, "x");
    for (int i = 0; i < 40 && hits.Count == 0; i++) Thread.Sleep(100);
    True(hits.Count > 0);
    h.Dispose();
    // Yeniden başlatma: aynı tuzaklar korunur; sonra gerçek tarayıcı gelirse çekilir ve watcher durur
    var h2 = new Honeypot(local, roaming, Path.Combine(root, "m.txt"), Path.Combine(root, "log.txt"));
    True(h2.Arm() >= 16);
    h2.Dispose();
    Directory.CreateDirectory(Path.Combine(edgeRoot, "Default", "Cache"));
    File.WriteAllText(Path.Combine(edgeRoot, "Preferences"), "{}");
    var h3 = new Honeypot(local, roaming, Path.Combine(root, "m.txt"), Path.Combine(root, "log.txt"));
    h3.Arm();
    Eq(h3.ActiveWatcherCount, 3);
    False(File.Exists(edge));
    False(File.Exists(edgeLocalState));
    True(File.Exists(Path.Combine(edgeRoot, "Preferences")));
    h3.Disarm();
    False(Directory.Exists(Path.Combine(local, "BraveSoftware")));
    False(Directory.Exists(Path.Combine(roaming, "Opera Software")));
    True(File.Exists(Path.Combine(realChrome, "Login Data")));
    try { Directory.Delete(root, true); } catch { }
});

Test("çoklu profil: doğrulama, oluşturma, güncelleme, silme ve veri klasörü yalıtımı", () =>
{
    var root = Path.Combine(dataDir, "profiles-test");
    try { Directory.Delete(root, true); } catch { }
    Directory.CreateDirectory(root);
    try
    {
        True(ProfileStore.IsValidId("default"));
        True(ProfileStore.IsValidId("p1a2b3c4d"));
        False(ProfileStore.IsValidId(""));
        False(ProfileStore.IsValidId("../a"));
        False(ProfileStore.IsValidId("p/123"));
        False(ProfileStore.IsValidId("x1234"));

        Eq(ProfileStore.ParseProfileArg(new[] { "--url=https://a", "--profile=p12ab34cd" }), "p12ab34cd");
        Eq(ProfileStore.ParseProfileArg(new[] { "--profile=../bad" }), null);

        Eq(ProfileStore.DataFolderFor(root, "default"), root);
        Eq(ProfileStore.DataFolderFor(root, "p12ab34cd"), Path.Combine(root, "Profiles", "p12ab34cd"));

        var initial = ProfileStore.Load(root);
        Eq(initial.Count, 1);
        Eq(initial[0].Id, ProfileStore.DefaultId);

        var created = ProfileStore.Create("İş", "#A16BFF", root);
        True(ProfileStore.IsValidId(created.Id));
        True(Directory.Exists(ProfileStore.DataFolderFor(root, created.Id)));
        Eq(AppData.ResolveProfileId(root, new[] { "--profile=" + created.Id }), created.Id);
        Eq(AppData.ResolveProfileId(root, new[] { "--profile=pffffffff" }), ProfileStore.DefaultId);

        var loaded = ProfileStore.Load(root);
        Eq(loaded.Count, 2);
        Eq(loaded[1].Name, "İş");
        Eq(loaded[1].Color, "#A16BFF");

        True(ProfileStore.Update(created.Id, "Banka", "#3FB97C", root));
        var updated = ProfileStore.Load(root).First(p => p.Id == created.Id);
        Eq(updated.Name, "Banka");
        Eq(updated.Color, "#3FB97C");

        False(ProfileStore.Delete(ProfileStore.DefaultId, root));
        True(ProfileStore.Delete(created.Id, root));
        False(Directory.Exists(ProfileStore.DataFolderFor(root, created.Id)));
        Eq(ProfileStore.Load(root).Count, 1);
    }
    finally
    {
        try { Directory.Delete(root, true); } catch { }
    }
});

Test("sayfa içi çeviri: uç nokta yanıtı ayrıştırılır, sayı uyuşmazsa ya da bozuksa reddedilir", () =>
{
    var ok = PageTranslator.ParseResponse("[[\"Selam Dünya\",\"en\"],[\"Sepete ekle\",\"en\"]]", 2);
    True(ok is not null && ok[0] == "Selam Dünya" && ok[1] == "Sepete ekle");
    var single = PageTranslator.ParseResponse("[\"Merhaba\"]", 1);
    True(single is not null && single[0] == "Merhaba");
    True(PageTranslator.ParseResponse("[[\"a\",\"en\"]]", 2) is null);
    True(PageTranslator.ParseResponse("bozuk", 1) is null);
    True(PageTranslator.ParseResponse("{}", 1) is null);
});

Test("hızlı indirme: parçalı indirilen dosya birebir aynı, birden çok bağlantı kullanılır, desteklemeyen sunucuda null döner", () =>
{
    var data = new byte[40 << 20];
    new Random(7).NextBytes(data);
    var dir = Path.Combine(Path.GetTempPath(), "vetra-fast-" + Guid.NewGuid().ToString("N")[..8]);
    Directory.CreateDirectory(dir);
    int port; { var tl = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); tl.Start(); port = ((System.Net.IPEndPoint)tl.LocalEndpoint).Port; tl.Stop(); }
    using var listener = new System.Net.HttpListener();
    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    listener.Start();
    var live = 0; var peak = 0; var rangeSupport = true; var slowMs = 0;
    var serve = Task.Run(async () =>
    {
        while (listener.IsListening)
        {
            System.Net.HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); } catch { return; }
            _ = Task.Run(async () =>
            {
                var n = Interlocked.Increment(ref live);
                lock (listener) peak = Math.Max(peak, n);
                try
                {
                    var rh = ctx.Request.Headers["Range"];
                    long from = 0, to = data.Length - 1;
                    if (rangeSupport && rh is not null && rh.StartsWith("bytes="))
                    {
                        var parts = rh[6..].Split('-');
                        from = long.Parse(parts[0]); if (parts[1].Length > 0) to = Math.Min(long.Parse(parts[1]), data.Length - 1);
                        ctx.Response.StatusCode = 206;
                        ctx.Response.Headers["Content-Range"] = $"bytes {from}-{to}/{data.Length}";
                    }
                    ctx.Response.ContentLength64 = to - from + 1;
                    ctx.Response.ContentType = "application/octet-stream";
                    var off = from;
                    while (off <= to)
                    {
                        var take = (int)Math.Min(65536, to - off + 1);
                        await ctx.Response.OutputStream.WriteAsync(data.AsMemory((int)off, take));
                        off += take;
                        if (slowMs > 0) await Task.Delay(slowMs);
                    }
                }
                catch { }
                finally { try { ctx.Response.Close(); } catch { } Interlocked.Decrement(ref live); }
            });
        }
    });
    try
    {
        var url = $"http://127.0.0.1:{port}/big.bin";
        SegmentedDownload.HeaderProvider none = _ => Task.FromResult<IDictionary<string, string>>(new Dictionary<string, string>());

        // 1) tam indirme
        var target = Path.Combine(dir, "big.bin");
        var d = SegmentedDownload.TryCreateAsync(url, target, none, 6, null).GetAwaiter().GetResult();
        Console.WriteLine("DBG d null? " + (d is null));
        True(d is not null);
        d!.Start();
        for (var i = 0; i < 600 && d.State == LiveState.InProgress; i++) Thread.Sleep(50);
        Console.WriteLine($"DBG state {d.State} err {d.Error} recv {d.BytesReceived} peak {peak}");
        Eq(d.State.ToString(), "Completed");
        True(File.ReadAllBytes(target).AsSpan().SequenceEqual(data));
        True(peak > 1);
        False(File.Exists(SegmentedDownload.MetaPath(target)));

        // 2) duraklat, yeni nesneyle (yeniden başlatma gibi) kaldığı yerden sürdür
        slowMs = 4;
        var target2 = Path.Combine(dir, "big2.bin");
        var d2 = SegmentedDownload.TryCreateAsync(url, target2, none, 4, null).GetAwaiter().GetResult();
        d2!.Start();
        for (var i = 0; i < 400 && d2.BytesReceived < (10 << 20); i++) Thread.Sleep(20);
        d2.Pause();
        for (var i = 0; i < 200 && d2.State != LiveState.Paused; i++) Thread.Sleep(20);
        Eq(d2.State.ToString(), "Paused");
        True(SegmentedDownload.HasPartial(target2));
        slowMs = 0;
        var d3 = SegmentedDownload.LoadPartial(url, target2, none, 4, null);
        Console.WriteLine($"DBG d3 {d3?.BytesReceived} d2state {d2.State}");
        True(d3 is not null && d3.BytesReceived > 0 && d3.BytesReceived < data.Length);
        d3!.Resume();
        for (var i = 0; i < 600 && d3.State != LiveState.Completed; i++) Thread.Sleep(50);
        Eq(d3.State.ToString(), "Completed");
        True(File.ReadAllBytes(target2).AsSpan().SequenceEqual(data));

        // 3) sunucu parçalı isteği desteklemiyorsa normal indirmeye bırakılır
        rangeSupport = false;
        True(SegmentedDownload.TryCreateAsync(url, Path.Combine(dir, "x.bin"), none, 4, null).GetAwaiter().GetResult() is null);
    }
    finally { listener.Stop(); try { Directory.Delete(dir, true); } catch { } }
});

Test("şifre sağlığı: tekrar ve zayıf şifreler bulunur, sızıntı yanıtı ayrıştırılır, yalnızca özetin ilk 5 karakteri sorulur", () =>
{
    VaultEntry E(string t, string u, string p) => new() { Title = t, Username = u, Password = p };
    var entries = new List<VaultEntry> { E("a", "x", "Kx9!vT2#pLw8zQ"), E("b", "y", "Kx9!vT2#pLw8zQ"), E("c", "z", "123456"), E("d", "w", "hunter2"), E("e", "v", "ZorBirParola-2026!") };
    var r = PasswordHealth.Analyze(entries);
    Eq(r.Reused.Count, 1); Eq(r.Reused[0].Count, 2);
    Eq(r.Weak.Count, 2);
    True(PasswordHealth.IsWeak("aaaaaaaaaaaa")); True(PasswordHealth.IsWeak("kisaparola")); False(PasswordHealth.IsWeak("ZorBirParola-2026!"));
    Eq(PasswordHealth.Sha1Hex("password"), "5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8");
    Eq(PasswordHealth.ParseRange("0018A45C4D1DEF81644B54AB7F969B88D65:1\r\n1E4C9B93F3F0682250B6CF8331B7EE68FD8:9545824\r\nFFFF:0", "1E4C9B93F3F0682250B6CF8331B7EE68FD8"), 9545824);
    Eq(PasswordHealth.ParseRange("ABC:5", "DEF"), 0);
    var asked = new List<string>();
    var hits = PasswordHealth.CheckBreachedAsync(new[] { E("p", "u", "password") }, prefix => { asked.Add(prefix); return Task.FromResult("1E4C9B93F3F0682250B6CF8331B7EE68FD8:9545824\r\n"); }).GetAwaiter().GetResult();
    Eq(asked.Count, 1); Eq(asked[0], "5BAA6");
    Eq(hits.Count, 1);
});

Test("koyu mod (Force Dark): site bazlı tercih büyük/küçük harf duyarsız saklanır", () =>
{
    var p = new Prefs();
    False(p.IsForceDarkFor("Example.com"));
    p.SetForceDarkFor("Example.COM", true);
    True(p.IsForceDarkFor("example.com"));
    Eq(p.ForceDarkHosts.Count, 1);
    Eq(p.ForceDarkHosts[0], "example.com");
    p.SetForceDarkFor("example.com", false);
    False(p.IsForceDarkFor("Example.com"));
    Eq(p.ForceDarkHosts.Count, 0);
});

Test("QR kod: sürüm seçimi, bulucu/zamanlama desenleri, deterministik çıktı ve uzunluk sınırı", () =>
{
    True(QrCode.Encode("") is null);
    True(QrCode.Encode(null) is null);
    True(QrCode.Encode(new string('a', QrCode.MaxBytes + 1)) is null);

    var q1 = QrCode.Encode("https://example.com")!;
    Eq(q1.Version, 2); // 19 byte + 2 header > V1 (16 byte) => V2 (25x25)
    Eq(q1.Size, 25);

    var shortQr = QrCode.Encode("https://a.co")!; // 12 byte => V1 (21x21)
    Eq(shortQr.Version, 1);
    Eq(shortQr.Size, 21);

    var med = QrCode.Encode("https://github.com/Erne16/Vetra/releases/tag/v0.7.1?utm_check=1234567890abcdef")!;
    True(med.Version >= 4 && med.Size == 4 * med.Version + 17);

    var longQr = QrCode.Encode("https://example.com/" + new string('x', 460))!;
    Eq(longQr.Version, 15);
    Eq(longQr.Size, 77);

    foreach (var q in new[] { shortQr, q1, med, longQr })
    {
        var n = q.Size;
        // Sol üst, sağ üst ve sol alt 7x7 bulucu desenlerinin merkezi ve dış köşesi koyu olmalı
        foreach (var (r0, c0) in new[] { (0, 0), (0, n - 7), (n - 7, 0) })
        {
            True(q[r0, c0]);
            True(q[r0 + 3, c0 + 3]);
            False(q[r0 + 1, c0 + 1]);
            True(q[r0 + 6, c0 + 6]);
        }
        // Karanlık modül
        True(q[n - 8, 8]);
        // Zamanlama deseni (satır 6 ve sütun 6)
        for (var i = 8; i < n - 8; i++)
        {
            Eq(q[6, i], i % 2 == 0);
            Eq(q[i, 6], i % 2 == 0);
        }
    }

    var q1Copy = QrCode.Encode("https://example.com")!;
    for (var r = 0; r < q1.Size; r++)
        for (var c = 0; c < q1.Size; c++)
            Eq(q1[r, c], q1Copy[r, c]);
});

Test("kullanıcı betikleri (Userscripts): desen eşleşmesi ve diske kaydet/oku", () =>
{
    var dir = Path.Combine(dataDir, "us-test");
    try { Directory.Delete(dir, true); } catch { }
    Directory.CreateDirectory(dir);
    try
    {
        True(UserScriptStore.Matches("*", "https://example.com/abc"));
        True(UserScriptStore.Matches("*.youtube.com", "https://www.youtube.com/watch?v=1"));
        True(UserScriptStore.Matches("*.youtube.com", "https://youtube.com/"));
        False(UserScriptStore.Matches("*.youtube.com", "https://notyoutube.com/"));
        True(UserScriptStore.Matches("https://github.com/Erne16/*", "https://github.com/Erne16/Vetra"));
        False(UserScriptStore.Matches("https://github.com/Erne16/*", "https://github.com/other/repo"));

        UserScriptStore.Save(new[]
        {
            new UserScriptItem { Name = "YT Dark", MatchPattern = "*.youtube.com", Code = "console.log(1)", Enabled = true },
            new UserScriptItem { Name = "Disabled", MatchPattern = "*", Code = "console.log(2)", Enabled = false },
        }, dir);
        var loaded = UserScriptStore.Load(dir);
        Eq(loaded.Count, 2);
        var matches = UserScriptStore.ForUrl("https://www.youtube.com/watch?v=1", dir);
        Eq(matches.Count, 1);
        Eq(matches[0].Name, "YT Dark");
    }
    finally { try { Directory.Delete(dir, true); } catch { } }
});

Test("özel klavye kısayolları ve yer imi güncelleme", () =>
{
    Eq(ShortcutMap.Format(System.Windows.Input.Key.LeftCtrl, true, false, false), null);
    Eq(ShortcutMap.Format(System.Windows.Input.Key.D, true, true, false), "Ctrl+Shift+D");
    var custom = new Dictionary<string, string> { ["forcedark"] = "Ctrl+Shift+D" };
    Eq(ShortcutMap.ResolveCustom(custom, System.Windows.Input.Key.D, true, true, false), "forcedark");
    Eq(ShortcutMap.ResolveCustom(custom, System.Windows.Input.Key.D, true, false, false), null);

    CleanData();
    var bm = new BookmarkStore();
    bm.Toggle("https://example.com/", "Old");
    var entry = bm.Find("https://example.com/")!;
    bm.Update(entry, "New Title", "Araçlar");
    var bm2 = new BookmarkStore();
    Eq(bm2.Find("https://example.com/")!.Title, "New Title");
    Eq(bm2.Find("https://example.com/")!.Folder, "Araçlar");

    var prefs = new Prefs { DownloadSpeedLimitKBps = 2048 };
    prefs.CustomShortcuts["qr"] = "Ctrl+Shift+Q";
    prefs.Save();
    var prefs2 = Prefs.Load();
    Eq(prefs2.DownloadSpeedLimitKBps, 2048);
    Eq(prefs2.CustomShortcuts["qr"], "Ctrl+Shift+Q");
});

Test("tema özelleştirme: 31 tema (özel dahil), 8 düzen stili, 10 desen ve dışa/içe aktarım", () =>
{
    Eq(ThemeManager.Themes.Length, 31);
    Eq(ThemeManager.UiStyles.Length, 8);
    Eq(ThemeManager.StartGradients.Length, 10);
    foreach (var t in ThemeManager.Themes)
    {
        var pal = ThemeManager.PaletteFor(t.Id);
        True(pal.Frame.StartsWith('#') && pal.Toolbar.StartsWith('#') && pal.Fg.StartsWith('#'));
    }
    True(ThemeManager.PaletteFor("sepia").Light);
    True(ThemeManager.PaletteFor("sakura").Light);
    True(ThemeManager.PaletteFor("latte").Light);
    True(ThemeManager.PaletteFor("mint").Light);
    False(ThemeManager.PaletteFor("dracula").Light);
    False(ThemeManager.PaletteFor("bilinmeyen").Light);

    var prefs = new Prefs();
    ThemeManager.ApplyUiStylePreset(prefs, "zen");
    True(prefs.VerticalTabs && prefs.VerticalTabsCompact && prefs.ContentFrame);
    Eq(prefs.TabShape, "pill");

    ThemeManager.ApplyUiStylePreset(prefs, "floating");
    False(prefs.VerticalTabs);
    True(prefs.ContentFrame);

    ThemeManager.ApplyUiStylePreset(prefs, "gamer");
    Eq(prefs.TabShape, "sharp");
    Eq(prefs.AddressBarStyle, "square");
    Eq(prefs.UiFont, "geometric");
    True(prefs.ContentFrame);

    ThemeManager.ApplyUiStylePreset(prefs, "editorial");
    Eq(prefs.UiFont, "serif");
    Eq(prefs.UiDensity, "comfortable");
    True(prefs.ContentFrame);

    prefs.ThemeName = "dracula";
    prefs.AccentColor = "#BD93F9";
    prefs.StartGradientStyle = "cosmos";
    prefs.StartShowClock = true;
    prefs.StartBgDim = 55;
    prefs.StartBgBlur = 12;
    var json = ThemeManager.ExportThemeJson(prefs);

    var target = new Prefs();
    True(ThemeManager.TryImportThemeJson(json, target));
    Eq(target.ThemeName, "dracula");
    Eq(target.AccentColor, "#BD93F9");
    Eq(target.StartGradientStyle, "cosmos");
    True(target.StartShowClock);
    Eq(target.StartBgDim, 55);
    Eq(target.StartBgBlur, 12);

    False(ThemeManager.TryImportThemeJson("not json", target));
    True(ThemeManager.TryImportThemeJson("{\"StartBgDim\":999,\"StartBgBlur\":-5}", target));
    Eq(target.StartBgDim, 70);
    Eq(target.StartBgBlur, 0);

    foreach (var (pid, _) in ThemeManager.StartGradients)
    {
        target.StartGradientStyle = pid;
        True(ThemeManager.StartBackgroundCss(target).Length > 10);
    }

    var html = StartPage.Build("tokt", "Google", Array.Empty<(string, string)>(), 0, target);
    True(html.Contains("id=\"clk\"", StringComparison.Ordinal));
    True(html.Contains("|cz|", StringComparison.Ordinal));
    target.StartGradientStyle = "grid";
    var gridHtml = StartPage.Build("tokt", "Google", Array.Empty<(string, string)>(), 0, target);
    True(gridHtml.Contains("background-size:auto,32px 32px", StringComparison.Ordinal));
});

Test("paket 1 gizlilik: oltalama listesi, site JavaScript ve pop-up tercihleri", () =>
{
    var ps = new PhishingShield();
    True(ps.IsDangerous(PhishingShield.BuiltinTestHost));
    ps.Load(new[]
    {
        "# yorum",
        "! başlık",
        "0.0.0.0 kotu-site.example",
        "127.0.0.1 trap.example.org # not",
        "||dolandirici.net^",
        "sahte-banka.com",
        "192.168.1.1",
        "com",
    });
    True(ps.IsDangerous("kotu-site.example"));
    True(ps.IsDangerous("login.kotu-site.example"));
    True(ps.IsDangerous("sub.trap.example.org"));
    True(ps.IsDangerous("dolandirici.net"));
    True(ps.IsDangerous("SAHTE-BANKA.COM"));
    False(ps.IsDangerous("ornek.com"));
    False(ps.IsDangerous("192.168.1.1"));
    False(ps.IsDangerous("com"));

    CleanData();
    var p = new Prefs
    {
        BlockFingerprinting = false,
        PhishingProtection = true,
        BlockPopups = true,
    };
    p.SetJsDisabledFor("ORNEK.COM", true);
    p.SetPopupAllowedFor("GUVENLI.ORG", true);
    p.Save();

    var loaded = Prefs.Load();
    False(loaded.BlockFingerprinting);
    True(loaded.PhishingProtection);
    True(loaded.BlockPopups);
    True(loaded.IsJsDisabledFor("ornek.com"));
    True(loaded.IsPopupAllowedFor("guvenli.org"));
    loaded.SetJsDisabledFor("ornek.com", false);
    False(loaded.IsJsDisabledFor("ORNEK.COM"));
});

Test("paket 2 üretkenlik: çalışma alanları, kenar panelleri, hızlı notlar, fare hareketleri ve oturum", () =>
{
    CleanData();

    var p = new Prefs();
    p.EnsureWorkspaces();
    True(p.Workspaces.Count >= 3);
    Eq(p.ActiveWorkspace, "default");
    p.Workspaces.Add(new WorkspaceDef { Id = "study", Name = "Ders", Color = "#A16BFF" });
    p.ActiveWorkspace = "study";
    p.EnsureSidePanels();
    Eq(p.SidePanels.Count, 4);
    p.SidePanels.Add(new SidePanelItem { Id = "github", Title = "GitHub", Url = "https://github.com" });
    p.MouseGestures = true;
    p.ShowSideRail = false;
    p.Save();

    var p2 = Prefs.Load();
    Eq(p2.ActiveWorkspace, "study");
    Eq(p2.Workspaces.Count, 4);
    Eq(p2.SidePanels.Count, 5);
    True(p2.MouseGestures);
    False(p2.ShowSideRail);

    var notes = new NotesStore("notes-test.json");
    Eq(notes.Items.Count, 0);
    var first = notes.Add("Alıntı", "Önemli nokta", "https://ornek.com/makale");
    Eq(notes.Items.Count, 1);
    notes.Update(first, "Güncel başlık", "Yeni gövde");
    var reloadedNotes = new NotesStore("notes-test.json");
    Eq(reloadedNotes.Items.Count, 1);
    Eq(reloadedNotes.Items[0].Title, "Güncel başlık");
    Eq(reloadedNotes.Items[0].Body, "Yeni gövde");
    Eq(reloadedNotes.Items[0].Url, "https://ornek.com/makale");
    True(reloadedNotes.Remove(first.Id));
    Eq(reloadedNotes.Items.Count, 0);

    var sessionTabs = new List<SessionTab>
    {
        new() { Url = "https://ornek.com", Title = "Örnek", Workspace = "study" },
    };
    SessionStore.Save(sessionTabs, 0);
    var session = SessionStore.Load();
    True(session.Tabs is not null);
    Eq(session.Tabs!.Count, 1);
    Eq(session.Tabs![0].Workspace, "study");
});

Test("paket 3 performans: uyutma süresi, uyutulmayacak siteler ve varsayılan yakınlaştırma", () =>
{
    CleanData();

    var p = new Prefs();
    Eq(p.EffectiveSleepMinutes(), 120);
    Eq(p.EffectiveDefaultZoom(), 1.0);

    p.SleepTabsMinutes = 30;
    Eq(p.EffectiveSleepMinutes(), 30);
    p.SleepTabsMinutes = 0;
    Eq(p.EffectiveSleepMinutes(), 120);
    p.SleepTabsMinutes = 9999;
    Eq(p.EffectiveSleepMinutes(), 1440);
    p.SleepTabsMinutes = 15;

    Eq(Prefs.NormalizeSleepHost("https://www.YouTube.com/watch?v=1"), "youtube.com");
    Eq(Prefs.NormalizeSleepHost("chat.openai.com/"), "chat.openai.com");
    Eq(Prefs.NormalizeSleepHost("not a host"), null);
    Eq(Prefs.NormalizeSleepHost(""), null);

    True(p.SetSleepExcludedFor("https://www.youtube.com/music", true));
    False(p.SetSleepExcludedFor("bad host", true));
    True(p.IsSleepExcludedFor("youtube.com"));
    True(p.IsSleepExcludedFor("music.youtube.com"));
    False(p.IsSleepExcludedFor("notyoutube.com"));
    True(p.SetSleepExcludedFor("youtube.com", false));
    False(p.IsSleepExcludedFor("youtube.com"));
    True(p.SetSleepExcludedFor("web.whatsapp.com", true));

    p.DefaultZoom = 1.25;
    Eq(p.EffectiveDefaultZoom(), 1.25);
    Eq(p.ZoomFor("ornek.com"), 1.25);
    p.SiteZoom["ornek.com"] = 0.9;
    Eq(p.ZoomFor("ornek.com"), 0.9);
    p.DefaultZoom = 9.0;
    Eq(p.EffectiveDefaultZoom(), 1.0);
    p.DefaultZoom = 1.1;

    p.Save();
    var loaded = Prefs.Load();
    Eq(loaded.SleepTabsMinutes, 15);
    True(loaded.IsSleepExcludedFor("web.whatsapp.com"));
    Eq(loaded.DefaultZoom, 1.1);
    Eq(loaded.ZoomFor("baska.com"), 1.1);
    Eq(loaded.ZoomFor("ornek.com"), 0.9);
});

Test("ayarlar kapsamı: çalışma alanı, kenar paneli, glance tercihleri ve not temizleme", () =>
{
    CleanData();

    var p = new Prefs();
    False(p.ShowWorkspaces); // varsayılan: yeni kullanıcıda kapalı
    False(p.ShowSideRail);
    True(p.GlanceEnabled);
    Eq(p.EffectiveSideDrawerWidth(), 380);

    p.ShowWorkspaces = true;
    p.GlanceEnabled = false;
    p.SideDrawerWidth = 460;
    Eq(p.EffectiveSideDrawerWidth(), 460);
    p.SideDrawerWidth = 10;
    Eq(p.EffectiveSideDrawerWidth(), 280);
    p.SideDrawerWidth = 320;

    p.EnsureWorkspaces();
    p.Workspaces.Add(new WorkspaceDef { Id = "custom", Name = "Özel", Color = "#E55353" });
    p.ActiveWorkspace = "custom";
    p.ResetWorkspacesToDefaults();
    Eq(p.Workspaces.Count, 3);
    Eq(p.ActiveWorkspace, "default");

    p.EnsureSidePanels();
    p.SidePanels.Clear();
    p.ResetSidePanelsToDefaults();
    Eq(p.SidePanels.Count, 4);

    p.Save();
    var loaded = Prefs.Load();
    True(loaded.ShowWorkspaces);
    False(loaded.GlanceEnabled);
    Eq(loaded.SideDrawerWidth, 320);

    var notes = new NotesStore("notes-clear-test.json");
    notes.Add("Bir", "İçerik");
    notes.Add("İki", "İçerik 2");
    Eq(notes.Items.Count, 2);
    notes.Clear();
    Eq(notes.Items.Count, 0);
    Eq(new NotesStore("notes-clear-test.json").Items.Count, 0);
});

Test("hazır duvar kağıtları: 8 gömülü JPEG yüklenir, başlangıç sayfasına işlenir ve saklanır", () =>
{
    CleanData();
    Eq(StartPage.BuiltinWallpapers.Length, 8);
    foreach (var (id, _) in StartPage.BuiltinWallpapers)
    {
        var bytes = StartPage.BuiltinWallpaperBytes(id);
        True(bytes is not null, "duvar kağıdı bulunamadı: " + id);
        True(bytes!.Length > 5000, "duvar kağıdı çok küçük: " + id);
        True(bytes[0] == 0xFF && bytes[1] == 0xD8, "JPEG değil: " + id);
    }

    var p = new Prefs { StartBackground = "wallpaper", StartWallpaper = "cyber-tokyo", StartBgDim = 42, StartBgBlur = 6 };
    p.Save();
    var loaded = Prefs.Load();
    Eq(loaded.StartBackground, "wallpaper");
    Eq(loaded.StartWallpaper, "cyber-tokyo");

    var html = StartPage.Build("tok", "Google", Array.Empty<(string, string)>(), 0, loaded);
    True(html.Contains("data:image/jpeg;base64,", StringComparison.Ordinal));
    True(html.Contains("blur(6px)", StringComparison.Ordinal));
    True(html.Contains("rgba(0,0,0,0.42)", StringComparison.Ordinal));
});

// ------------------------------------------------------------------ Motor kuralları (CEF işleyicilerinin saf mantığı)
Test("OAuth açılır penceresi: yalnızca bilinen kimlik sağlayıcılar window.opener korur", () =>
{
    True(Vetra.Cef.EnginePolicies.KeepsOpener("https://accounts.google.com/o/oauth2/v2/auth?client_id=1"));
    True(Vetra.Cef.EnginePolicies.KeepsOpener("https://github.com/login/oauth/authorize?x=1"));
    True(Vetra.Cef.EnginePolicies.KeepsOpener("https://login.microsoftonline.com/common/oauth2/v2.0/authorize"));
    False(Vetra.Cef.EnginePolicies.KeepsOpener("http://accounts.google.com/"));                  // https değil
    False(Vetra.Cef.EnginePolicies.KeepsOpener("https://accounts.google.com.evil.example/"));     // benzer alan adı
    False(Vetra.Cef.EnginePolicies.KeepsOpener("https://github.com/Erne16/vetra"));               // giriş yolu değil
    False(Vetra.Cef.EnginePolicies.KeepsOpener("https://reklam.example/popup")); False(Vetra.Cef.EnginePolicies.KeepsOpener(null));
});
Test("dosya seçme süzgeci: uzantı, MIME ve tüm dosyalar", () =>
{
    Eq(Vetra.Cef.EnginePolicies.BuildFileFilter(Array.Empty<string>(), Array.Empty<string>(), "Desteklenen", "Tüm dosyalar"), "Tüm dosyalar|*.*");
    Eq(Vetra.Cef.EnginePolicies.BuildFileFilter(new[] { ".pdf", "application/pdf" }, new[] { ".pdf", "docx" }, "D", "T"), "D|*.pdf;*.docx|T|*.*");
    True(Vetra.Cef.EnginePolicies.BuildFileFilter(new[] { "image/*" }, Array.Empty<string>(), "D", "T").Contains("*.png;*.jpg"));
    Eq(Vetra.Cef.EnginePolicies.BuildFileFilter(new[] { "foo/bar" }, Array.Empty<string>(), "D", "T"), "T|*.*");   // bilinmeyen MIME: süzgeç yok
});
Test("sekme simgesi: WPF'in çözebildiği (raster) adres seçilir, yalnızca SVG ise /favicon.ico denenir", () =>
{
    Eq(Vetra.Cef.EnginePolicies.PickFavicon(new[] { "https://github.githubassets.com/favicons/favicon-dark.svg", "https://github.githubassets.com/favicons/favicon-dark.png" }, "https://github.com/"), "https://github.githubassets.com/favicons/favicon-dark.png");
    Eq(Vetra.Cef.EnginePolicies.PickFavicon(new[] { "https://www.youtube.com/s/img/favicon.ico", "https://www.youtube.com/s/img/f32.png" }, "https://www.youtube.com/"), "https://www.youtube.com/s/img/favicon.ico");
    Eq(Vetra.Cef.EnginePolicies.PickFavicon(new[] { "https://site.example/ikon.svg" }, "https://site.example/sayfa"), "https://site.example/favicon.ico");
    Eq(Vetra.Cef.EnginePolicies.PickFavicon(new[] { "https://x.example/icon.png?v=3" }, "https://x.example/"), "https://x.example/icon.png?v=3");
    True(Vetra.Cef.EnginePolicies.PickFavicon(Array.Empty<string>(), "https://x.example/") is null);
});
Test("otomatik güncelleme: denetim kararı (sessizlik/gizli/kapalı/12 saat), kurulu kopya ve atlanan sürüm", () =>
{
    var now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
    var old = now.AddHours(-13);
    True(Updater.ShouldAutoCheck("auto", false, false, old, now));
    True(Updater.ShouldAutoCheck("notify", false, false, old, now));
    False(Updater.ShouldAutoCheck("off", false, false, old, now));
    False(Updater.ShouldAutoCheck("auto", true, false, old, now));   // Mutlak Sessizlik Modu: ağ isteği yok
    False(Updater.ShouldAutoCheck("auto", false, true, old, now));   // gizli pencere
    False(Updater.ShouldAutoCheck("auto", false, false, now.AddHours(-11), now)); // 12 saat dolmadı
    True(Updater.ShouldAutoCheck("auto", false, false, now.AddHours(-12), now));
    True(Updater.ShouldAutoCheck("auto", false, false, default, now));              // hiç denetlenmemiş
    True(Updater.ShouldAutoCheck("auto", false, false, now.AddDays(3), now));       // saat geri alınmış
    False(Updater.ShouldAutoCheck("bozuk", false, false, old, now));
    False(Updater.ShouldAutoCheck(null, false, false, old, now));

    True(Updater.IsInstalledCopy(@"C:\Users\x\AppData\Local\Programs\Vetra\Vetra.exe", @"c:\users\x\appdata\local\programs\vetra\vetra.exe"));
    False(Updater.IsInstalledCopy(@"D:\Tasinabilir\Vetra.exe", @"C:\Users\x\AppData\Local\Programs\Vetra\Vetra.exe"));
    False(Updater.IsInstalledCopy(null, @"C:\Vetra.exe"));
    False(Updater.IsInstalledCopy("", @"C:\Vetra.exe"));

    True(Updater.ShouldPromptVersion(new Version(1, 3, 0), null));
    False(Updater.ShouldPromptVersion(new Version(1, 3, 0), "1.3.0"));
    True(Updater.ShouldPromptVersion(new Version(1, 3, 1), "1.3.0")); // daha yeni sürüm yine sorulur
    True(Updater.ShouldPromptVersion(new Version(1, 3, 0), "bozuk"));
});
Test("güncelleme hazırlığı: zip-slip reddedilir, güvenli paket açılır, bozuk/eksik ready.json geçersiz, eski klasörler temizlenir", () =>
{
    var root = Path.Combine(Path.GetTempPath(), "vetra-upd-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        // Zip-slip: "..\\evil.txt" girişi klasör dışına çıkar -> reddedilmeli, hiçbir şey yazılmamalı.
        var bad = Path.Combine(root, "bad.zip");
        using (var fs = File.Create(bad)) using (var z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(z.CreateEntry("..\\evil.txt").Open()); w.Write("x");
        }
        var outDir = Path.Combine(root, "out-bad");
        var threw = false;
        try { Updater.ExtractZipSafe(bad, outDir); } catch (InvalidDataException) { threw = true; }
        True(threw);
        False(File.Exists(Path.Combine(root, "evil.txt")));

        // Güvenli paket
        var good = Path.Combine(root, "good.zip");
        using (var fs = File.Create(good)) using (var z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("Vetra.exe").Open())) w.Write("exe");
            using (var w = new StreamWriter(z.CreateEntry("locales/tr.pak").Open())) w.Write("pak");
        }
        var verDir = Path.Combine(root, "Updates", "1.3.0");
        Updater.ExtractZipSafe(good, Path.Combine(verDir, "pkg"));
        True(File.Exists(Path.Combine(verDir, "pkg", "Vetra.exe")));
        True(File.Exists(Path.Combine(verDir, "pkg", "locales", "tr.pak")));

        // Toplam boyut ve giriş sayısı sınırı
        var tooBig = false;
        try { Updater.ExtractZipSafe(good, Path.Combine(root, "out-big"), maxTotalBytes: 2); } catch (InvalidDataException) { tooBig = true; }
        True(tooBig);
        var tooMany = false;
        try { Updater.ExtractZipSafe(good, Path.Combine(root, "out-many"), maxEntries: 1); } catch (InvalidDataException) { tooMany = true; }
        True(tooMany);

        // ready.json: yok / bozuk / yanlış sürüm / yanlış özet geçersiz; doğru olan geçerli
        False(Updater.IsReadyValid(verDir, "1.3.0", "abc"));
        Updater.WriteReady(verDir, new Updater.ReadyInfo("1.3.0", "Vetra-1.3.0-win-x64.zip", "ABCDEF"));
        True(Updater.IsReadyValid(verDir, "1.3.0", "abcdef"));
        False(Updater.IsReadyValid(verDir, "1.3.1", "abcdef"));
        False(Updater.IsReadyValid(verDir, "1.3.0", "000000"));
        File.WriteAllText(Path.Combine(verDir, "ready.json"), "{bozuk");
        False(Updater.IsReadyValid(verDir, "1.3.0", "abcdef"));
        Updater.WriteReady(verDir, new Updater.ReadyInfo("1.3.0", "x.zip", "abcdef"));
        File.Delete(Path.Combine(verDir, "pkg", "Vetra.exe"));
        False(Updater.IsReadyValid(verDir, "1.3.0", "abcdef")); // paket eksik

        // Eski klasörlerin temizliği: korunan sürüm kalır, diğerleri silinir
        var updates = Path.Combine(root, "Updates");
        Directory.CreateDirectory(Path.Combine(updates, "1.2.5"));
        Directory.CreateDirectory(Path.Combine(updates, "1.3.1"));
        Updater.CleanStaleStaging(updates, "1.3.0");
        True(Directory.Exists(Path.Combine(updates, "1.3.0")));
        False(Directory.Exists(Path.Combine(updates, "1.2.5")));
        False(Directory.Exists(Path.Combine(updates, "1.3.1")));
        Updater.CleanStaleStaging(updates, null);
        False(Directory.Exists(Path.Combine(updates, "1.3.0")));
    }
    finally { try { Directory.Delete(root, true); } catch { } }
});
Test("özel tema: üç renkten palet türetilir, açık/koyu anlaşılır, geçersiz renk varsayılana düşer, dışa/içe aktarımla korunur", () =>
{
    var dark = ThemeManager.BuildCustomPalette("#101820", "#1B2735", "#F0F4F8");
    True(!dark.Light); Eq(dark.Frame, "#101820"); Eq(dark.Toolbar, "#1B2735"); Eq(dark.Fg, "#F0F4F8");
    var light = ThemeManager.BuildCustomPalette("#F4F1EA", "#FFFFFF", "#222222");
    True(light.Light);
    True(ThemeManager.BuildCustomPalette("bozuk", null, "#zzz").Frame == "#1B1D26");
    True(ThemeManager.BuildCustomPalette("#101820", "#1B2735", "#F0F4F8").Hover != dark.Frame);
    var p = new Prefs { ThemeName = "custom", CustomBg = "#112233", CustomSurface = "#223344", CustomText = "#EEEEEE", TabWidth = "wide", UiScale = 125 };
    var json = ThemeManager.ExportThemeJson(p);
    var q = new Prefs();
    True(ThemeManager.TryImportThemeJson(json, q));
    Eq(q.ThemeName, "custom"); Eq(q.CustomBg, "#112233"); Eq(q.TabWidth, "wide"); Eq(q.UiScale, 125);
    var bad = new Prefs();
    True(ThemeManager.TryImportThemeJson("{\"UiScale\":999,\"TabWidth\":\"yok\",\"CustomBg\":\"x\"}", bad));
    Eq(bad.UiScale, 100); Eq(bad.TabWidth, "normal"); Eq(bad.CustomBg, "#1B1D26");
});
Test("durum çubuğu metni uzunsa ortadan kısalır, kısaysa aynı kalır", () =>
{
    Eq(Vetra.Cef.EnginePolicies.ShortenForStatus("https://a.com/x"), "https://a.com/x");
    var u = "https://example.com/" + new string('a', 300) + "/sonu.html";
    var s = Vetra.Cef.EnginePolicies.ShortenForStatus(u);
    Eq(s.Length, 100); True(s.StartsWith("https://example.com/")); True(s.EndsWith("sonu.html")); True(s.Contains('…'));
    Eq(Vetra.Cef.EnginePolicies.ShortenForStatus(""), "");
});
Test("yanlışlıkla bırakılan dosya: web sayfasından file:// geçişi engellenir, yazılan adres engellenmez", () =>
{
    True(Vetra.Cef.EnginePolicies.IsAccidentalFileNavigation("file:///C:/a.html", "https://site.com/form", userTypedRecently: false));
    False(Vetra.Cef.EnginePolicies.IsAccidentalFileNavigation("file:///C:/a.html", "https://site.com/form", userTypedRecently: true));
    False(Vetra.Cef.EnginePolicies.IsAccidentalFileNavigation("file:///C:/a.html", "about:blank", userTypedRecently: false));
    False(Vetra.Cef.EnginePolicies.IsAccidentalFileNavigation("https://x.com/", "https://site.com/", userTypedRecently: false));
});
Test("tarayıcıdan yer imi aktarma: klasörler düzleşir, tehlikeli şemalar reddedilir, bozuk JSON güvenlidir", () =>
{
    var json = """
    {"roots":{
      "bookmark_bar":{"type":"folder","name":"Bar","children":[
        {"type":"url","name":"A","url":"https://a.example/"},
        {"type":"url","name":"Bad","url":"javascript:alert(1)"},
        {"type":"folder","name":"İş","children":[
          {"type":"url","name":"B","url":"http://b.example/x"}
        ]}
      ]},
      "other":{"type":"folder","name":"Other","children":[
        {"type":"url","name":"C","url":"https://c.example/"}
      ]}
    }}
    """;
    var items = BrowserImporter.ParseChromiumBookmarksJson(json);
    Eq(items.Count, 3);
    Eq(items[0].Folder, null); Eq(items[0].Url, "https://a.example/");
    Eq(items[1].Folder, "İş"); Eq(items[1].Url, "http://b.example/x");
    True(items[2].Folder is not null); Eq(items[2].Url, "https://c.example/");
    Eq(BrowserImporter.ParseChromiumBookmarksJson("{bozuk").Count, 0);
});
Test("aktarım: Firefox yer imleri/geçmişi ve Chromium geçmişi SQLite'tan okunur; etiket, gizli ve http dışı kayıt alınmaz", () =>
{
    [System.Runtime.InteropServices.DllImport("winsqlite3.dll")] static extern int sqlite3_open(byte[] file, out IntPtr db);
    [System.Runtime.InteropServices.DllImport("winsqlite3.dll")] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr cb, IntPtr arg, IntPtr err);
    [System.Runtime.InteropServices.DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
    static byte[] Z(string t) => System.Text.Encoding.UTF8.GetBytes(t + "\0");
    var root = Path.Combine(dataDir, "aktarim");
    var ffDir = Path.Combine(root, "Roaming", "Mozilla", "Firefox", "Profiles", "ab12.default-release");
    var crDir = Path.Combine(root, "Local", "Google", "Chrome", "User Data", "Default");
    Directory.CreateDirectory(ffDir); Directory.CreateDirectory(crDir);
    void Make(string file, string sql) { Eq(sqlite3_open(Z(file), out var db), 0); Eq(sqlite3_exec(db, Z(sql), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero), 0); sqlite3_close(db); }
    Make(Path.Combine(ffDir, "places.sqlite"), """
        CREATE TABLE moz_places(id INTEGER PRIMARY KEY, url TEXT, title TEXT, hidden INT, last_visit_date INT);
        CREATE TABLE moz_bookmarks(id INTEGER PRIMARY KEY, type INT, fk INT, parent INT, position INT, title TEXT, guid TEXT);
        INSERT INTO moz_places VALUES(1,'https://a.example/','A',0,1700000000000000),(2,'https://b.example/','B',0,1760000000000000),(3,'place:sort=8','x',0,1750000000000000),(4,'https://gizli.example/','G',1,1750000000000000),(5,'https://c.example/',NULL,0,NULL);
        INSERT INTO moz_bookmarks VALUES(1,2,NULL,0,0,'','root________'),(2,2,NULL,1,0,'menu','menu________'),(3,2,NULL,1,1,'toolbar','toolbar_____'),(4,2,NULL,1,2,'tags','tags________'),
          (5,2,NULL,3,0,'İş','x1'),(6,1,1,3,1,'Kök','x2'),(7,1,2,5,0,'Çalışma','x3'),(8,2,NULL,4,0,'etiket','x4'),(9,1,1,8,0,NULL,'x5'),(10,1,3,3,2,'kötü','x6'),(11,1,5,2,0,NULL,'x7');
        """);
    Make(Path.Combine(crDir, "History"), """
        CREATE TABLE urls(id INTEGER PRIMARY KEY, url TEXT, title TEXT, last_visit_time INT, hidden INT);
        INSERT INTO urls VALUES(1,'https://eski.example/','Eski',13300000000000000,0),(2,'https://yeni.example/','Yeni',13400000000000000,0),(3,'chrome://settings/','S',13400000000000000,0),(4,'https://gizli.example/','G',13400000000000000,1);
        """);
    var found = BrowserImporter.DetectProfiles(Path.Combine(root, "Local"), Path.Combine(root, "Roaming"));
    Eq(found.Count, 2);
    var ff = found.Single(f => f.IsFirefox); var cr = found.Single(f => !f.IsFirefox);
    Eq(ff.ProfileName, "default-release"); True(cr.BookmarksPath is null);
    var marks = BrowserImporter.ReadBookmarks(ff);
    Eq(marks.Count, 3); // etiket kopyası ve "place:" alınmaz
    Eq(marks.Single(m => m.Title == "Kök").Folder, null);
    Eq(marks.Single(m => m.Title == "Çalışma").Folder, "İş");
    True(marks.Single(m => m.Url == "https://c.example/").Folder is not null);
    var fh = BrowserImporter.ReadHistory(ff);
    Eq(string.Join(",", fh.Select(h => h.Title)), "B,A");
    Eq(fh[1].Time.ToUniversalTime(), new DateTime(2023, 11, 14, 22, 13, 20, DateTimeKind.Utc));
    var ch = BrowserImporter.ReadHistory(cr);
    Eq(string.Join(",", ch.Select(h => h.Title)), "Yeni,Eski");
    Eq(ch[0].Time.ToUniversalTime().Year, 2025);
    // Bozuk dosya hata verir (arayüz "okunamadı" der), geçici kopya kalmaz
    File.WriteAllText(Path.Combine(crDir, "History"), "bozuk dosya");
    var threw = false; try { BrowserImporter.ReadHistory(cr); } catch { threw = true; }
    True(threw);
    // Birleştirme: var olan adres korunur, tarih sırası ve üst sınır uygulanır
    var own = new[] { new PageEntry { Url = "https://a.example/", Title = "benim", Time = new DateTime(2026, 1, 1) } };
    var (merged, added) = BrowserImporter.MergeHistory(own, fh, 5000);
    Eq(added, 1); Eq(merged.Count, 2); Eq(merged.Single(m => m.Url == "https://a.example/").Title, "benim");
    Eq(BrowserImporter.MergeHistory(own, ch.Concat(fh), 2).Items.Count, 2);
});
Test("uzantı simgesi: boyut seçimi yapılır ve klasör dışına kaçış reddedilir", () =>
{
    var extDir = Path.Combine(dataDir, "ext-icon-test");
    var iconsDir = Path.Combine(extDir, "icons");
    Directory.CreateDirectory(iconsDir);
    File.WriteAllBytes(Path.Combine(iconsDir, "i32.png"), new byte[] { 1 });
    File.WriteAllBytes(Path.Combine(iconsDir, "i16.png"), new byte[] { 1 });
    File.WriteAllText(Path.Combine(extDir, "manifest.json"), "{\"name\":\"T\",\"icons\":{\"16\":\"icons/i16.png\",\"32\":\"icons/i32.png\"}}");
    Eq(Path.GetFileName(Extensions.IconPathOf(extDir)), "i32.png");
    File.WriteAllText(Path.Combine(extDir, "manifest.json"), "{\"name\":\"T\",\"icons\":{\"32\":\"../disari.png\"}}");
    True(Extensions.IconPathOf(extDir) is null);
});
Test("SHA-256 karşılaştırma ve küçük yama paketi (Vetra-Patch) seçimi", () =>
{
    var h = new string('a', 64);
    True(Updater.CompareHash(h, "  " + h.ToUpperInvariant() + "  "));
    True(Updater.CompareHash(h, string.Join("-", Enumerable.Repeat("aaaa", 16))));
    False(Updater.CompareHash(h, new string('b', 64)));
    False(Updater.CompareHash(h, "kısa"));

    var relJson = "{\"tag_name\":\"v1.3.0\",\"draft\":false,\"prerelease\":false,\"body\":\"ok\",\"assets\":[" +
        "{\"name\":\"Vetra-1.3.0-win-x64.zip\",\"browser_download_url\":\"https://github.com/Erne16/vetra/releases/download/v1.3.0/Vetra-1.3.0-win-x64.zip\"}," +
        "{\"name\":\"Vetra-Patch-1.3.0-cef158-win-x64.zip\",\"browser_download_url\":\"https://github.com/Erne16/vetra/releases/download/v1.3.0/Vetra-Patch-1.3.0-cef158-win-x64.zip\"}," +
        "{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"https://github.com/Erne16/vetra/releases/download/v1.3.0/SHA256SUMS.txt\"}," +
        "{\"name\":\"SHA256SUMS.txt.sig\",\"browser_download_url\":\"https://github.com/Erne16/vetra/releases/download/v1.3.0/SHA256SUMS.txt.sig\"}]}";
    var match = Updater.ParseRelease(relJson, "158.0.70");
    True(match is not null && match.PatchName == "Vetra-Patch-1.3.0-cef158-win-x64.zip");
    Eq(Updater.SelectPackage(match!, canApplyPatch: true).Name, "Vetra-Patch-1.3.0-cef158-win-x64.zip");
    Eq(Updater.SelectPackage(match!, canApplyPatch: false).Name, "Vetra-1.3.0-win-x64.zip");
    var mismatch = Updater.ParseRelease(relJson, "159.0.10");
    True(mismatch is not null && mismatch.PatchName is null);
    Eq(Updater.SelectPackage(mismatch!, canApplyPatch: true).Name, "Vetra-1.3.0-win-x64.zip");
});

Test("Şifreli DNS: soru doğru kurulur, yanıttan yalnızca istenen adresler okunur, bozuk yanıt reddedilir", () =>
{
    Eq(Convert.ToHexString(SecureRoute.BuildQuery("a.example", 1)), "0000010000010000000000000161076578616D706C650000010001");
    // Takma ad (CNAME, 300 sn) + iki adres (60 ve 120 sn); adlar sıkıştırılmış.
    var head = "000081800001000300000000" + "0161076578616D706C6500" + "00010001";
    var answer = Convert.FromHexString(head + "C00C00050001" + "0000012C" + "0002C00E" + "C00C00010001" + "0000003C" + "0004" + "01020304" + "C00C00010001" + "00000078" + "0004" + "05060708");
    var (addresses, ttl) = SecureRoute.ParseAnswer(answer, 1);
    Eq(string.Join(",", addresses.Select(a => a.ToString())), "1.2.3.4,5.6.7.8"); Eq(ttl, 60);
    Eq(SecureRoute.ParseAnswer(answer, 28).Addresses.Length, 0);
    foreach (var cut in new[] { 0, 5, 20, answer.Length - 1 })
    {
        var refused = false; try { SecureRoute.ParseAnswer(answer[..cut], 1); } catch (InvalidDataException) { refused = true; }
        True(refused, "eksik yanıt kabul edildi: " + cut);
    }
    Eq(SecureRoute.ForDotNet("socks4://1.2.3.4:1080"), "socks4a://1.2.3.4:1080"); Eq(SecureRoute.ForDotNet("socks5://1.2.3.4:1080"), "socks5://1.2.3.4:1080");
    True(SecureRoute.NeedsLookup("github.com"));
    foreach (var local in new[] { "localhost", "yazici", "192.168.1.1", "[::1]", "nas.local", "modem.lan" }) False(SecureRoute.NeedsLookup(local), local);
});
Test("İptal listesi: yalnızca beklenen anahtarın imzaladığı bozulmamış paket kurulur, eskisine dönülmez", () =>
{
    using var rsa = System.Security.Cryptography.RSA.Create(2048);
    var spki = rsa.ExportSubjectPublicKeyInfo();
    var signer = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(spki));
    static byte[] Field(int n, byte[] v)
    {
        var o = new List<byte>();
        void Num(int x) { while (x > 127) { o.Add((byte)(x & 127 | 128)); x >>= 7; } o.Add((byte)x); }
        Num(n << 3 | 2); Num(v.Length); o.AddRange(v); return o.ToArray();
    }
    byte[] Package(string version) => Pack(("manifest.json", $"{{\"version\":\"{version}\"}}"), ("crl-set", "liste " + version));
    byte[] Pack(params (string, string)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (n, t) in files)
                using (var w = new StreamWriter(zip.CreateEntry(n).Open())) w.Write(t);
        var body = ms.ToArray(); var signedHeader = Field(1, new byte[16]);
        var data = Encoding.ASCII.GetBytes("CRX3 SignedData\0").Concat(BitConverter.GetBytes(signedHeader.Length)).Concat(signedHeader).Concat(body).ToArray();
        var sig = rsa.SignData(data, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        var header = Field(2, Field(1, spki).Concat(Field(2, sig)).ToArray()).Concat(Field(10000, signedHeader)).ToArray();
        return Encoding.ASCII.GetBytes("Cr24").Concat(BitConverter.GetBytes(3)).Concat(BitConverter.GetBytes(header.Length)).Concat(header).Concat(body).ToArray();
    }
    var root = Path.Combine(dataDir, "crl"); var good = Package("11017");
    bool Refused(byte[] p, string key) { try { RevocationList.Install(p, root, key); return false; } catch (InvalidDataException) { return true; } }
    True(RevocationList.Installed(root) is null); True(RevocationList.NeedsUpdate(root));
    True(Refused(good, RevocationList.SignerSha256), "yabancı anahtar kabul edildi");
    var bad = (byte[])good.Clone(); bad[^30] ^= 1; True(Refused(bad, signer), "bozulmuş paket kabul edildi");
    True(Refused(good[..40], signer)); True(RevocationList.Installed(root) is null);
    RevocationList.Install(good, root, signer);
    Eq(File.ReadAllText(Path.Combine(root, "CertificateRevocation", "11017", "crl-set")), "liste 11017");
    RevocationList.Install(Package("11016"), root, signer); Eq(RevocationList.Installed(root)!.Major, 11017);
    RevocationList.Install(Package("11020"), root, signer); Eq(RevocationList.Installed(root)!.Major, 11020);
    False(Directory.Exists(Path.Combine(root, "CertificateRevocation", "hazirlanan")));

    // Mağaza uzantısı: kimlik, imzalayan anahtarın özetinden gelir.
    var extId = string.Concat(signer[..32].Select(ch => (char)('a' + Convert.ToInt32(ch.ToString(), 16))));
    var ext = Pack(("manifest.json", "{}")); True(RevocationList.VerifyExtension(ext, extId) > 12);
    bool ExtRefused(byte[] p, string id) { try { RevocationList.VerifyExtension(p, id); return false; } catch (InvalidDataException) { return true; } }
    True(ExtRefused(ext, "ddkjiahejlhfcafbddmgiahcphecmpfh"), "başka uzantının paketi kabul edildi"); True(ExtRefused(ext, "../kotu")); True(ExtRefused(ext, ""));
    var badExt = (byte[])ext.Clone(); badExt[^30] ^= 1; True(ExtRefused(badExt, extId), "bozulmuş uzantı kabul edildi");

    // Widevine paketi aynı denetimden geçer.
    const string dll = "_platform_specific/win_x64/widevinecdm.dll";
    byte[] Cdm(string v) => Pack(("manifest.json", $"{{\"version\":\"{v}\"}}"), (dll, "kitaplik " + v));
    bool CdmRefused(byte[] p, string key) { try { WidevineModule.Install(p, root, key); return false; } catch (Exception ex) when (ex is InvalidDataException or IOException) { return true; } }
    True(WidevineModule.Installed(root) is null); True(WidevineModule.NeedsUpdate(root));
    True(CdmRefused(Cdm("4.10.1.0"), WidevineModule.SignerSha256), "yabancı anahtar kabul edildi");
    var badCdm = Cdm("4.10.1.0"); badCdm[^30] ^= 1; True(CdmRefused(badCdm, signer), "bozulmuş paket kabul edildi");
    True(CdmRefused(Pack(("manifest.json", "{\"version\":\"4.10.1.0\"}")), signer), "kitaplıksız paket kabul edildi");
    True(CdmRefused(Pack(("manifest.json", "{\"version\":\"4.10.1.0\"}"), (dll, "x"), ("../../disari.txt", "x")), signer), "klasör dışına yazan paket kabul edildi");
    False(File.Exists(Path.Combine(root, "disari.txt")) || File.Exists(Path.Combine(root, "WidevineCdm", "disari.txt"))); True(WidevineModule.Installed(root) is null);
    WidevineModule.Install(Cdm("4.10.2.0"), root, signer); Eq(WidevineModule.Installed(root), new Version(4, 10, 2, 0));
    WidevineModule.Install(Cdm("4.10.1.0"), root, signer); Eq(WidevineModule.Installed(root), new Version(4, 10, 2, 0));
    Eq(File.ReadAllText(Path.Combine(root, "WidevineCdm", "4.10.2.0", dll)), "kitaplik 4.10.2.0");
    WidevineModule.Remove(root); True(WidevineModule.Installed(root) is null); True(RevocationList.Installed(root) is not null);

    string Answer(string url) => ")]}'\n{\"response\":{\"apps\":[{\"appid\":\"oimompecagnajdejgnnjijobebaeigek\",\"updatecheck\":{\"nextversion\":\"4.10.3112.0\",\"pipelines\":[{\"operations\":[{\"type\":\"download\",\"out\":{\"sha256\":\"ab\"},\"urls\":[" + url + "]}]}]}}]}}";
    var offer = WidevineModule.ParseAnswer(Answer("{\"url\":\"http://dl.google.com/a\"},{\"url\":\"https://dl.google.com/b\"}"));
    Eq(offer.Url, "https://dl.google.com/b"); Eq(offer.Version, new Version(4, 10, 3112, 0));
    foreach (var wrong in new[] { "", "{", Answer("{\"url\":\"https://dl.google.com.kotu.com/a\"}"), Answer("{\"url\":\"https://kotugoogle.com/a\"}"), "{\"response\":{}}" })
    { var no = false; try { WidevineModule.ParseAnswer(wrong); } catch (InvalidDataException) { no = true; } True(no, "kabul edildi: " + wrong); }
    True(WidevineModule.CheckRequest("158.0").Contains("crx3,download,run"));
    False(new Prefs().DrmEnabled);
});
Test("Vurgu renginin üstündeki yazı her temada okunaklı olanıdır", () =>
{
    var dark = ThemeManager.Parse("#0B1020", "#0B1020"); var white = System.Windows.Media.Colors.White;
    True(Math.Abs(ThemeManager.Contrast(white, System.Windows.Media.Colors.Black) - 21) < 0.01);
    foreach (var hex in ThemeManager.Themes.Select(t => t.DefaultAccent).Concat(ThemeManager.Accents.Select(a => a.Hex)))
    {
        var accent = ThemeManager.Parse(hex, hex); var on = ThemeManager.OnAccent(accent);
        Eq(ThemeManager.Contrast(on, accent), Math.Max(ThemeManager.Contrast(dark, accent), ThemeManager.Contrast(white, accent)));
        True(ThemeManager.Contrast(on, accent) >= 4.3, hex + " " + ThemeManager.Contrast(on, accent)); // orta tonlu mavide iki rengin de üst sınırı 4,37
    }
    foreach (var id in new[] { "gruvbox", "synthwave", "midnight", "carbon", "rose", "graphite" })
        Eq(ThemeManager.OnAccent(ThemeManager.Parse(ThemeManager.Themes.First(t => t.Id == id).DefaultAccent, "#000000")), dark);
    Eq(ThemeManager.OnAccent(ThemeManager.Parse("#1D4ED8", "#000000")), white);
});
Test("Başlangıç sayfasının yazıları seçilen düz renge göre okunur", () =>
{
    string Var(string css, string name) => System.Text.RegularExpressions.Regex.Match(css, "--" + name + ":(#[0-9A-Fa-f]{6})").Groups[1].Value;
    System.Windows.Media.Color C(string hex) => ThemeManager.Parse(hex, "#FF00FF");
    foreach (var theme in new[] { "dark", "light" })
        foreach (var bg in new[] { "#FFFFFF", "#000000", "#17181C", "#808080", "#757575", "#484C52", "#646A73", "#FFEB3B", "#0000FF", "#E53935" })
        {
            var p = new Prefs { ThemeName = theme, StartBackground = "solid", StartBackgroundColor = bg };
            var css = ThemeManager.StartCss(p, false);
            foreach (var v in new[] { "fg", "muted", "dim" }) True(ThemeManager.Contrast(C(Var(css, v)), C(bg)) >= 4.5, theme + " " + bg + " " + v + " " + Var(css, v));
            True(ThemeManager.Contrast(C(Var(css, "fg")), C(Var(css, "field"))) >= 4, theme + " " + bg + " arama kutusu");
            var logo = ThemeManager.StartLogo(p, false);
            True(ThemeManager.Contrast(C(logo.Main), C(bg)) >= 4.5 && ThemeManager.Contrast(C(logo.Wing), C(bg)) >= 1.8, theme + " " + bg + " logo");
            True(StartPage.Build("t", "Google", Array.Empty<(string, string)>(), 0, p).Contains("fill=\"" + logo.Main + "\""));
        }
    // Düz renk seçili değilken temanın kendi renkleri kalır; fotoğrafın üstünde yazı hep beyazdır.
    var gradient = new Prefs { ThemeName = "dark", StartBackgroundColor = "#FFFFFF" };
    True(ThemeManager.StartCss(gradient, false).Contains("--fg:#E8EAED")); Eq(ThemeManager.StartLogo(gradient, false).Main, "#FFFFFF");
    var photo = new Prefs { ThemeName = "light", StartBackground = "solid", StartBackgroundColor = "#FFFFFF" };
    True(ThemeManager.StartCss(photo, true).Contains("--fg:#fff")); Eq(ThemeManager.StartLogo(photo, true).Main, "#FFFFFF");
});
Test("Korumalı yayın uyarısı yalnızca ilgili sitelerde çıkar", () =>
{
    foreach (var on in new[] { false, true })
    {
        Eq(DrmSites.NoticeFor("https://www.netflix.com/tr/title/1", on), "netflix.com");
        Eq(DrmSites.NoticeFor("https://tv.apple.com/tr", on), "tv.apple.com");
        foreach (var url in new[] { "https://www.youtube.com/watch?v=x", "https://notnetflix.com/", "https://netflix.com.kotu.net/", "https://www.apple.com/tr/", "https://www.spotify.com/tr/", "http://netflix.com/", "vetra://ayarlar", "", null })
            True(DrmSites.NoticeFor(url, on) is null, url ?? "null");
    }
    Eq(DrmSites.NoticeFor("https://open.spotify.com/track/1", false), "open.spotify.com");
    True(DrmSites.NoticeFor("https://open.spotify.com/track/1", true) is null, "Widevine açıkken Spotify için uyarıldı");
});
Test("Logo her temada zemininden ayrılır, koyu temada marka renginde kalır", () =>
{
    foreach (var t in ThemeManager.Themes)
        foreach (var surface in new[] { t.Palette.Toolbar, t.Palette.Frame })
        {
            var bg = ThemeManager.Parse(surface, "#FF00FF"); var (main, wing) = ThemeManager.LogoColors(bg);
            True(ThemeManager.Contrast(main, bg) >= 7 && ThemeManager.Contrast(wing, bg) >= 1.8, t.Id + " " + surface);
            True(ThemeManager.Contrast(main, wing) >= 1.8, t.Id + " kollar birbirine karıştı");
        }
    var dark = ThemeManager.LogoColors(ThemeManager.Parse("#202228", "#000000"));
    Eq(dark.Main, System.Windows.Media.Colors.White); Eq(dark.Wing, ThemeManager.Parse("#484C52", "#000000"));
    Eq(ThemeManager.LogoColors(System.Windows.Media.Colors.White).Main, ThemeManager.Parse("#0A0A0A", "#FFFFFF"));
    True(ThemeManager.LogoImage(System.Windows.Media.Colors.White) is { IsFrozen: true, Width: 352, Height: 352 });
});
Test("Güncelleme indirme: ilerler, özet doğru, takılınca ve yarıda kesilince durur, yarım dosya kalmaz", () =>
{
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
    var root = "http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/";
    var body = new byte[900_000]; new Random(5).NextBytes(body);
    _ = Task.Run(async () =>
    {
        while (true)
        {
            var c = await listener.AcceptTcpClientAsync();
            _ = Task.Run(async () =>
            {
                try
                {
                    using var _ = c; var s = c.GetStream(); var b = new byte[4096]; var n = await s.ReadAsync(b); var path = Encoding.ASCII.GetString(b, 0, n).Split(' ')[1];
                    await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    if (path == "/tam") for (var i = 0; i < 9; i++) { await s.WriteAsync(body.AsMemory(i * 100_000, 100_000)); await Task.Delay(60); }
                    else { await s.WriteAsync(body.AsMemory(0, 200_000)); if (path == "/takilan") await Task.Delay(20_000); }
                }
                catch { }
            });
        }
    });
    using var http = new System.Net.Http.HttpClient(); var file = Path.Combine(dataDir, "indirme", "paket.zip");
    var steps = new List<(long Done, long Total)>();
    Eq(UpdateDownload.ToFileAsync(http, root + "tam", file, 1_000_000, (d, t) => steps.Add((d, t))).GetAwaiter().GetResult(), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body)).ToLowerInvariant());
    True(steps.Count >= 2 && steps[^1] == (900_000, 900_000) && steps.Zip(steps.Skip(1)).All(p => p.First.Done <= p.Second.Done), "ilerleme " + steps.Count);
    Eq(new FileInfo(file).Length, 900_000L);
    T Fails<T>(string path, long max = 1_000_000, CancellationToken ct = default) where T : Exception
    {
        try { UpdateDownload.ToFileAsync(http, root + path, file, max, stall: TimeSpan.FromMilliseconds(400), ct: ct).GetAwaiter().GetResult(); }
        catch (T ex) { False(File.Exists(file) && max > 900_000, "yarım dosya kaldı: " + path); return ex; }
        throw new Exception(path + " hata vermedi");
    }
    Eq(Fails<IOException>("takilan").Message, "Bağlantı yanıt vermiyor.");
    Fails<Exception>("kesilen"); Fails<InvalidDataException>("tam", max: 1000);
    using var cancel = new CancellationTokenSource(150); Fails<OperationCanceledException>("takilan", ct: cancel.Token);
    listener.Stop();
    True(Updater.IsTempLeftover("Vetra-update-6d8803d2d7824a7e83fb860f04dd094e")); True(Updater.IsTempLeftover("Vetra-kurulum-6d8803d2d7824a7e83fb860f04dd094e"));
    foreach (var other in new[] { "Vetra-update-", "Vetra-update-benim-klasorum", "Vetra-kurulum-6d8803d2d7824a7e83fb860f04dd094e-yedek", "Vetra" }) False(Updater.IsTempLeftover(other), other);
});
Test("Okunamayan veri dosyasının üzerine yazılmadan önce kopyası saklanır", () =>
{
    var file = "kilitli-deneme.json"; var path = Path.Combine(dataDir, file);
    File.WriteAllText(path, "[\"onemli\"]");
    // Kısa süreli kilit: beklenir ve gerçek içerik okunur.
    var brief = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    _ = Task.Run(async () => { await Task.Delay(300); brief.Dispose(); });
    Eq(AppData.Load<List<string>>(file).Single(), "onemli");
    // Uzun kilit: boş döner, ama kayıt asıl içeriği yok etmez.
    using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Eq(AppData.Load<List<string>>(file).Count, 0);
    AppData.Save(file, new List<string> { "yeni" });
    Eq(File.ReadAllText(path + ".kurtarma"), "[\"onemli\"]"); Eq(AppData.Load<List<string>>(file).Single(), "yeni");
    AppData.Save(file, new List<string> { "yeni2" }); False(File.Exists(path + ".kurtarma2")); // yalnızca okunamamış dosya için
    File.WriteAllText(path, "{bozuk"); Eq(AppData.Load<List<string>>(file).Count, 0); AppData.Save(file, new List<string>()); Eq(File.ReadAllText(path + ".kurtarma2"), "{bozuk");
    True(Directory.Exists(KnownFolders.Downloads));
});
Test("Yardımcı işlem STA'dan MTA'ya geçer", () =>
{
    var before = ApartmentState.Unknown; var after = ApartmentState.Unknown;
    var t = new Thread(() => { before = Thread.CurrentThread.GetApartmentState(); HelperApartment.Enter(); after = Thread.CurrentThread.GetApartmentState(); });
    t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
    Eq(before, ApartmentState.STA);
    Eq(after, ApartmentState.MTA);
});
Test("İndirilen dosyanın Windows simgesi türünden alınır; kısayolların içine bakılmaz", () =>
{
    var zip = ShellIcons.ForType("arşiv.zip");
    True(zip is { PixelWidth: >= 32 } && zip.IsFrozen);
    True(ReferenceEquals(zip, ShellIcons.ForType("başka.ZIP")));
    True(ShellIcons.ForType("uzantısız") is not null);
    True(ShellIcons.HasOwnIcon(@"C:\x\kurulum.EXE"));
    False(ShellIcons.HasOwnIcon(@"C:\x\a.lnk") || ShellIcons.HasOwnIcon(@"C:\x\a.url") || ShellIcons.HasOwnIcon(@"C:\x\a.zip") || ShellIcons.HasOwnIcon(@"\\sunucu\p\a.exe"));
    var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
    True(ShellIcons.ForFileAsync(notepad).GetAwaiter().GetResult() is { PixelWidth: >= 32 });
    True(ShellIcons.ForFileAsync(@"C:\olmayan\yok.exe").GetAwaiter().GetResult() is null);
});
Test("Vetra.exe Windows 10/11 uyumluluğunu bildirir (yoksa GPU işlemi çöker) ve motor kaydı geçerlidir", () =>
{
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root is not null && !File.Exists(Path.Combine(root.FullName, "src", "Vetra", "Vetra.csproj"))) root = root.Parent;
    True(root is not null);
    True(File.ReadAllText(Path.Combine(root!.FullName, "src", "Vetra", "Vetra.csproj")).Contains("<ApplicationManifest>app.manifest</ApplicationManifest>"));
    True(File.ReadAllText(Path.Combine(root.FullName, "src", "Vetra", "app.manifest")).Contains("<supportedOS Id=\"{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}\"/>"));
    using var engine = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "scripts", "engine.json")));
    True(System.Text.RegularExpressions.Regex.IsMatch(engine.RootElement.GetProperty("sha256").GetString()!, "^[0-9a-f]{64}$"));
    // Motorun etiketi "v" ile başlamamalı: sürüm iş akışını tetikler.
    False(engine.RootElement.GetProperty("tag").GetString()!.StartsWith('v'));
});

// ------------------------------------------------------------------ Sonuç
try { Directory.Delete(dataDir, recursive: true); } catch { }
Console.WriteLine();
Console.WriteLine(failures.Count == 0
    ? $"TÜMÜ GEÇTİ ({passed} test)"
    : $"{failures.Count} TEST BAŞARISIZ, {passed} geçti: {string.Join(", ", failures)}");
return failures.Count == 0 ? 0 : 1;
