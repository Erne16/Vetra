using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CefSharp.Wpf.HwndHost;

namespace Vetra.Cef;

/// <summary>
/// Uzantıları yeniden başlatmadan yükler, açar/kapatır ve kaldırır. CEF'in bunun için bir işlevi yoktur; Chromium'un kendi yönetim komutları kullanılır.
/// Komutlar ağ portundan DEĞİL, yalnızca bu işlemin içinde yaşayan adsız borulardan gider: tutamaçlar alt süreçlere geçmez, dinleyen bir port açılmaz.
/// Boru yoksa ya da yanıt gelmezse yöntemler false/null döner ve arayüz eskisi gibi yeniden başlatmayı önerir.
/// </summary>
internal static class ExtensionControl
{
    public sealed record LoadedExtension(string Id, string Path, bool Enabled);

    private static AnonymousPipeServerStream? _commands, _replies;
    private static int _lastId;
    private static readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> Waiting = new();
    private static readonly SemaphoreSlim WriteGate = new(1, 1);

    /// <summary>Cef.Initialize'dan hemen önce çağrılır.</summary>
    public static void Attach(CefSettings settings)
    {
        try
        {
            _commands = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.None);
            _replies = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
            settings.CefCommandLineArgs.Add("remote-debugging-pipe", "json");
            settings.CefCommandLineArgs.Add("remote-debugging-io-pipes",
                $"{_commands.ClientSafePipeHandle.DangerousGetHandle()},{_replies.ClientSafePipeHandle.DangerousGetHandle()}");
            settings.CefCommandLineArgs.Add("enable-unsafe-extension-debugging", "1");
            // Boru açıkken Chromium kendini "otomasyon" sayar (navigator.webdriver = true) ve Google girişi gibi sayfalar tarayıcıyı reddeder.
            settings.CefCommandLineArgs.Add("disable-blink-features", "AutomationControlled");
            new Thread(ReadReplies) { IsBackground = true, Name = "Vetra uzantı kanalı" }.Start(_replies);
        }
        catch { _commands = null; }
    }

    private static void ReadReplies(object? state)
    {
        try
        {
            var pipe = (Stream)state!;
            using var message = new MemoryStream();
            var buffer = new byte[32768];
            int n;
            while ((n = pipe.Read(buffer, 0, buffer.Length)) > 0)
            {
                var start = 0;
                for (var i = 0; i < n; i++)
                {
                    if (buffer[i] != 0) continue; // iletiler sıfır baytıyla biter
                    message.Write(buffer, start, i - start);
                    start = i + 1;
                    Dispatch(message.ToArray());
                    message.SetLength(0);
                }
                message.Write(buffer, start, n - start);
            }
        }
        catch { /* motor kapandı */ }
    }

    private static void Dispatch(byte[] json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("id", out var id) && Waiting.TryRemove(id.GetInt32(), out var waiter))
                waiter.TrySetResult(doc.RootElement.Clone());
        }
        catch { }
    }

    /// <summary>Komutun "result" bölümü; hata ya da zaman aşımında null.</summary>
    private static async Task<JsonElement?> SendAsync(string method, object args, string? session = null)
    {
        if (_commands is not { } pipe) return null;
        var id = Interlocked.Increment(ref _lastId);
        var waiter = Waiting[id] = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var command = new Dictionary<string, object> { ["id"] = id, ["method"] = method, ["params"] = args };
            if (session is not null) command["sessionId"] = session;
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(command) + "\0");
            await WriteGate.WaitAsync();
            try { await Task.Run(() => { pipe.Write(bytes); pipe.Flush(); }); }
            finally { WriteGate.Release(); }
            var reply = await waiter.Task.WaitAsync(TimeSpan.FromSeconds(8));
            return reply.TryGetProperty("result", out var result) ? result : null;
        }
        catch { return null; }
        finally { Waiting.TryRemove(id, out _); }
    }

    /// <summary>Uzantıyı hemen yükler; Chromium'un verdiği kimliği döndürür, yüklenemezse null.</summary>
    public static async Task<string?> LoadAsync(string folder)
        => await SendAsync("Extensions.loadUnpacked", new { path = folder }) is { } r && r.TryGetProperty("id", out var id) ? id.GetString() : null;

    public static async Task<bool> UninstallAsync(string id) => await SendAsync("Extensions.uninstall", new { id }) is not null;

    /// <summary>Şu an motorda bulunan uzantılar; kanal yoksa null.</summary>
    public static async Task<IReadOnlyList<LoadedExtension>?> ListAsync()
    {
        if (await SendAsync("Extensions.getExtensions", new { }) is not { } r || !r.TryGetProperty("extensions", out var list)) return null;
        var found = new List<LoadedExtension>();
        foreach (var e in list.EnumerateArray())
            found.Add(new LoadedExtension(e.GetProperty("id").GetString() ?? "", e.GetProperty("path").GetString() ?? "", e.GetProperty("enabled").GetBoolean()));
        return found;
    }

    /// <summary>Uzantıyı verisini silmeden açar/kapatır. Bunu yalnızca Chromium'un uzantı sayfası yapabildiği için sayfa bir an görünmez olarak açılır.</summary>
    public static async Task<bool> SetEnabledAsync(string id, bool enabled)
    {
        if (id.Length != 32 || !id.All(c => c is >= 'a' and <= 'p')) return false; // kimlik betiğe yazılıyor
        if (await SendAsync("Target.createTarget", new { url = "chrome://extensions/", hidden = true }) is not { } created) return false;
        var target = created.GetProperty("targetId").GetString()!;
        try
        {
            if (await SendAsync("Target.attachToTarget", new { targetId = target, flatten = true }) is not { } attached) return false;
            var session = attached.GetProperty("sessionId").GetString();
            var script = $"(async()=>{{for(let i=0;i<60&&!(globalThis.chrome&&chrome.management);i++)await new Promise(r=>setTimeout(r,50));" +
                         $"await chrome.management.setEnabled('{id}',{(enabled ? "true" : "false")});return (await chrome.management.get('{id}')).enabled}})()";
            for (var attempt = 0; attempt < 5; attempt++) // sayfa henüz açılırken betik yarıda kesilebilir
            {
                if (await SendAsync("Runtime.evaluate", new { expression = script, awaitPromise = true, userGesture = true, returnByValue = true }, session) is { } r &&
                    r.TryGetProperty("result", out var value) && value.TryGetProperty("value", out var now) && now.ValueKind is (JsonValueKind.True or JsonValueKind.False))
                    return now.GetBoolean() == enabled;
                await Task.Delay(150);
            }
            return false;
        }
        finally { await SendAsync("Target.closeTarget", new { targetId = target }); }
    }
}
