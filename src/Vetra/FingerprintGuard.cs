using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Sitelerin cihazı tanımasını zorlaştıran betikler. Çizim ve ses izine eklenen sapma, sitenin adından ve bu oturumun gizli anahtarından türer: aynı site
/// oturum boyunca aynı izi görür (iki ölçümü karşılaştırıp sapmayı ayıklayamaz), iki site farklı iz görür (izler eşleştirilip kişi izlenemez).
/// Anahtar 128 bittir; kısa olsaydı bir site kendi sapmasından anahtarı deneyerek bulup öbür sitelerin izini hesaplayabilirdi.
/// </summary>
public static class FingerprintGuard
{
    private static readonly int[] SessionKey = MemoryMarshal.Cast<byte, int>(RandomNumberGenerator.GetBytes(16)).ToArray();

    /// <summary>Sayfaya (gömülü başka siteler dahil) eklenen betik. Çevresinde, adres çubuğundaki siteyi tutan <c>host</c> değişkeni bulunmalıdır.</summary>
    public static string PageScript(IReadOnlyCollection<string> hiddenFonts) => "(function(){\nif (window.__vetraFp) return; window.__vetraFp = true;\n" + Shared("host", hiddenFonts) + PageOnly + "\n})();";

    /// <summary>Sayfanın arka plan işçilerine (Worker) eklenen betik: orada sayfadakiyle çelişen değer görünürse hem cihaz hem korumanın kendisi anlaşılır.</summary>
    public static string WorkerScript(string topHost, IReadOnlyCollection<string> hiddenFonts) => "(function(){\n" + Shared(JsonSerializer.Serialize(topHost), hiddenFonts) + "\n})();";

