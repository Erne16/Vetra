using System.Text;

namespace Vetra;

/// <summary>Engellenen bir isteğe ağa hiç çıkmadan verilen hazır yanıt.</summary>
public sealed record RequestStub(string Mime, byte[] Body);

/// <summary>
/// Listelerin "$redirect=" kuralları: bazı siteler reklam dosyası hata verince "reklam engelleyicini kapat" der ya da asıl videoyu
/// başlatmaz. Böyle isteklere hata yerine boş ama geçerli bir yanıt verilir. İçerikler buradadır, ağdan bir şey alınmaz.
/// </summary>
public static class RequestStubs
{
    private static readonly RequestStub Script = Text("text/javascript", ""), Plain = Text("text/plain", ""), Json = Text("application/json", "{}"),
        Html = Text("text/html", "<!DOCTYPE html>"), Css = Text("text/css", ""),
        Gif = new("image/gif", Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7")),
        ShortSound = new("audio/wav", Silence(0.1)), LongSound = new("audio/wav", Silence(1)),
        Vmap = Text("text/xml", "<vmap:VMAP xmlns:vmap=\"http://www.iab.net/videosuite/vmap\" version=\"1.0\"></vmap:VMAP>"),
        Vast = Text("text/xml", "<VAST version=\"3.0\"></VAST>"),
        // Google reklam betiklerinin "reklam yok" hali: sayfanın çağrıları hata vermez, reklam yeri boş kalır.
        AdSense = Text("text/javascript", """
            (function () {
              window.adsbygoogle = { loaded: true, length: 0, push: function () {} };
              document.querySelectorAll('ins.adsbygoogle').forEach(function (e) { e.setAttribute('data-adsbygoogle-status', 'done'); e.setAttribute('data-ad-status', 'unfilled'); });
            })();
            """),
        PublisherTag = Text("text/javascript", """
            (function () {
              var any = new Proxy(function () {}, {
                get: function (t, k) {
                  if (k === Symbol.toPrimitive) return function () { return ''; };
                  if (k === Symbol.iterator) return function () { return [][Symbol.iterator](); };
                  return k === 'then' || typeof k === 'symbol' ? undefined : any;
                },
                apply: function () { return any; }, construct: function () { return any; }
              });
              var waiting = (window.googletag && window.googletag.cmd) || [];
              var base = { apiReady: true, pubadsReady: true, cmd: { push: function (f) { try { f(); } catch (e) {} return 1; } } };
              window.googletag = new Proxy(base, { get: function (t, k) { return k in t ? t[k] : any; } });
              if (Array.isArray(waiting)) waiting.forEach(base.cmd.push);
            })();
            """);

    private static readonly Dictionary<string, RequestStub> ByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["noop.js"] = Script, ["noopjs"] = Script, ["blank-js"] = Script,
        ["noop.txt"] = Plain, ["nooptext"] = Plain, ["blank-text"] = Plain,
        ["noop.json"] = Json, ["noopjson"] = Json,
        ["noop.html"] = Html, ["noopframe"] = Html, ["blank-html"] = Html,
        ["noop.css"] = Css, ["noopcss"] = Css, ["blank-css"] = Css,
        ["1x1.gif"] = Gif, ["1x1-transparent.gif"] = Gif, ["1x1-transparent-gif"] = Gif, ["2x2.png"] = Gif, ["2x2-transparent-png"] = Gif,
        ["3x2.png"] = Gif, ["3x2-transparent-png"] = Gif, ["32x32.png"] = Gif, ["32x32-transparent-png"] = Gif,
        ["noop-0.1s.mp3"] = ShortSound, ["noop-0.5s.mp3"] = ShortSound, ["noopmp3-0.1s"] = ShortSound, ["blank-mp3"] = ShortSound,
        ["noop-1s.mp4"] = LongSound, ["noopmp4-1s"] = LongSound, ["blank-mp4"] = LongSound,
        ["noop-vmap1.0.xml"] = Vmap, ["noopvmap-1.0"] = Vmap,
        ["noop-vast2.xml"] = Vast, ["noop-vast3.xml"] = Vast, ["noop-vast4.xml"] = Vast, ["noopvast-2.0"] = Vast, ["noopvast-3.0"] = Vast, ["noopvast-4.0"] = Vast,
        ["googlesyndication_adsbygoogle.js"] = AdSense, ["googlesyndication.com/adsbygoogle.js"] = AdSense, ["googlesyndication-adsbygoogle"] = AdSense,
        ["googletagservices_gpt.js"] = PublisherTag, ["googletagservices.com/gpt.js"] = PublisherTag, ["googletagservices-gpt"] = PublisherTag,
    };

    /// <summary>Listede yazan ada karşılık gelen yanıt; Vetra'da karşılığı yoksa null.</summary>
    public static RequestStub? Find(string? name) => name is not null && ByName.TryGetValue(name, out var stub) ? stub : null;

    private static RequestStub Text(string mime, string body) => new(mime, Encoding.UTF8.GetBytes(body));

    /// <summary>Sessiz ses dosyası (WAV). Video ve ses öğeleri bunu çalıp "bitti" der, böylece reklam videosu geçilmiş olur.</summary>
    private static byte[] Silence(double seconds)
    {
        const int rate = 8000;
        var size = (int)(rate * seconds);
        using var stream = new System.IO.MemoryStream();
        using var w = new System.IO.BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate); w.Write((short)1); w.Write((short)8); w.Write("data"u8); w.Write(size);
        w.Write(Enumerable.Repeat((byte)128, size).ToArray()); // 8 bit seste sessizlik 128'dir
        w.Flush();
        return stream.ToArray();
    }
}
