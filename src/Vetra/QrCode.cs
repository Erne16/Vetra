using System.Text;

namespace Vetra;

/// <summary>Üretilmiş QR kod matrisi: Size x Size boyutunda siyah (true) / beyaz (false) modüller.</summary>
public sealed class QrMatrix
{
    public int Version { get; }
    public int Size { get; }
    public bool[,] Modules { get; }

    public QrMatrix(int version, int size, bool[,] modules)
    {
        Version = version;
        Size = size;
        Modules = modules;
    }

    public bool this[int row, int col] => Modules[row, col];
}

/// <summary>Dış kütüphane ve internet olmadan yerel ISO/IEC 18004 (sürüm 1–15) QR kod üreticisi.</summary>
public static class QrCode
{
    public const int MaxBytes = 520;

    private sealed record EcSpec(int Version, int EcBits, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)
    {
        public int TotalData => G1Blocks * G1Data + G2Blocks * G2Data;
    }

    // ISO/IEC 18004 Tablo 9: Sürüm 1–15 EC-M (ecBits = 0) ve en uzun adresler için Sürüm 15 EC-L (ecBits = 1).
    private static readonly EcSpec[] Specs =
    {
        new(1,  0, 10, 1, 16, 0,  0),
        new(2,  0, 16, 1, 28, 0,  0),
        new(3,  0, 26, 1, 44, 0,  0),
        new(4,  0, 18, 2, 32, 0,  0),
        new(5,  0, 24, 2, 43, 0,  0),
        new(6,  0, 16, 4, 27, 0,  0),
        new(7,  0, 18, 4, 31, 0,  0),
        new(8,  0, 22, 2, 38, 2, 39),
        new(9,  0, 22, 3, 36, 2, 37),
        new(10, 0, 26, 4, 43, 1, 44),
        new(11, 0, 30, 1, 50, 4, 51),
        new(12, 0, 22, 6, 36, 2, 37),
        new(13, 0, 22, 8, 37, 1, 38),
        new(14, 0, 24, 4, 40, 5, 41),
        new(15, 0, 24, 5, 41, 5, 42),
        new(15, 1, 22, 5, 87, 1, 88),
    };

    private static readonly int[][] AlignCoords =
    {
        Array.Empty<int>(), // 0 (kullanılmaz)
        Array.Empty<int>(), // 1
        new[] { 6, 18 },
        new[] { 6, 22 },
        new[] { 6, 26 },
        new[] { 6, 30 },
        new[] { 6, 34 },
        new[] { 6, 22, 38 },
        new[] { 6, 24, 42 },
        new[] { 6, 26, 46 },
        new[] { 6, 28, 50 },
        new[] { 6, 30, 54 },
        new[] { 6, 32, 58 },
        new[] { 6, 34, 62 },
        new[] { 6, 26, 46, 66 },
        new[] { 6, 26, 48, 70 },
    };

