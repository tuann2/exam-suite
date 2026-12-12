using System.Text;

namespace ExamSuite.Import;

/// <summary>
/// Sửa lỗi mã hoá trong file gốc (mojibake; import.md, Luồng và phương án 10): văn bản UTF-8 từng bị đọc nhầm thành
/// Windows-1252. Chỉ tự sửa dãy chắc chắn (<c>â€…</c>, <c>â‚…</c> ra U+2000–U+20CF trừ ký tự vô hình); dãy khác chỉ cảnh báo.
/// </summary>
internal static class MojibakeRepair
{
    public readonly record struct Fix(string Before, string After);

    public sealed class Findings
    {
        public List<Fix> Fixed { get; } = [];
        public List<Fix> Suspected { get; } = [];

        public bool IsEmpty => Fixed.Count == 0 && Suspected.Count == 0;

        public void AddRange(Findings other)
        {
            Fixed.AddRange(other.Fixed);
            Suspected.AddRange(other.Suspected);
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly Dictionary<int, byte> Windows1252High = new()
    {
        [0x20AC] = 0x80, [0x0081] = 0x81, [0x201A] = 0x82, [0x0192] = 0x83, [0x201E] = 0x84, [0x2026] = 0x85,
        [0x2020] = 0x86, [0x2021] = 0x87, [0x02C6] = 0x88, [0x2030] = 0x89, [0x0160] = 0x8A, [0x2039] = 0x8B,
        [0x0152] = 0x8C, [0x008D] = 0x8D, [0x017D] = 0x8E, [0x008F] = 0x8F, [0x0090] = 0x90, [0x2018] = 0x91,
        [0x2019] = 0x92, [0x201C] = 0x93, [0x201D] = 0x94, [0x2022] = 0x95, [0x2013] = 0x96, [0x2014] = 0x97,
        [0x02DC] = 0x98, [0x2122] = 0x99, [0x0161] = 0x9A, [0x203A] = 0x9B, [0x0153] = 0x9C, [0x009D] = 0x9D,
        [0x017E] = 0x9E, [0x0178] = 0x9F,
    };

    private static readonly Rune[] Windows1252Decode = BuildDecodeTable();

    private static Rune[] BuildDecodeTable()
    {
        var table = new Rune[32];
        for (var i = 0; i < 32; i++) table[i] = new Rune(0x80 + i);
        foreach (var (codePoint, b) in Windows1252High) table[b - 0x80] = new Rune(codePoint);
        return table;
    }

    public static byte? ByteFor(Rune rune)
    {
        var v = rune.Value;
        if (v < 0x80 || v is >= 0xA0 and <= 0xFF) return (byte)v;
        return Windows1252High.TryGetValue(v, out var b) ? b : null;
    }

    public static Rune RuneForWindows1252(byte b) =>
        b < 0x80 || b >= 0xA0 ? new Rune(b) : Windows1252Decode[b - 0x80];

    public static (string Text, Findings Findings) Repair(string text)
    {
        var runes = new List<Rune>(text.Length);
        var hasLead = false;
        foreach (var r in text.EnumerateRunes())
        {
            runes.Add(r);
            if (r.Value is >= 0xC2 and <= 0xF4) hasLead = true;
        }
        if (!hasLead) return (text, new Findings());

        var output = new StringBuilder(text.Length);
        var findings = new Findings();
        var i = 0;
        while (i < runes.Count)
        {
            if (Decode(runes, i) is not var (decoded, length))
            {
                output.Append(runes[i].ToString());
                i += 1;
                continue;
            }
            var before = new StringBuilder(length);
            for (var k = 0; k < length; k++) before.Append(runes[i + k].ToString());
            var fix = new Fix(before.ToString(), decoded.ToString());
            if (IsCertain(runes, i, length, decoded))
            {
                findings.Fixed.Add(fix);
                output.Append(decoded.ToString());
            }
            else
            {
                findings.Suspected.Add(fix);
                output.Append(fix.Before);
            }
            i += length;
        }
        return findings.Fixed.Count == 0 ? (text, findings) : (output.ToString(), findings);
    }

    private static bool IsCertain(List<Rune> runes, int start, int length, Rune decoded)
    {
        if (length != 3 || runes[start].Value != 0xE2) return false;
        if (ByteFor(runes[start + 1]) is not (>= 0x80 and <= 0x82)) return false;
        var cp = decoded.Value;
        if (cp is < 0x2000 or > 0x20CF) return false;
        return cp is not ((>= 0x200B and <= 0x200F) or (>= 0x2028 and <= 0x202E) or (>= 0x2060 and <= 0x206F));
    }

    private static (Rune Decoded, int Length)? Decode(List<Rune> runes, int index)
    {
        if (ByteFor(runes[index]) is not { } lead) return null;
        var length = lead switch
        {
            >= 0xC2 and <= 0xDF => 2,
            >= 0xE0 and <= 0xEF => 3,
            >= 0xF0 and <= 0xF4 => 4,
            _ => 0,
        };
        if (length == 0 || index + length > runes.Count) return null;
        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = lead;
        for (var offset = 1; offset < length; offset++)
        {
            if (ByteFor(runes[index + offset]) is not { } next || next is < 0x80 or > 0xBF) return null;
            bytes[offset] = next;
        }
        try
        {
            var decoded = StrictUtf8.GetString(bytes[..length]);
            Rune? single = null;
            foreach (var r in decoded.EnumerateRunes())
            {
                if (single is not null) return null;
                single = r;
            }
            return single is { } res ? (res, length) : null;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    public static MojibakeSummary Summary(IReadOnlyList<Fix> fixes)
    {
        var order = new List<Fix>();
        var counts = new Dictionary<Fix, int>();
        foreach (var fix in fixes)
        {
            if (!counts.TryAdd(fix, 1)) counts[fix] += 1;
            else order.Add(fix);
        }
        var pairs = order.Take(10).Select(f => new MojibakePair(f.Before, f.After, counts[f])).ToList();
        return new MojibakeSummary(fixes.Count, pairs, Math.Max(order.Count - 10, 0));
    }
}