    /// <summary>Robot doğrulaması (captcha) kutularının işçilerine dokunulmaz; kutular bozulursa kişi siteye giremez.</summary>
    public static bool IsCaptcha(string? workerUrl)
    {
        var blob = workerUrl?.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) == true;
        if (!Uri.TryCreate(blob ? workerUrl![5..] : workerUrl, UriKind.Absolute, out var u)) return false;
        bool Under(string d) => u.Host.Equals(d, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase);
        if (Under("challenges.cloudflare.com") || Under("hcaptcha.com") || Under("recaptcha.net") || Under("turnstile.com")) return true;
        return Under("google.com") && (blob || u.AbsolutePath.StartsWith("/recaptcha", StringComparison.Ordinal)); // blob adresinde yol yazmaz
    }

    private static string Shared(string hostExpression, IReadOnlyCollection<string> hiddenFonts) => $$"""
          var key = {{JsonSerializer.Serialize(SessionKey)}}, suffixes = {{JsonSerializer.Serialize(ThirdParties.SharedSuffixes)}}, hidden = {{JsonSerializer.Serialize(hiddenFonts)}};
          var site = (function(h){
            h = String(h || '').toLowerCase().replace(/\.$/, '');
            if (/^[\d.]+$|:/.test(h)) return h;
            var p = h.split('.'), n = 2;
            while (n < p.length && suffixes.indexOf(p.slice(-n).join('.')) >= 0) n++;
            return p.slice(-n).join('.');
          })({{hostExpression}});
          var mixed = (function(){
            var a = key[0], b = key[1], c = key[2], d = key[3];
            function rot(x, n){ return (x << n) | (x >>> (32 - n)); }
            function round(){
              a = (a + b) | 0; b = rot(b, 5) ^ a; a = rot(a, 16); c = (c + d) | 0; d = rot(d, 8) ^ c;
              a = (a + d) | 0; d = rot(d, 13) ^ a; c = (c + b) | 0; b = rot(b, 7) ^ c; c = rot(c, 16);
            }
            for (var i = 0; i <= site.length; i++) {
              var m = i < site.length ? site.charCodeAt(i) + 1 : -1;
              d ^= m; for (var r = 0; r < 8; r++) round(); a ^= m;
            }
            a ^= key[0]; b ^= key[1]; c ^= key[2]; d ^= key[3];
            for (var k = 0; k < 12; k++) round();
            return [a ^ key[2], b ^ key[3]];
          })();
          var seed = mixed[0], tone = 1 + ((mixed[1] >>> 0) / 4294967296 - 0.5) * 2e-4;
          function delta(i){ var x = (Math.imul(i + 1, 2654435761) ^ seed) >>> 0; return (x % 3) - 1; }
          function clamp(v){ return v < 0 ? 0 : v > 255 ? 255 : v; }
          function farble(img){ try { var d = img.data; for (var i = 0; i < d.length; i += 4 * 37) d[i] = clamp(d[i] + delta(i)); } catch(e){} return img; }
          function give(proto, name, value){ try { if (proto && name in proto) Object.defineProperty(proto, name, { get: function(){ return value; }, configurable: true, enumerable: true }); } catch(e){} }
          var nav = Object.getPrototypeOf(navigator);
          give(nav, 'hardwareConcurrency', 4);
          give(nav, 'deviceMemory', 4);
          try {
            if (self.OffscreenCanvas && self.OffscreenCanvasRenderingContext2D) {
              var OC = OffscreenCanvasRenderingContext2D.prototype, ogid = OC.getImageData, ocb = OffscreenCanvas.prototype.convertToBlob;
              OC.getImageData = function(){ return farble(ogid.apply(this, arguments)); };
              OffscreenCanvas.prototype.convertToBlob = function(){
                try {
                  if (this.width * this.height > 0 && this.width * this.height <= 4194304) {
                    var t = new OffscreenCanvas(this.width, this.height), x = t.getContext('2d'); x.drawImage(this, 0, 0);
                    x.putImageData(farble(ogid.call(x, 0, 0, t.width, t.height)), 0, 0);
                    return ocb.apply(t, arguments);
                  }
                } catch(e){}
                return ocb.apply(this, arguments);
              };
            }
          } catch(e){}
          try {
            [self.WebGLRenderingContext, self.WebGL2RenderingContext].forEach(function(P){
              if (!P || !P.prototype || !P.prototype.getParameter) return;
              var gp = P.prototype.getParameter;
              P.prototype.getParameter = function(p){
                if (p === 37445) return 'Generic';
                if (p === 37446) return 'Generic Renderer';
                return gp.apply(this, arguments);
              };
            });
          } catch(e){}
          // Sonradan yüklenmiş yazı tipleri: aynı adla, içinde hiçbir harf bulunmayan bir yazı tipi tanımlanır; motor o adı "var ama bu harf yok" sayıp
          // sıradakine geçer. Sitenin kendi yüklediği aynı adlı yazı tipi çalışır: bizimki en dar biçimde tanımlı olduğundan eşleşmede hep sona kalır.
          try {
            var fonts = self.fonts || (self.document && document.fonts);
            if (fonts && hidden.length && site !== 'vetra.localhost') {
              var ours = new WeakSet(), F = Object.getPrototypeOf(fonts), add = F.add, values = F.values, clear = F.clear, ready = false;
              var put = function(){ ready = true; hidden.forEach(function(n){ var f = new FontFace(n, 'local("Arial")', { unicodeRange: 'U+10FFFF', stretch: 'ultra-condensed' }); ours.add(f); add.call(fonts, f); }); };
              // İşçi daha başlamadan yazı tipi eklemek motoru çökertiyor (CEF 158). Orada yazı ancak tuvalle ölçülür: ilk tuval istenince eklenir.
              if (self.document) put();
              else if (self.OffscreenCanvas) {
                var ctx = OffscreenCanvas.prototype.getContext;
                OffscreenCanvas.prototype.getContext = function(){ if (!ready) try { put(); } catch(e){} return ctx.apply(this, arguments); };
              }
              // Gizlenen adlar sayfanın yazı tipi listesinde görünmesin; görünseydi asıl listeyi biz vermiş olurduk.
              var own = function(s){ return Array.from(values.call(s)).filter(function(f){ return !ours.has(f); }); };
              F.values = F.keys = F[Symbol.iterator] = function(){ return own(this)[Symbol.iterator](); };
              F.entries = function(){ return own(this).map(function(f){ return [f, f]; })[Symbol.iterator](); };
              F.forEach = function(cb, me){ var s = this; own(s).forEach(function(f){ cb.call(me, f, f, s); }); };
              F.clear = function(){ clear.call(this); if (ready && this === fonts) put(); };
              Object.defineProperty(F, 'size', { get: function(){ return own(this).length; }, configurable: true, enumerable: true });
            }
          } catch(e){}

        """;

    private const string PageOnly = """
          try {
            var CTX = CanvasRenderingContext2D.prototype, gid = CTX.getImageData;
            CTX.getImageData = function(){ return farble(gid.apply(this, arguments)); };
            // Sayfanın kendi tuvaline dokunulmaz: gürültü yalnızca dışarı verilen kopyaya eklenir.
            var copyOf = function(c){
              var t = document.createElement('canvas'); t.width = c.width; t.height = c.height;
              var x = t.getContext('2d'); x.drawImage(c, 0, 0);
              x.putImageData(farble(gid.call(x, 0, 0, t.width, t.height)), 0, 0);
              return t;
            };
            ['toDataURL', 'toBlob'].forEach(function(name){
              var original = HTMLCanvasElement.prototype[name];
              HTMLCanvasElement.prototype[name] = function(){
                try { if (this.width * this.height > 0 && this.width * this.height <= 4194304) return original.apply(copyOf(this), arguments); } catch(e){}
                return original.apply(this, arguments);
              };
            });
          } catch(e){}
          try {
            var seen = new WeakMap(), AB = AudioBuffer.prototype, gcd = AB.getChannelData, cfc = AB.copyFromChannel;
            AB.getChannelData = function(ch){
              var a = gcd.apply(this, arguments);
              try {
                var done = seen.get(this); if (!done) seen.set(this, done = {});
                if (!done[ch]) { done[ch] = 1; for (var i = 0; i < a.length; i += 7) a[i] *= tone; } // on binde birden az: duyulmaz
              } catch(e){}
              return a;
            };
            AB.copyFromChannel = function(to, ch){ try { this.getChannelData(ch); } catch(e){} return cfc.apply(this, arguments); };
          } catch(e){}
          try { if ('getBattery' in Navigator.prototype) Navigator.prototype.getBattery = function(){ return Promise.reject(new DOMException('Not allowed', 'NotAllowedError')); }; } catch(e){}
          // Ekran: gerçek ölçü yerine onu içine alan en yaygın ölçü. Tam ekranda gerçek ölçü verilir; oynatıcılar tam ekranı pencereyle karşılaştırarak anlar.
          try {
            var S = Screen.prototype, read = function(n){ return Object.getOwnPropertyDescriptor(S, n).get; }, rw = read('width'), rh = read('height');
            var size = function(){
              var w = rw.call(screen), h = rh.call(screen), long = Math.max(w, h), short = Math.min(w, h);
              if (document.fullscreenElement || (innerWidth >= w && innerHeight >= h)) return [w, h, 0];
              var common = [[1920, 1080], [2560, 1440], [3840, 2160]];
              for (var i = 0; i < common.length; i++) if (long <= common[i][0] && short <= common[i][1]) return w >= h ? [common[i][0], common[i][1], 48] : [common[i][1], common[i][0], 48];
              return [w, h, 48];
            };
            var live = function(o, n, get){
              if (!(n in o)) return;
              Object.defineProperty(o, n, { get: get, set: function(v){ if (o === window) Object.defineProperty(o, n, { value: v, writable: true, configurable: true, enumerable: true }); }, configurable: true, enumerable: true });
            };
            live(S, 'width', function(){ return size()[0]; });
            live(S, 'height', function(){ return size()[1]; });
            live(S, 'availWidth', function(){ return size()[0]; });
            live(S, 'availHeight', function(){ var s = size(); return s[1] - s[2]; });
            live(S, 'availLeft', function(){ return 0; });
            live(S, 'availTop', function(){ return 0; });
            live(window, 'outerWidth', function(){ return innerWidth; });
            live(window, 'outerHeight', function(){ return innerHeight; });
            ['screenX', 'screenY', 'screenLeft', 'screenTop'].forEach(function(n){ live(window, n, function(){ return 0; }); });
          } catch(e){}
        """;
}

