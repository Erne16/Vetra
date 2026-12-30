using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Vetra;

/// <summary>Güncelleme paketini indirir. Arayüze bağlı değildir; ilerlemeyi bildirir ve takılan bağlantıda sonsuza dek beklemez.</summary>
public static class UpdateDownload
{
    /// <summary>Bu süre boyunca tek bayt gelmezse indirme bırakılır.</summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Doğrudan dosyaya yazar (belleğe almaz) ve tek geçişte SHA-256 özetini döndürür. Hata olursa ya da iptal edilirse yarım dosya silinir.
    /// </summary>
    /// <param name="progress">İnen ve toplam bayt (toplam bilinmiyorsa 0); en sık saniyede birkaç kez, indirmenin iş parçacığında çağrılır.</param>
    public static async Task<string> ToFileAsync(HttpClient http, string url, string destPath, long maxBytes, Action<long, long>? progress = null, TimeSpan? stall = null, CancellationToken ct = default)
    {
        var limit = stall ?? StallTimeout;
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var expected = resp.Content.Headers.ContentLength ?? 0;
        if (expected > maxBytes) throw new InvalidDataException("Dosya beklenenden büyük.");
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17, useAsync: true);
            var buf = new byte[1 << 17];
            long total = 0, reported = 0;
            while (true)
            {
                quiet.CancelAfter(limit);
                int n;
                try { n = await s.ReadAsync(buf, quiet.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Bağlantı yanıt vermiyor."); }
                if (n == 0) break;
                total += n;
                if (total > maxBytes) throw new InvalidDataException("Dosya beklenenden büyük.");
                await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                hash.AppendData(buf, 0, n);
                var now = Environment.TickCount64;
                if (now - reported < 250) continue;
                reported = now;
                progress?.Invoke(total, expected);
            }
            if (expected > 0 && total != expected) throw new IOException("İndirme yarıda kesildi.");
            progress?.Invoke(total, expected);
        }
        catch
        {
            try { File.Delete(destPath); } catch { }
            throw;
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
