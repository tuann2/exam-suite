using System.Globalization;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;

namespace ExamSuite.Core.Packaging;

internal sealed class DecodeException(JsonProblem problem) : Exception(problem.ToString())
{
    public JsonProblem Problem { get; } = problem;
}

/// <summary>
/// Giải mã cây JSON thành <see cref="Exam"/> theo đúng cách <c>JSONDecoder</c> + <c>Codable</c> của bản macOS kết luận
/// (fixtures/expected-verdicts.json, nhãn <c>undecodable</c>): trường lạ bị bỏ qua (chế độ nghiêm đã từ chối trước),
/// <c>null</c> ở trường tuỳ chọn như vắng mặt, thứ tự đọc khoá như <c>init(from:)</c> của Swift để lỗi đầu tiên trùng.
/// Số nguyên như <c>JSONDecoder</c>: chữ số thuần đọc thẳng thành Int64, tràn là lỗi; có <c>.</c>/<c>e</c> thì đọc qua
/// double rồi nhận nếu là số nguyên nằm trong Int64.
/// </summary>
internal static class ExamDecoder
{
    public static Exam Decode(JsonObject root)
    {
        var c = new Ctx(root, "");
        return new Exam(
            FormatVersion: c.Long("formatVersion"),
            Id: c.Uuid("id"),
            Title: c.String("title"),
            Code: c.OptString("code"),
            PassPercent: c.Long("passPercent"),
            TimeLimitMinutes: c.Long("timeLimitMinutes"),
            HideAnswers: c.OptBool("hideAnswers") ?? false,
            Instructions: c.OptString("instructions"),
            Sections: c.Objects("sections").Select(Section).ToList());
    }

    private static ExamSection Section(Ctx c)
    {
        var id = c.Uuid("id");
        var title = c.String("title");
        return new ExamSection(id, title, c.Objects("questions").Select(Question).ToList());
    }

    private static Question Question(Ctx c)
    {
        var id = c.Uuid("id");
        var typeRaw = c.String("type");
        var type = QuestionTypes.FromRaw(typeRaw)
            ?? throw new DecodeException(new JsonProblem.InvalidValue(c.ChildPath("type"), $"loại câu lạ \"{typeRaw}\"")); // l10n-ignore
        var text = c.String("text");
        var image = c.OptString("image");
        var options = c.Objects("options").Select(Option).ToList();
        var correct = c.OptionIds("correct");
        var explanation = c.OptString("explanation");
        return new Question(id, type, text, image, options, correct, explanation);
    }

    private static ExamOption Option(Ctx c)
    {
        var id = c.OptionIdValue("id");
        return new ExamOption(id, c.String("text"));
    }

    /// <summary>Một object đang giải mã, kèm đường dẫn của nó (<c>sections[0].questions[2]</c>).</summary>
    private sealed class Ctx(JsonObject obj, string path)
    {
        public string ChildPath(string key) => StrictJson.Join(path, key);

        private string DisplayPath => path.Length == 0 ? StrictJson.RootPath : path;

        private JsonValue Required(string key, string type)
        {
            if (!obj.Entries.TryGetValue(key, out var value)) throw new DecodeException(new JsonProblem.MissingKey(DisplayPath, key));
            if (value is JsonNull) throw new DecodeException(new JsonProblem.ValueMissing(ChildPath(key), type));
            return value;
        }

        private JsonValue? Optional(string key) =>
            obj.Entries.TryGetValue(key, out var value) && value is not JsonNull ? value : null;

        public string String(string key) => AsString(Required(key, "String"), ChildPath(key));

        public string? OptString(string key) => Optional(key) is { } v ? AsString(v, ChildPath(key)) : null;

        public bool? OptBool(string key) => Optional(key) switch
        {
            null => null,
            JsonBool b => b.Value,
            _ => throw new DecodeException(new JsonProblem.TypeMismatch(ChildPath(key), "Bool")),
        };

        public long Long(string key) => AsLong(Required(key, "Int"), ChildPath(key));

        public Guid Uuid(string key)
        {
            var text = String(key);
            return StrictUuid.Parse(text)
                ?? throw new DecodeException(new JsonProblem.InvalidValue(ChildPath(key), $"UUID không hợp lệ \"{text}\"")); // l10n-ignore
        }

        public OptionId OptionIdValue(string key) => ParseOptionId(String(key), ChildPath(key));