    public static QrMatrix? Encode(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var data = Encoding.UTF8.GetBytes(text);
        if (data.Length == 0 || data.Length > MaxBytes) return null;

        EcSpec? spec = null;
        foreach (var s in Specs)
        {
            var ccBits = s.Version < 10 ? 8 : 16;
            var neededBits = 4 + ccBits + data.Length * 8;
            if (neededBits <= s.TotalData * 8) { spec = s; break; }
        }
        if (spec is null) return null;

        var codewords = BuildDataCodewords(data, spec);
        var stream = AddErrorCorrectionAndInterleave(codewords, spec);

        var n = 4 * spec.Version + 17;
        var modules = new bool[n, n];
        var isFunction = new bool[n, n];

        DrawFunctionPatterns(modules, isFunction, spec.Version, n);
        DrawCodewords(modules, isFunction, n, stream);

        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, n, mask);
            DrawFormatBits(modules, isFunction, n, spec.EcBits, mask);
            var penalty = EvaluatePenalty(modules, n);
            if (penalty < bestPenalty) { bestPenalty = penalty; bestMask = mask; }
            ApplyMask(modules, isFunction, n, mask); // geri al
        }

        ApplyMask(modules, isFunction, n, bestMask);
        DrawFormatBits(modules, isFunction, n, spec.EcBits, bestMask);
        if (spec.Version >= 7) DrawVersionBits(modules, isFunction, n, spec.Version);

        return new QrMatrix(spec.Version, n, modules);
    }

    private static byte[] BuildDataCodewords(byte[] data, EcSpec spec)
    {
        var totalBits = spec.TotalData * 8;
        var bits = new List<bool>(totalBits);
        AppendBits(bits, 0b0100, 4); // Byte modu
        AppendBits(bits, data.Length, spec.Version < 10 ? 8 : 16);
        foreach (var b in data) AppendBits(bits, b, 8);

        for (var i = 0; i < 4 && bits.Count < totalBits; i++) bits.Add(false);
        while (bits.Count % 8 != 0) bits.Add(false);

        var bytes = new byte[spec.TotalData];
        for (var i = 0; i < bits.Count; i++)
        {
            if (bits[i]) bytes[i >> 3] |= (byte)(1 << (7 - (i & 7)));
        }
        var idx = bits.Count / 8;
        var padIndex = 0;
        while (idx < bytes.Length)
        {
            bytes[idx++] = (padIndex++ & 1) == 0 ? (byte)0xEC : (byte)0x11;
        }
        return bytes;
    }

    private static void AppendBits(List<bool> bits, int val, int len)
    {
        for (var i = len - 1; i >= 0; i--) bits.Add(((val >> i) & 1) != 0);
    }

    private static byte[] AddErrorCorrectionAndInterleave(byte[] data, EcSpec spec)
    {
        var totalBlocks = spec.G1Blocks + spec.G2Blocks;
        var dataBlocks = new byte[totalBlocks][];
        var ecBlocks = new byte[totalBlocks][];
        var gen = ReedSolomonGenerator(spec.EcPerBlock);

        var offset = 0;
        for (var i = 0; i < totalBlocks; i++)
        {
            var len = i < spec.G1Blocks ? spec.G1Data : spec.G2Data;
            var block = new byte[len];
            Array.Copy(data, offset, block, 0, len);
            offset += len;
            dataBlocks[i] = block;
            ecBlocks[i] = ReedSolomonRemainder(block, gen);
        }

        var result = new byte[spec.TotalData + totalBlocks * spec.EcPerBlock];
        var pos = 0;
        var maxDataLen = Math.Max(spec.G1Data, spec.G2Data);
        for (var col = 0; col < maxDataLen; col++)
        {
            for (var b = 0; b < totalBlocks; b++)
            {
                if (col < dataBlocks[b].Length) result[pos++] = dataBlocks[b][col];
            }
        }
        for (var col = 0; col < spec.EcPerBlock; col++)
        {
            for (var b = 0; b < totalBlocks; b++) result[pos++] = ecBlocks[b][col];
        }
        return result;
    }

    private static byte[] ReedSolomonGenerator(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = GfMul(result[j], root);
                if (j + 1 < degree) result[j] ^= result[j + 1];
            }
            root = GfMul(root, 0x02);
        }
        return result;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] gen)
    {
        var rem = new byte[gen.Length];
        foreach (var b in data)
        {
            var factor = b ^ rem[0];
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (var j = 0; j < gen.Length; j++) rem[j] ^= GfMul(gen[j], factor);
        }
        return rem;
    }

    private static byte GfMul(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] m, bool[,] f, int version, int n)
    {
        // Zamanlama desenleri
        for (var i = 0; i < n; i++)
        {
            SetFn(m, f, 6, i, i % 2 == 0);
            SetFn(m, f, i, 6, i % 2 == 0);
        }

        // 3 bulucu desen (+ beyaz ayırıcı)
        DrawFinder(m, f, n, 3, 3);
        DrawFinder(m, f, n, 3, n - 4);
        DrawFinder(m, f, n, n - 4, 3);

        // Hizalama desenleri
        var coords = AlignCoords[version];
        foreach (var r in coords)
        {
            foreach (var c in coords)
            {
                if ((r == 6 && c == 6) || (r == 6 && c == n - 7) || (r == n - 7 && c == 6)) continue;
                DrawAlignment(m, f, r, c);
            }
        }

        // Karanlık modül
        SetFn(m, f, n - 8, 8, true);

        // Biçim ve sürüm alanlarını ayır
        DrawFormatBits(m, f, n, 0, 0);
        if (version >= 7) DrawVersionBits(m, f, n, version);
    }

    private static void SetFn(bool[,] m, bool[,] f, int r, int c, bool val)
    {
        m[r, c] = val;
        f[r, c] = true;
    }

    private static void DrawFinder(bool[,] m, bool[,] f, int n, int row, int col)
    {
        for (var dr = -4; dr <= 4; dr++)
        {
            for (var dc = -4; dc <= 4; dc++)
            {
                var r = row + dr;
                var c = col + dc;
                if (r < 0 || r >= n || c < 0 || c >= n) continue;
                var dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                SetFn(m, f, r, c, dist != 2 && dist != 4);
            }
        }
    }

    private static void DrawAlignment(bool[,] m, bool[,] f, int row, int col)
    {
        for (var dr = -2; dr <= 2; dr++)
        {
            for (var dc = -2; dc <= 2; dc++)
            {
                SetFn(m, f, row + dr, col + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
            }
        }
    }

    private static void DrawFormatBits(bool[,] m, bool[,] f, int n, int ecBits, int mask)
    {
        var data = (ecBits << 3) | mask;
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ (((rem >> 9) & 1) * 0x537);
        var bits = ((data << 10) | rem) ^ 0x5412;

        for (var i = 0; i <= 5; i++) SetFn(m, f, 8, i, ((bits >> i) & 1) != 0);
        SetFn(m, f, 8, 7, ((bits >> 6) & 1) != 0);
        SetFn(m, f, 8, 8, ((bits >> 7) & 1) != 0);
        SetFn(m, f, 7, 8, ((bits >> 8) & 1) != 0);
        for (var i = 9; i < 15; i++) SetFn(m, f, 14 - i, 8, ((bits >> i) & 1) != 0);

        for (var i = 0; i < 8; i++) SetFn(m, f, n - 1 - i, 8, ((bits >> i) & 1) != 0);
        for (var i = 8; i < 15; i++) SetFn(m, f, 8, n - 15 + i, ((bits >> i) & 1) != 0);
        SetFn(m, f, n - 8, 8, true);
    }

    private static void DrawVersionBits(bool[,] m, bool[,] f, int n, int version)
    {
        var rem = version;
        for (var i = 0; i < 12; i++) rem = (rem << 1) ^ (((rem >> 11) & 1) * 0x1F25);
        var bits = (version << 12) | rem;

        for (var i = 0; i < 18; i++)
        {
            var bit = ((bits >> i) & 1) != 0;
            var a = n - 11 + i % 3;
            var b = i / 3;
            SetFn(m, f, a, b, bit);
            SetFn(m, f, b, a, bit);
        }
    }

    private static void DrawCodewords(bool[,] m, bool[,] f, int n, byte[] data)
    {
        var i = 0;
        var totalBits = data.Length * 8;
        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < n; vert++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? n - 1 - vert : vert;
                    if (!f[y, x] && i < totalBits)
                    {
                        m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[,] m, bool[,] f, int n, int mask)
    {
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c < n; c++)
            {
                if (f[r, c]) continue;
                var invert = mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (r / 2 + c / 3) % 2 == 0,
                    5 => (r * c) % 2 + (r * c) % 3 == 0,
                    6 => ((r * c) % 2 + (r * c) % 3) % 2 == 0,
                    7 => ((r + c) % 2 + (r * c) % 3) % 2 == 0,
                    _ => false,
                };
                if (invert) m[r, c] = !m[r, c];
            }
        }
    }

    private static int EvaluatePenalty(bool[,] m, int n)
    {
        var score = 0;

        // Kural 1: aynı renkte 5+ ardışık modül (satır ve sütun)
        for (var r = 0; r < n; r++)
        {
            var runColor = false;
            var runLen = 0;
            for (var c = 0; c < n; c++)
            {
                if (m[r, c] == runColor) { runLen++; }
                else { if (runLen >= 5) score += 3 + (runLen - 5); runColor = m[r, c]; runLen = 1; }
            }
            if (runLen >= 5) score += 3 + (runLen - 5);
        }
        for (var c = 0; c < n; c++)
        {
            var runColor = false;
            var runLen = 0;
            for (var r = 0; r < n; r++)
            {
                if (m[r, c] == runColor) { runLen++; }
                else { if (runLen >= 5) score += 3 + (runLen - 5); runColor = m[r, c]; runLen = 1; }
            }
            if (runLen >= 5) score += 3 + (runLen - 5);
        }

        // Kural 2: aynı renkte 2x2 bloklar
        for (var r = 0; r < n - 1; r++)
        {
            for (var c = 0; c < n - 1; c++)
            {
                var v = m[r, c];
                if (v == m[r, c + 1] && v == m[r + 1, c] && v == m[r + 1, c + 1]) score += 3;
            }
        }

        // Kural 3: bulucu benzeri 1:1:3:1:1 desenleri
        for (var r = 0; r < n; r++)
        {
            for (var c = 0; c <= n - 7; c++)
            {
                if (IsFinderLikeRow(m, r, c, n)) score += 40;
            }
        }
        for (var c = 0; c < n; c++)
        {
            for (var r = 0; r <= n - 7; r++)
            {
                if (IsFinderLikeCol(m, r, c, n)) score += 40;
            }
        }

        // Kural 4: koyu modül oranı (%50'den sapma)
        var dark = 0;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                if (m[r, c]) dark++;
        var total = n * n;
        var k = Math.Abs(dark * 20 - total * 10) / total;
        score += k * 10;

        return score;
    }

    private static bool IsFinderLikeRow(bool[,] m, int r, int c, int n)
    {
        if (!(m[r, c] && !m[r, c + 1] && m[r, c + 2] && m[r, c + 3] && m[r, c + 4] && !m[r, c + 5] && m[r, c + 6]))
            return false;
        var leftClear = c >= 4 && !m[r, c - 1] && !m[r, c - 2] && !m[r, c - 3] && !m[r, c - 4];
        var rightClear = c + 10 < n && !m[r, c + 7] && !m[r, c + 8] && !m[r, c + 9] && !m[r, c + 10];
        return leftClear || rightClear;
    }

    private static bool IsFinderLikeCol(bool[,] m, int r, int c, int n)
    {
        if (!(m[r, c] && !m[r + 1, c] && m[r + 2, c] && m[r + 3, c] && m[r + 4, c] && !m[r + 5, c] && m[r + 6, c]))
            return false;
        var topClear = r >= 4 && !m[r - 1, c] && !m[r - 2, c] && !m[r - 3, c] && !m[r - 4, c];
        var botClear = r + 10 < n && !m[r + 7, c] && !m[r + 8, c] && !m[r + 9, c] && !m[r + 10, c];
        return topClear || botClear;
    }
}
