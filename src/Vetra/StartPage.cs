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
    public static string Build(string token, string engineName, IReadOnlyList<(string Title, string Url)> topSites, int blockedThisSession)
    {
        var name = WebUtility.HtmlEncode(engineName);

        var tiles = new StringBuilder();
        foreach (var (title, url) in topSites)
        {
            var label = WebUtility.HtmlEncode(title);
            var letter = WebUtility.HtmlEncode(title.Length > 0 ? char.ToUpperInvariant(title[0]).ToString() : "?");
            // string.GetHashCode süreç başına rastgele; renkler her açılışta değişmesin diye kendi özetimizi kullanırız.
            var hash = 17;
            foreach (var ch in title) hash = unchecked(hash * 31 + ch);
            var hue = (int)((uint)hash % 360);
            tiles.Append($"""<a class="tile" href="#" data-url="{WebUtility.HtmlEncode(url)}"><span class="av" style="background:hsl({hue} 42% 36%)">{letter}</span><span class="lb">{label}</span></a>""");
        }
        var tileSection = tiles.Length == 0 ? "" : $"""<nav class="tiles">{tiles}</nav>""";

        var blockedLine = blockedThisSession > 0
            ? $" Bu oturumda <b>{blockedThisSession}</b> reklam ve izleyici isteği engellendi."
            : "";

        return $$"""
            <!DOCTYPE html>
            <html lang="tr">
            <head>
            <meta charset="utf-8">
            <title>Yeni sekme</title>
            <style>
              :root{color-scheme:dark}
              *{box-sizing:border-box}
              html,body{height:100%;margin:0}
              body{background:radial-gradient(1200px 600px at 50% -10%,#232738 0%,#17181c 60%);color:#e8eaed;
                font-family:"Segoe UI Variable Text","Segoe UI",system-ui,sans-serif;overflow:hidden}
              main{height:100%;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:30px;padding:0 24px 6vh}
              .brand{display:flex;align-items:center;gap:14px}
              .brand svg{width:46px;height:46px;fill:#7c9cff;filter:drop-shadow(0 4px 18px rgba(124,156,255,.35))}
              .brand h1{font-weight:300;font-size:46px;letter-spacing:.3px;margin:0}
              form{width:min(620px,92vw);position:relative}
              form svg{position:absolute;left:20px;top:50%;transform:translateY(-50%);width:20px;height:20px;fill:#a0a6b1;pointer-events:none}
              input{width:100%;padding:16px 24px 16px 52px;font-size:16px;color:#e8eaed;font-family:inherit;
                background:#2a2c34;border:1.5px solid transparent;border-radius:999px;outline:none;
                box-shadow:0 8px 30px rgba(0,0,0,.28);transition:border-color .15s,background .15s}
              input::placeholder{color:#8b909b}
              input:hover{background:#2f323a}
              input:focus{border-color:#7c9cff;background:#2a2c34}
              .tiles{display:grid;grid-template-columns:repeat(4,104px);gap:14px 18px;justify-content:center}
              .tile{display:flex;flex-direction:column;align-items:center;gap:9px;padding:12px 6px;border-radius:14px;
                text-decoration:none;color:#c9ced8;transition:background .15s,transform .15s}
              .tile:hover{background:#262830;transform:translateY(-2px)}
              .av{width:46px;height:46px;border-radius:14px;display:flex;align-items:center;justify-content:center;
                font-size:20px;font-weight:600;color:#fff}
              .lb{font-size:12.5px;max-width:96px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
              footer{position:fixed;left:0;right:0;bottom:22px;text-align:center;color:#6b7280;font-size:12.5px;padding:0 24px}
              footer b{color:#a0a6b1;font-weight:600}
            </style>
            </head>
            <body>
            <main>
              <div class="brand">
                <svg viewBox="0 0 24 24"><path d="M12 1 3 5v6c0 5.55 3.84 10.74 9 12 5.16-1.26 9-6.45 9-12V5l-9-4z"/></svg>
                <h1>Vetra</h1>
              </div>
              <form id="f">
                <svg viewBox="0 0 24 24"><path d="M15.5 14h-.79l-.28-.27A6.471 6.471 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z"/></svg>
                <input id="q" type="search" placeholder="{{name}} ile ara ya da adres yaz" autofocus autocomplete="off" spellcheck="false">
              </form>
              {{tileSection}}
            </main>
            <footer>Aramalar {{name}} ile yapılır. Vetra başka hiçbir yere veri göndermez.{{blockedLine}}</footer>
            <script>
              function go(v){ if (v) window.chrome.webview.postMessage('{{token}}|search|' + v); }
              document.getElementById('f').addEventListener('submit', function (e) {
                e.preventDefault();
                go(document.getElementById('q').value.trim());
              });
              document.addEventListener('click', function (e) {
                var t = e.target.closest ? e.target.closest('.tile') : null;
                if (t) { e.preventDefault(); go(t.getAttribute('data-url')); }
              });
            </script>
            </body>
            </html>
            """;
    }
}
