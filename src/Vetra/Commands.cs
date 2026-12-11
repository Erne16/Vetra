using System.Text;

namespace Vetra;

/// <summary>Komut paleti için bulanık eşleştirme. Saf mantık: Türkçe harfler (ç ş ğ ı ö ü, İ) sadeleştirilerek karşılaştırılır.</summary>
public static class Fuzzy
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(ch switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ç' or 'ç' => 'c', 'Ş' or 'ş' => 's', 'Ğ' or 'ğ' => 'g', 'Ö' or 'ö' => 'o', 'Ü' or 'ü' => 'u',
                _ => char.ToLowerInvariant(ch),
            });
        }
        return sb.ToString();
    }

    /// <summary>0 = eşleşmedi; büyük sayı = daha iyi. Tüm sorgu sözcükleri (boşlukla ayrılmış) eşleşmelidir.</summary>
    public static int Score(string? query, string? text)
    {
        var q = Normalize(query).Trim();
        var t = Normalize(text);
        if (q.Length == 0) return 1;
        if (t.Length == 0) return 0;
        var total = 0;
        foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var s = ScoreWord(word, t);
            if (s == 0) return 0;
            total += s;
        }
        return total;
    }

    private static int ScoreWord(string w, string t)
    {
        var i = t.IndexOf(w, StringComparison.Ordinal);
        if (i >= 0)
        {
            var wordStart = i == 0 || !char.IsLetterOrDigit(t[i - 1]);
            return 1000 + (wordStart ? 300 : 0) + (i == 0 ? 200 : 0) - Math.Min(i, 100) - Math.Min(t.Length - w.Length, 100) / 4;
        }
        // Harfler sırayla (aralarda boşluk olabilir) geçiyorsa: zayıf eşleşme. En az 3 harf, yoksa gürültü olur.
        if (w.Length < 3) return 0;
        var pos = 0; var gaps = 0; var last = -1;
        foreach (var c in w)
        {
            pos = t.IndexOf(c, pos);
            if (pos < 0) return 0;
            if (last >= 0 && pos != last + 1) gaps++;
            last = pos; pos++;
        }
        return Math.Max(1, 400 - gaps * 40 - last);
    }

    public static List<T> Rank<T>(IEnumerable<T> items, string? query, Func<T, string> text, int max)
        => items.Select(x => (Item: x, Score: Score(query, text(x))))
                .Where(x => x.Score > 0).OrderByDescending(x => x.Score).Take(max).Select(x => x.Item).ToList();
}
