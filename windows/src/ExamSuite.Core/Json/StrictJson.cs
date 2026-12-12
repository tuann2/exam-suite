using System.Globalization;
using System.Text;

namespace ExamSuite.Core.Json;

/// <summary>Giá trị JSON đã phân tích. Số giữ nguyên chữ trong file để bộ giải mã quyết cách đọc.</summary>
public abstract record JsonValue;

/// <summary>Object; khoá trùng thì giữ giá trị <b>đầu</b> (như <c>JSONSerialization</c> của macOS), chỗ trùng ghi ở <see cref="ParsedJson"/>.</summary>
public sealed record JsonObject(IReadOnlyDictionary<string, JsonValue> Entries) : JsonValue
{
    /// <summary>Khoá theo thứ tự xuất hiện trong file.</summary>
    public IReadOnlyList<string> Keys { get; init; } = Entries.Keys.ToList();
}

public sealed record JsonArray(IReadOnlyList<JsonValue> Items) : JsonValue;

public sealed record JsonString(string Value) : JsonValue;

public sealed record JsonNumber(string Literal) : JsonValue;

public sealed record JsonBool(bool Value) : JsonValue;

public sealed record JsonNull : JsonValue
{
    public static readonly JsonNull Instance = new();
}

/// <summary>
/// Kết quả phân tích: cây giá trị, cộng những điều JSON chuẩn và schema cấm mà bộ phân tích vẫn nhận để bản Học viên báo
/// đúng chỗ (cùng <c>StrictJSON.scan</c> của bản macOS và <c>StrictJson</c> của lõi Kotlin):
/// <c>DuplicateKeys</c>: đường dẫn khoá xuất hiện từ hai lần trong cùng object, theo thứ tự lần lặp đầu; mỗi khoá một lần;
/// so sau khi giải mã escape và chuẩn hoá NFC. <c>TrailingCommas</c>: đường dẫn object/mảng có dấu phẩy ngay trước dấu
/// đóng, theo thứ tự dấu đóng; gốc là <see cref="StrictJson.RootPath"/>.
/// </summary>
public sealed record ParsedJson(JsonValue Root, IReadOnlyList<string> DuplicateKeys, IReadOnlyList<string> TrailingCommas);

/// <summary>Lỗi cú pháp; <c>Message</c> chỉ cho nhật ký.</summary>
public sealed class JsonSyntaxException(string message) : Exception(message);

public static class StrictJson
{
    /// <summary>Tên của gốc trong đường dẫn (cùng <c>JSONProblem.rootPath</c> của bản macOS).</summary>
    public const string RootPath = "<gốc>"; // l10n-ignore

    public static string Join(string prefix, string key) => prefix.Length == 0 ? key : prefix + "." + key;

