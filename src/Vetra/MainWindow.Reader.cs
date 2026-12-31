using System.IO;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace Vetra;

/// <summary>Okuma modu: Mozilla Readability.js ile makale ayıklanır, sade ve temaya uygun bir sayfada gösterilir.</summary>
public partial class MainWindow
{
    private static string? _readabilityJs;

    private static string ReadabilitySource()
    {
        if (_readabilityJs is not null) return _readabilityJs;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Readability.js")!;
        using var r = new StreamReader(s);
        return _readabilityJs = r.ReadToEnd();
    }

    private static string? _attentionJs;

    /// <summary>Dikkat kalkanı betiği; kalkanın kapalı olduğu siteler, içine konduğu koruma betiğinde elenir (bkz. ProtectionScript).</summary>
    private static string AttentionScript()
    {
        if (_attentionJs is not null) return _attentionJs;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Attention.js")!;
        using var r = new StreamReader(s);
        return _attentionJs = r.ReadToEnd();
    }

    private static string? _aacJs;

    /// <summary>Web Audio'nun açamadığı AAC seslerini Windows'a çözdüren yedek (bkz. Assets/AacDecode.js).</summary>
    private static string AacScript()
    {
        if (_aacJs is not null) return _aacJs;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("AacDecode.js")!;
        using var r = new StreamReader(s);
        return _aacJs = r.ReadToEnd();
    }

    private async Task OpenReaderAsync()
    {
        if (Current is not { } tab || CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var original = core.Source;
        try
        {
            await core.ExecuteScriptAsync(ReadabilitySource());
            var raw = await core.ExecuteScriptAsync(
                "(function(){try{if(typeof Readability==='undefined')return null;var a=new Readability(document.cloneNode(true)).parse();" +
                "return a&&a.content?JSON.stringify({t:a.title||'',b:a.byline||'',h:a.content,l:a.lang||''}):null}catch(e){return null}})()");
            if (raw is null or "null") { ShowToast("Bu sayfada okuma modunda gösterilecek bir yazı yok."); return; }
            var json = JsonSerializer.Deserialize<string>(raw);
            using var doc = JsonDocument.Parse(json!);
            var title = doc.RootElement.GetProperty("t").GetString() ?? "";
            var byline = doc.RootElement.GetProperty("b").GetString() ?? "";
            var html = doc.RootElement.GetProperty("h").GetString() ?? "";
            var lang = doc.RootElement.GetProperty("l").GetString() ?? "";
            if (html.Length > 1_500_000) html = html[..1_500_000]; // NavigateToString sınırı 2 MB
            core.NavigateToString(ReaderPage(title, byline, html, lang, original!));
            tab.Title = "Okuma modu: " + title;
        }
        catch (Exception ex) { ShowToast("Okuma modu açılamadı: " + ex.Message); }
    }

    /// <summary>
    /// Sayfa betik çalıştırmaz (CSP: script yok): Readability çıktısı sayfanın kendi DOM'undan geldiği için güvenilmez kabul edilir
    /// ve olay işleyicileri (onerror vb.) çalışamaz. Görseller http/https/data'dan yüklenir.
    /// </summary>
    private static string ReaderPage(string title, string byline, string contentHtml, string lang, string originalUrl)
    {
        string E(string s) => WebUtility.HtmlEncode(s);
        var safeLang = System.Text.RegularExpressions.Regex.IsMatch(lang, "^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})?$") ? lang : "tr";
        return $$$"""
        <!DOCTYPE html><html lang="{{{safeLang}}}"><head><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src http: https: data:; style-src 'unsafe-inline'; media-src 'none'">
        <meta name="referrer" content="no-referrer"><meta name="color-scheme" content="light dark">
        <title>{{{E(title)}}}</title>
        <style>
          body{margin:0;background:#fafaf7;color:#1d1d1f;font:19px/1.7 Georgia,'Times New Roman',serif}
          @media (prefers-color-scheme:dark){body{background:#17181a;color:#dcdcdc}a{color:#8ab4f8}}
          main{max-width:720px;margin:0 auto;padding:48px 24px 96px}
          h1{font:700 34px/1.25 'Segoe UI',system-ui,sans-serif;margin:0 0 8px}
          .meta{font:14px 'Segoe UI',system-ui,sans-serif;opacity:.65;margin-bottom:28px}
          img,video,iframe{max-width:100%;height:auto} pre{overflow:auto;padding:12px;background:rgba(127,127,127,.12);border-radius:8px}
          blockquote{margin:1em 0;padding-left:16px;border-left:3px solid rgba(127,127,127,.4);opacity:.9}
          table{border-collapse:collapse;max-width:100%;display:block;overflow:auto} td,th{border:1px solid rgba(127,127,127,.35);padding:6px 10px}
        </style></head><body><main>
        <div class="meta"><a href="{{{E(originalUrl)}}}">← Özgün sayfaya dön</a></div>
        <h1>{{{E(title)}}}</h1><div class="meta">{{{E(byline)}}}</div>
        {{{contentHtml}}}
        </main></body></html>
        """;
    }
}