        private IReadOnlyList<JsonValue> Array(string key) => Required(key, "Array") switch
        {
            JsonArray a => a.Items,
            _ => throw new DecodeException(new JsonProblem.TypeMismatch(ChildPath(key), "Array")),
        };

        public IEnumerable<Ctx> Objects(string key)
        {
            var items = Array(key);
            var result = new List<Ctx>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var elementPath = $"{ChildPath(key)}[{i.ToString(CultureInfo.InvariantCulture)}]";
                result.Add(items[i] switch
                {
                    JsonObject o => new Ctx(o, elementPath),
                    JsonNull => throw new DecodeException(new JsonProblem.ValueMissing(elementPath, "Object")),
                    _ => throw new DecodeException(new JsonProblem.TypeMismatch(elementPath, "Object")),
                });
            }
            return result;
        }

        public IReadOnlyList<OptionId> OptionIds(string key)
        {
            var items = Array(key);
            var result = new List<OptionId>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var elementPath = $"{ChildPath(key)}[{i.ToString(CultureInfo.InvariantCulture)}]";
                if (items[i] is JsonNull) throw new DecodeException(new JsonProblem.ValueMissing(elementPath, "String"));
                result.Add(ParseOptionId(AsString(items[i], elementPath), elementPath));
            }
            return result;
        }
    }

    private static string AsString(JsonValue value, string path) =>
        value is JsonString s ? s.Value : throw new DecodeException(new JsonProblem.TypeMismatch(path, "String"));

    private static OptionId ParseOptionId(string text, string path) =>
        OptionId.Of(text) ?? throw new DecodeException(new JsonProblem.InvalidValue(path, $"mã lựa chọn phải là một chữ cái A–Z, nhận \"{text}\"")); // l10n-ignore

    public static long AsLong(JsonValue value, string path)
    {
        var literal = value is JsonNumber n ? n.Literal : throw new DecodeException(new JsonProblem.TypeMismatch(path, "Int"));
        // JSONDecoder của Foundation báo "số không vừa Int" với codingPath rỗng (đã đối chiếu, fixtures/invalid-json
        // pass-percent-*): giữ đúng đường dẫn đó để ba lõi cùng kết luận.
        return IntegerValue(literal)
            ?? throw new DecodeException(new JsonProblem.InvalidValue(StrictJson.RootPath, $"số {literal} ở {path} không phải số nguyên Int64")); // l10n-ignore
    }

    /// <summary>Giá trị số nguyên của chữ số JSON theo quy tắc của <c>JSONDecoder</c>; null nếu không nhận.</summary>
    public static long? IntegerValue(string literal)
    {
        if (literal.IndexOfAny(['.', 'e', 'E']) < 0)
        {
            return long.TryParse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null;
        if (!double.IsFinite(d) || d != Math.Floor(d)) return null;
        return d >= -9.223372036854775808E18 && d < 9.223372036854775808E18 ? (long)d : null;
    }
}

/// <summary>
/// Giải mã <c>exam.json</c> <b>không</b> qua các kiểm của chế độ nghiêm (bỏ qua trường lạ, <c>null</c> ở trường tuỳ chọn
/// như vắng mặt, nhận dấu phẩy thừa, khoá trùng lấy giá trị đầu). Dùng cho chế độ dễ của bản Admin, phân loại fixture
/// (nhãn <c>undecodable</c>/<c>error</c>) và test.
/// </summary>
public static class ExamJson
{
    /// <summary>Ném <see cref="ExamFileError.InvalidJson"/> khi không phân tích hay không giải mã được.</summary>
    public static Exam Decode(ReadOnlySpan<byte> bytes)
    {
        var maxDepth = ExamPackageLimits.Default.MaxJsonDepth;
        if (StrictJson.DepthExceeds(bytes, maxDepth)) throw new ExamFileError.TooDeep(maxDepth);
        var text = StrictJson.DecodeUtf8(bytes) ?? throw new ExamFileError.InvalidJson(new JsonProblem.NotUtf8());
        JsonObject root;
        try
        {
            root = StrictJson.Parse(text).Root as JsonObject ?? throw new ExamFileError.InvalidJson(new JsonProblem.RootNotObject());
        }
        catch (JsonSyntaxException e)
        {
            throw new ExamFileError.InvalidJson(new JsonProblem.Unparsable(e.Message));
        }
        try
        {
            return ExamDecoder.Decode(root);
        }
        catch (DecodeException e)
        {
            throw new ExamFileError.InvalidJson(e.Problem);
        }
    }
}