/// <summary>Bu bilgisayara sonradan (Office'le ya da elle) yüklenmiş yazı tipleri. Windows'un kendi yazı tipleri herkeste aynı olduğundan gizlenmez.</summary>
public static class InstalledFonts
{
    private static readonly HashSet<string> Windows = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arial", "Arial Black", "Bahnschrift", "Calibri", "Calibri Light", "Cambria", "Cambria Math", "Candara", "Candara Light", "Cascadia Code", "Cascadia Mono",
        "Comic Sans MS", "Consolas", "Constantia", "Corbel", "Corbel Light", "Courier", "Courier New", "Ebrima", "Fixedsys", "Franklin Gothic Medium", "Gabriola", "Gadugi",
        "Georgia", "HoloLens MDL2 Assets", "Impact", "Ink Free", "Javanese Text", "Leelawadee UI", "Leelawadee UI Semilight", "Lucida Console", "Lucida Sans Unicode",
        "Malgun Gothic", "Malgun Gothic Semilight", "Marlett", "MingLiU-ExtB", "MingLiU_HKSCS-ExtB", "MingLiU_MSCS-ExtB", "Modern", "Mongolian Baiti", "MS Gothic", "MS PGothic", "MS UI Gothic",
        "MS Sans Serif", "MS Serif", "MV Boli", "Myanmar Text", "Nirmala UI", "Nirmala UI Semilight", "Nirmala Text", "Nirmala Text Semilight", "NSimSun", "Palatino Linotype", "PMingLiU-ExtB", "Roman",
        "Sans Serif Collection", "Script", "SimSun", "SimSun-ExtB", "SimSun-ExtG", "Small Fonts", "Sylfaen", "Symbol", "System", "Tahoma", "Terminal", "Times New Roman", "Trebuchet MS",
        "Verdana", "Webdings", "Wingdings",
    };
    // Kalınlık ve genişlik başına ayrı ad taşıyan Windows aileleri ("Segoe UI Semibold", "Sitka Text", "Bahnschrift Light Condensed").
    private static readonly string[] WindowsFamilies = { "Segoe ", "Sitka ", "Bahnschrift ", "Cascadia ", "Yu Gothic", "Microsoft " };

    /// <summary>Bir kez okunur: yeni yüklenen yazı tipi Vetra yeniden açılınca gizlenir.</summary>
    public static IReadOnlyList<string> Hidden => _hidden.Value;
    private static readonly Lazy<IReadOnlyList<string>> _hidden = new(() => { try { return Extra(Read()); } catch { return Array.Empty<string>(); } });

    public static IReadOnlyList<string> Extra(IEnumerable<string> installed) => installed
        .Where(n => n.Length > 0 && n[0] != '@' && !Windows.Contains(n) && !WindowsFamilies.Any(f => n.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    public static List<string> Read()
    {
        var names = new List<string>();
        var dc = GetDC(IntPtr.Zero);
        try
        {
            var all = new LogFont { Charset = 1, FaceName = "" }; // 1: bütün yazı kümeleri
            FontFound found = (ref LogFont font, IntPtr _, uint _, IntPtr _) => { names.Add(font.FaceName); return 1; };
            EnumFontFamiliesEx(dc, ref all, found, IntPtr.Zero, 0);
            GC.KeepAlive(found);
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
        return names;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, Charset, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName;
    }
    private delegate int FontFound(ref LogFont font, IntPtr metrics, uint type, IntPtr data);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumFontFamiliesExW")] private static extern int EnumFontFamiliesEx(IntPtr dc, ref LogFont font, FontFound found, IntPtr data, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
}
