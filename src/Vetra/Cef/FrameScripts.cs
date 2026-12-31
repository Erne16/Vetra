using System.IO;
using System.Text;
using System.Text.Json;
using CefSharp;
using CefSharp.Callback;

namespace Vetra.Cef;

/// <summary>
/// Sayfaya gömülü başka sitelerin çerçevelerine de belge betiği ekler. Chromium her yabancı siteyi ayrı bir işlemde çalıştırır ve sayfaya eklenen
/// betikler oraya geçmez: parmak izi koruması ve listelerin site kuralları tam da izleyicilerin bulunduğu yerde çalışmıyordu.
/// Motor, yeni bir yabancı çerçeveyi ilk satırı çalışmadan bekletir; betikler eklenir ve çerçeve hemen bırakılır.
/// </summary>
internal sealed class FrameScripts : IDevToolsMessageObserver
{
    // "Bekle" ayarı süzgece bakmaz: sayfaların arka plan işçileri de (Worker, AudioWorklet) bekletilir. Süzgeçte olmazlarsa bağlanmaz ve sonsuza dek takılırlar.
    private const string AutoAttach = "\"method\":\"Target.setAutoAttach\",\"params\":{\"autoAttach\":true,\"waitForDebuggerOnStart\":true,\"flatten\":true,\"filter\":[{\"type\":\"iframe\"},{\"type\":\"worker\"},{\"type\":\"worklet\"}]}";
    private static readonly byte[] AttachedPrefix = Encoding.ASCII.GetBytes("{\"method\":\"Target.attachedToTarget\"");

    private readonly object _gate = new();
    private readonly List<(string Id, string Command)> _scripts = new();
    private volatile string[] _commands = Array.Empty<string>();
    private IRegistration? _registration;
    private volatile IBrowserHost? _host;
    private volatile bool _disposed;
    /// <summary>(Sayfanın adresi, işçinin adresi) → işçi başlamadan önce çalışacak betik ya da null.</summary>
    public volatile Func<string?, string, string?>? WorkerScript;
    private int _lastId = 1_000_000_000; // CefSharp'ın kendi komut numaralarıyla çakışmasın

    /// <summary>Sekmenin motoru hazır olunca, ilk sayfadan önce bir kez çağrılır.</summary>
    public void Attach(IBrowserHost host)
    {
        if (_disposed) return; // sekme hazırlanırken kapatıldı: sahipsiz kalan kaydı bellek temizliği bırakırdı
        _host = host;
        _registration = host.AddDevToolsMessageObserver(this);
        Send(null, AutoAttach);
    }

    public void Add(string id, string script)
    {
        // Komut bir kez hazırlanır: betik büyük olabilir, bir sayfada onlarca çerçeve bulunabilir.
        var command = "\"method\":\"Page.addScriptToEvaluateOnNewDocument\",\"params\":{\"source\":" + JsonSerializer.Serialize(script) + "}";
        lock (_gate) { _scripts.Add((id, command)); _commands = _scripts.Select(s => s.Command).ToArray(); }
    }

    public void Remove(string id)
    {
        lock (_gate) { _scripts.RemoveAll(s => s.Id == id); _commands = _scripts.Select(s => s.Command).ToArray(); }
    }

    private void Send(string? session, string command)
        => _host?.SendDevToolsMessage($"{{\"id\":{Interlocked.Increment(ref _lastId)},{command}{(session is null ? "" : $",\"sessionId\":\"{session}\"")}}}");

    /// <summary>Motorun arayüz iş parçacığında gelir; <paramref name="browser"/> ve <paramref name="message"/> yalnızca bu çağrı boyunca geçerlidir. Yalnızca "çerçeve bağlandı" iletisine bakılır, kalanı ayrıştırılmaz.</summary>
    public bool OnDevToolsMessage(IBrowser browser, Stream message)
    {
        try
        {
            Span<byte> head = stackalloc byte[AttachedPrefix.Length];
            if (message.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length || !head.SequenceEqual(AttachedPrefix)) return true;
            message.Position = 0;
            using var doc = JsonDocument.Parse(message);
            var args = doc.RootElement.GetProperty("params");
            var session = args.GetProperty("sessionId").GetString()!;
            var info = args.GetProperty("targetInfo");
            var type = info.GetProperty("type").GetString();
            string? worker = null;
            if (type == "worker") try { worker = WorkerScript?.Invoke(browser.MainFrame?.Url, info.GetProperty("url").GetString() ?? ""); } catch { /* korumasız başlasın, takılmasın */ }
            // Motor çerçeveyi bekletmeye bu ileti döndükten SONRA başlar: "devam et" hemen gönderilirse boşa gider ve çerçeve hiç açılmaz.
            _ = CefSharp.Cef.UIThreadTaskFactory.StartNew(() => Prepare(session, type == "iframe", worker));
        }
        catch { /* sekme bu arada kapandı */ }
        return true;
    }

    private void Prepare(string session, bool frame, string? worker)
    {
        try
        {
            try
            {
                if (frame)
                {
                    Send(session, "\"method\":\"Page.enable\"");
                    foreach (var command in _commands) Send(session, command);
                }
                if (worker is not null) Send(session, "\"method\":\"Runtime.evaluate\",\"params\":{\"silent\":true,\"expression\":" + JsonSerializer.Serialize(worker) + "}");
                Send(session, AutoAttach); // içindeki çerçeveler ve işçiler
            }
            finally { Send(session, "\"method\":\"Runtime.runIfWaitingForDebugger\""); } // ne olursa olsun çerçeve bekletilmesin
        }
        catch { /* sekme bu arada kapandı */ }
    }

    public void OnDevToolsEvent(IBrowser browser, string method, Stream parameters) { }
    public void OnDevToolsMethodResult(IBrowser browser, int messageId, bool success, Stream result) { }
    public void OnDevToolsAgentAttached(IBrowser browser) { }
    public void OnDevToolsAgentDetached(IBrowser browser) { }

    /// <summary>Motorun arayüz iş parçacığında çağrılır.</summary>
    public void Dispose()
    {
        _disposed = true;
        try { _registration?.Dispose(); } catch { }
        _registration = null;
        _host = null;
    }
}