    /// <summary>
    /// <c>true</c> nếu có chỗ lồng object/mảng sâu hơn <paramref name="limit"/> cấp (gốc là cấp 1). Quét byte, bỏ qua
    /// ngoặc trong chuỗi (kể cả sau <c>\"</c>), dừng ngay khi vượt trần; chạy trên dữ liệu chưa kiểm cú pháp. Cùng thuật
    /// toán với <c>StrictJSON.depthExceeds</c> của bản macOS.
    /// </summary>
    public static bool DepthExceeds(ReadOnlySpan<byte> data, int limit)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;
        foreach (var b in data)
        {
            if (inString)
            {
                if (escaped) escaped = false;
                else if (b == (byte)'\\') escaped = true;
                else if (b == (byte)'"') inString = false;
                continue;
            }
            switch (b)
            {
                case (byte)'"':
                    inString = true;
                    break;
                case (byte)'{' or (byte)'[':
                    depth += 1;
                    if (depth > limit) return true;
                    break;
                case (byte)'}' or (byte)']':
                    depth = Math.Max(0, depth - 1);
                    break;
            }
        }
        return false;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Giải mã UTF-8 nghiêm (byte hỏng → null), không thay bằng U+FFFD. BOM giữ lại, bộ phân tích bỏ.</summary>
    public static string? DecodeUtf8(ReadOnlySpan<byte> data)
    {
        try
        {
            return StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Phân tích như <c>JSONSerialization</c> của Foundation (đối chiếu bằng fixtures/invalid-json): bỏ BOM đầu văn bản;
    /// gốc phải là object hay mảng; từ chối <c>NaN</c>/<c>Infinity</c>, số cực lớn, surrogate lẻ, ký tự điều khiển chưa
    /// escape, rác sau gốc; <b>nhận</b> dấu phẩy thừa và khoá trùng nhưng ghi lại. Gọi sau <see cref="DepthExceeds"/>.
    /// </summary>
    public static ParsedJson Parse(string text, int maxDepth = DefaultMaxDepth) => new Parser(text, maxDepth).Run();

    /// <summary>
    /// Trần độ sâu của bộ phân tích đệ quy khi người gọi chưa kiểm <see cref="DepthExceeds"/> (payload trong kho, đề mẫu):
    /// vượt trần là lỗi cú pháp, không bao giờ tràn ngăn xếp (review độc lập PR #17, mục 1).
    /// </summary>
    public const int DefaultMaxDepth = 64;

    /// <summary>So khoá như <c>String &lt;</c> của Swift: theo dãy code point sau khi chuẩn hoá NFC.</summary>
    public static readonly IComparer<string> KeyOrder = Comparer<string>.Create(CompareCodePoints);

    private static int CompareCodePoints(string? a, string? b)
    {
        var x = (a ?? "").Normalize(NormalizationForm.FormC);
        var y = (b ?? "").Normalize(NormalizationForm.FormC);
        var ex = x.EnumerateRunes();
        var ey = y.EnumerateRunes();
        while (true)
        {
            var hx = ex.MoveNext();
            var hy = ey.MoveNext();
            if (!hx || !hy) return hx.CompareTo(hy);
            var c = ex.Current.Value.CompareTo(ey.Current.Value);
            if (c != 0) return c;
        }
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _pos;
        private readonly List<string> _duplicates = [];
        private readonly List<string> _trailing = [];
        private readonly int _maxDepth;
        private int _depth;

        public Parser(string s, int maxDepth)
        {
            _s = s;
            _maxDepth = maxDepth;
            _pos = s.Length > 0 && s[0] == '\uFEFF' ? 1 : 0;
        }

        public ParsedJson Run()
        {
            SkipWhitespace();
            var c = Peek() ?? throw Fail("dữ liệu rỗng"); // l10n-ignore
            if (c != '{' && c != '[') throw Fail("gốc phải là object hoặc mảng"); // l10n-ignore
            var root = Value("");
            SkipWhitespace();
            if (_pos != _s.Length) throw Fail($"rác sau giá trị gốc ở vị trí {_pos.ToString(CultureInfo.InvariantCulture)}"); // l10n-ignore
            return new ParsedJson(root, _duplicates, _trailing);
        }

        private static JsonSyntaxException Fail(string message) => new(message);

        private char? Peek() => _pos < _s.Length ? _s[_pos] : null;

        private string At => _pos.ToString(CultureInfo.InvariantCulture);

        private void SkipWhitespace()
        {
            while (_pos < _s.Length && _s[_pos] is ' ' or '\t' or '\n' or '\r') _pos++;
        }

        private void Expect(char c)
        {
            if (Peek() != c) throw Fail($"cần '{c}' ở vị trí {At}"); // l10n-ignore
            _pos++;
        }

        private JsonValue Value(string path)
        {
            SkipWhitespace();
            var c = Peek() ?? throw Fail("hết dữ liệu"); // l10n-ignore
            return c switch
            {
                '{' => Obj(path),
                '[' => Array(path),
                '"' => new JsonString(String()),
                't' => Literal("true", new JsonBool(true)),
                'f' => Literal("false", new JsonBool(false)),
                'n' => Literal("null", JsonNull.Instance),
                _ when c == '-' || c is >= '0' and <= '9' => Number(),
                _ => throw Fail($"giá trị không hợp lệ ở vị trí {At}"), // l10n-ignore
            };
        }

        private JsonValue Literal(string word, JsonValue result)
        {
            if (string.CompareOrdinal(_s, _pos, word, 0, word.Length) != 0) throw Fail($"giá trị không hợp lệ ở vị trí {At}"); // l10n-ignore
            _pos += word.Length;
            return result;
        }

        private void Enter()
        {
            if (++_depth > _maxDepth) throw Fail($"lồng quá {_maxDepth.ToString(CultureInfo.InvariantCulture)} cấp ở vị trí {At}"); // l10n-ignore
        }

        private JsonObject Obj(string path)
        {
            Enter();
            try
            {
                return ObjBody(path);
            }
            finally
            {
                _depth--;
            }
        }

        private JsonArray Array(string path)
        {
            Enter();
            try
            {
                return ArrayBody(path);
            }
            finally
            {
                _depth--;
            }
        }

        private JsonObject ObjBody(string path)
        {
            Expect('{');
            var entries = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
            var order = new List<string>();
            var reported = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            SkipWhitespace();
            if (Peek() == '}')
            {
                _pos++;
                return new JsonObject(entries) { Keys = order };
            }
            while (true)
            {
                SkipWhitespace();
                if (Peek() != '"') throw Fail($"cần khoá ở vị trí {At}"); // l10n-ignore
                var key = String();
                SkipWhitespace();
                Expect(':');
                // Ghi khoá trùng ngay khi đọc khoá, trước giá trị (cùng thứ tự bộ quét bản macOS). Swift so String theo
                // tương đương chuẩn: so dạng NFC; đường dẫn ghi đúng chữ của lần lặp.
                var canonical = key.Normalize(NormalizationForm.FormC);
                var duplicate = !seen.Add(canonical);
                if (duplicate && reported.Add(canonical)) _duplicates.Add(Join(path, key));
                var child = Value(Join(path, key));
                if (!duplicate && entries.TryAdd(key, child)) order.Add(key);
                SkipWhitespace();
                switch (Peek())
                {
                    case ',':
                        _pos++;
                        SkipWhitespace();
                        if (Peek() == '}')
                        {
                            _pos++;
                            _trailing.Add(path.Length == 0 ? RootPath : path);
                            return new JsonObject(entries) { Keys = order };
                        }
                        break;
                    case '}':
                        _pos++;
                        return new JsonObject(entries) { Keys = order };
                    default:
                        throw Fail($"cần ',' hoặc '}}' ở vị trí {At}"); // l10n-ignore
                }
            }
        }

        private JsonArray ArrayBody(string path)
        {
            Expect('[');
            var items = new List<JsonValue>();
            SkipWhitespace();
            if (Peek() == ']')
            {
                _pos++;
                return new JsonArray(items);
            }
            while (true)
            {
                items.Add(Value($"{path}[{items.Count.ToString(CultureInfo.InvariantCulture)}]"));
                SkipWhitespace();
                switch (Peek())
                {
                    case ',':
                        _pos++;
                        SkipWhitespace();
                        if (Peek() == ']')
                        {
                            _pos++;
                            _trailing.Add(path.Length == 0 ? RootPath : path);
                            return new JsonArray(items);
                        }
                        break;
                    case ']':
                        _pos++;
                        return new JsonArray(items);
                    default:
                        throw Fail($"cần ',' hoặc ']' ở vị trí {At}"); // l10n-ignore
                }
            }
        }

        private string String()
        {
            Expect('"');
            var output = new StringBuilder();
            while (true)
            {
                var c = Peek() ?? throw Fail("chuỗi chưa đóng"); // l10n-ignore
                _pos++;
                if (c == '"') return output.ToString();
                if (c == '\\')
                {
                    output.Append(Escape());
                }
                else if (c < ' ')
                {
                    throw Fail("ký tự điều khiển chưa escape trong chuỗi"); // l10n-ignore
                }
                else if (char.IsHighSurrogate(c) && _pos < _s.Length && char.IsLowSurrogate(_s[_pos]))
                {
                    output.Append(c).Append(_s[_pos]);
                    _pos++;
                }
                else if (char.IsSurrogate(c))
                {
                    // Chuỗi C# đưa thẳng vào (không qua UTF-8 nghiêm) có thể chứa surrogate lẻ: NFC sẽ ném ArgumentException.
                    throw Fail("surrogate lẻ trong chuỗi"); // l10n-ignore
                }
                else
                {
                    output.Append(c);
                }
            }
        }

        /// <summary>Một escape (đã qua <c>\</c>); <c>\uXXXX</c> là surrogate phải đi đúng cặp.</summary>
        private string Escape()
        {
            var c = Peek() ?? throw Fail("escape cụt"); // l10n-ignore
            _pos++;
            switch (c)
            {
                case '"': return "\"";
                case '\\': return "\\";
                case '/': return "/";
                case 'b': return "\b";
                case 'f': return "\f";
                case 'n': return "\n";
                case 'r': return "\r";
                case 't': return "\t";
                case 'u':
                    var unit = Hex4();
                    if (char.IsHighSurrogate(unit))
                    {
                        if (string.CompareOrdinal(_s, _pos, "\\u", 0, 2) != 0) throw Fail("surrogate cao không có surrogate thấp đi sau"); // l10n-ignore
                        _pos += 2;
                        var low = Hex4();
                        if (!char.IsLowSurrogate(low)) throw Fail("surrogate cao không có surrogate thấp đi sau"); // l10n-ignore
                        return new string([unit, low]);
                    }
                    if (char.IsLowSurrogate(unit)) throw Fail("surrogate thấp đứng một mình"); // l10n-ignore
                    return unit.ToString();
                default:
                    throw Fail($"escape không hợp lệ \\{c}"); // l10n-ignore
            }
        }

        private char Hex4()
        {
            if (_pos + 4 > _s.Length) throw Fail("escape \\u cụt"); // l10n-ignore
            var digits = _s.AsSpan(_pos, 4);
            foreach (var d in digits)
            {
                if (!char.IsAsciiHexDigit(d)) throw Fail("escape \\u sai"); // l10n-ignore
            }
            _pos += 4;
            return (char)int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }

        /// <summary>Số theo đúng ngữ pháp JSON (RFC 8259): không số 0 đứng đầu, không <c>+</c>, không <c>.5</c>, không <c>1.</c>.</summary>
        private JsonNumber Number()
        {
            var start = _pos;
            string Bad() => $"số không hợp lệ ở vị trí {start.ToString(CultureInfo.InvariantCulture)}"; // l10n-ignore
            if (Peek() == '-') _pos++;
            var first = Peek();
            if (first == '0') _pos++;
            else if (first is >= '1' and <= '9') SkipDigits();
            else throw Fail(Bad());
            if (Peek() == '.')
            {
                _pos++;
                if (!IsDigit(Peek())) throw Fail(Bad());
                SkipDigits();
            }
            var exponentStart = -1;
            if (Peek() is 'e' or 'E')
            {
                _pos++;
                if (Peek() is '+' or '-') _pos++;
                if (!IsDigit(Peek())) throw Fail(Bad());
                exponentStart = _pos;
                SkipDigits();
            }
            var literal = _s[start.._pos];
            // Xấp xỉ JSONSerialization của Foundation với số cực lớn (đã đo, fixtures/invalid-json number-*), cùng luật
            // lõi Kotlin: từ chối số mà double ra vô cực và số mũ từ 4 chữ số.
            var exponentDigits = exponentStart < 0 ? 0 : _pos - exponentStart;
            var value = double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsInfinity(value) || exponentDigits >= 4) throw Fail($"số quá lớn ở vị trí {start.ToString(CultureInfo.InvariantCulture)}"); // l10n-ignore
            return new JsonNumber(literal);
        }

        private void SkipDigits()
        {
            while (IsDigit(Peek())) _pos++;
        }

        private static bool IsDigit(char? c) => c is >= '0' and <= '9';
    }
}
