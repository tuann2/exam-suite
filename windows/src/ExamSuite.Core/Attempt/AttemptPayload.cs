using System.Globalization;
using System.Text;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Json;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;

namespace ExamSuite.Core.Attempt;

public abstract class AttemptPayloadException(string message) : Exception(message)
{
    public sealed class SessionNotSubmitted(SessionPhase phase) : AttemptPayloadException($"phiên chưa nộp ({phase})"); // l10n-ignore

    public sealed class MissingFingerprint(Guid questionId) : AttemptPayloadException($"thiếu dấu vân tay câu {questionId}"); // l10n-ignore

    public sealed class InvalidFingerprint(Guid questionId) : AttemptPayloadException($"dấu vân tay câu {questionId} sai dạng"); // l10n-ignore

    /// <summary>Payload ghi bởi bản app mới hơn.</summary>
    public sealed class UnsupportedVersion(long found, int supported) : AttemptPayloadException($"payload v{found}, app hiểu tới v{supported}") // l10n-ignore
    {
        public long Found { get; } = found;
    }

    /// <summary>JSON hỏng, thiếu khoá, sai kiểu, giá trị sai; lý do kỹ thuật cho nhật ký.</summary>
    public sealed class Malformed(string reason) : AttemptPayloadException($"payload hỏng: {reason}"); // l10n-ignore

    /// <summary>Đọc được nhưng mâu thuẫn (câu ngoài đề, tổng lệch…).</summary>
    public sealed class Inconsistent(string reason) : AttemptPayloadException($"payload mâu thuẫn: {reason}"); // l10n-ignore
}

/// <summary>
/// Chi tiết một lần thi đã nộp của bản Windows, lưu ở cột payload của lần thi (docs/product/exam-taking.md, "Dữ liệu một
/// lần thi"). <b>Định dạng riêng của Windows</b> (QW6, như Android Q11): cùng nội dung và cùng luật kiểm nhất quán với
/// <c>AttemptRecord</c> của bản macOS; dấu vân tay câu cùng thuật toán. Đổi khoá hay nghĩa của trường đã có phải tăng
/// <see cref="CurrentVersion"/> kèm bước đọc bản cũ (test JSON mẫu cố định chặn đổi vô tình).
/// <para>
/// JSON (<c>payloadVersion</c> 1), khoá cố định, viết gọn: <c>payloadVersion</c>, <c>mode</c> ("practice" | "exam"),
/// <c>timeLimitMinutes</c> (chỉ Thi), <c>paper</c> {<c>examId</c>, <c>options</c> {<c>selection</c> {<c>kind</c>,
/// <c>sectionIds</c> | <c>count</c> | <c>questionIds</c>}, <c>shuffleQuestions</c>, <c>shuffleOptions</c>, <c>seed</c>
/// (chuỗi thập phân 64 bit không dấu)}, <c>items</c> [{<c>questionId</c>, <c>sectionId</c>, <c>optionOrder</c>}]},
/// <c>answers</c> {id câu: [mã đã sắp xếp]}, <c>flagged</c>, <c>checkedQuestionIds</c> (sắp xếp), <c>result</c>
/// {<c>total</c>, <c>correct</c>, <c>score1000</c>, <c>percent</c>, <c>passPercent</c>, <c>passed</c>, <c>sections</c>,
/// <c>outcomes</c>, <c>questionIds</c>}, <c>fingerprints</c> {id câu: sha-256 hex}.
/// </para>
/// </summary>
public sealed record AttemptPayload(
    SessionMode Mode,
    int? TimeLimitMinutes,
    ExamPaper Paper,
    IReadOnlyDictionary<Guid, IReadOnlySet<OptionId>> Answers,
    IReadOnlySet<Guid> Flagged,
    IReadOnlySet<Guid> CheckedQuestionIds,
    ScoreResult Result,
    IReadOnlyDictionary<Guid, string> Fingerprints)
{
    public const int CurrentVersion = 1;

    public Guid ExamId => Paper.ExamId;

    public static bool IsValidFingerprint(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Payload của phiên đã nộp; <paramref name="fingerprints"/> phải có mọi câu của đề đã tạo (câu khác bị bỏ).</summary>
    public static AttemptPayload From(ExamSession session, IReadOnlyDictionary<Guid, string> fingerprints)
    {
        if (session.Phase is not SessionPhase.Submitted || session.Result is not { } result)
        {
            throw new AttemptPayloadException.SessionNotSubmitted(session.Phase);
        }
        var kept = new Dictionary<Guid, string>();
        foreach (var id in session.Paper.QuestionIds)
        {
            if (!fingerprints.TryGetValue(id, out var value)) throw new AttemptPayloadException.MissingFingerprint(id);
            if (!IsValidFingerprint(value)) throw new AttemptPayloadException.InvalidFingerprint(id);
            kept[id] = value;
        }
        var payload = new AttemptPayload(
            session.Mode, session.TimeLimitMinutes, session.Paper,
            session.Answers.ToDictionary(kv => kv.Key, kv => (IReadOnlySet<OptionId>)kv.Value.ToHashSet()),
            session.Flagged.ToHashSet(), session.CheckedQuestionIds.ToHashSet(), result, kept);
        if (payload.ConsistencyProblem() is { } problem) throw new AttemptPayloadException.Inconsistent(problem);
        return payload;
    }

    /// <summary>Điều mâu thuẫn đầu tiên; null nếu nhất quán. Cùng luật với <c>AttemptRecord.consistencyProblem</c> của bản macOS.</summary>
    public string? ConsistencyProblem()
    {
        var items = Paper.Items;
        if (items.Count == 0) return "đề của lần thi không có câu"; // l10n-ignore
        var paperIds = items.Select(i => i.QuestionId).ToHashSet();
        if (paperIds.Count != items.Count) return "đề của lần thi có câu lặp"; // l10n-ignore
        if (Mode == SessionMode.Practice)
        {
            if (TimeLimitMinutes is not null) return "Luyện tập không có thời gian cho phép"; // l10n-ignore
            if (!CheckedQuestionIds.All(Answers.ContainsKey)) return "câu đã Kiểm tra đáp án phải có đáp án"; // l10n-ignore
        }
        else
        {
            if (TimeLimitMinutes is not (>= ExamSession.TimeLimitMin and <= ExamSession.TimeLimitMax)) return "Thi phải có thời gian 1–600"; // l10n-ignore
            if (CheckedQuestionIds.Count > 0) return "Thi không có Kiểm tra đáp án"; // l10n-ignore
        }
        switch (Paper.Options.Selection)
        {
            case QuestionSelection.Sections s:
                if (items.FirstOrDefault(i => !s.Ids.Contains(i.SectionId)) is { } outside) return $"câu {outside.QuestionId} thuộc phần không được chọn"; // l10n-ignore
                break;
            case QuestionSelection.Random r:
                if (r.Count != items.Count) return $"chọn {r.Count} câu nhưng đề có {items.Count}"; // l10n-ignore
                break;
            case QuestionSelection.Questions q:
                if (!q.Ids.ToHashSet().SetEquals(paperIds)) return "danh sách câu đã chọn khác các câu của đề"; // l10n-ignore
                break;
        }
        if (ResultProblem(Result) is { } resultProblem) return resultProblem;
        if (!Result.QuestionIds.SequenceEqual(Paper.QuestionIds)) return "kết quả không khớp thứ tự câu của đề"; // l10n-ignore
        var byId = items.ToDictionary(i => i.QuestionId);
        foreach (var (id, selected) in Answers)
        {
            if (!byId.TryGetValue(id, out var item)) return $"đáp án của câu {id} không thuộc đề"; // l10n-ignore
            if (selected.Count == 0) return $"đáp án rỗng ở câu {id}"; // l10n-ignore
            if (!selected.All(item.OptionOrder.Contains)) return $"đáp án câu {id} có lựa chọn không thuộc câu"; // l10n-ignore
        }
        foreach (var item in items)
        {
            var answered = Answers.ContainsKey(item.QuestionId);
            var unanswered = Result.Outcomes.GetValueOrDefault(item.QuestionId, QuestionOutcome.Correct) == QuestionOutcome.Unanswered;
            if (answered == unanswered) return $"kết quả câu {item.QuestionId} không khớp đáp án"; // l10n-ignore
        }
        var counts = new Dictionary<Guid, (int Total, int Correct)>();
        foreach (var item in items)
        {
            var c = counts.GetValueOrDefault(item.SectionId);
            counts[item.SectionId] = (c.Total + 1, c.Correct + (Result.Outcomes.GetValueOrDefault(item.QuestionId) == QuestionOutcome.Correct ? 1 : 0));
        }
        var sectionIds = Result.Sections.Select(s => s.SectionId).ToHashSet();
        foreach (var key in counts.Keys)
        {
            if (!sectionIds.Contains(key)) return $"phần {key} có câu nhưng không có trong kết quả"; // l10n-ignore
        }
        foreach (var section in Result.Sections)
        {
            var c = counts.GetValueOrDefault(section.SectionId);
            if (section.Total != c.Total || section.Correct != c.Correct) return $"kết quả phần {section.SectionId} không khớp các câu"; // l10n-ignore
        }
        if (!Flagged.All(paperIds.Contains)) return "câu đánh dấu không thuộc đề"; // l10n-ignore
        if (!Fingerprints.Keys.ToHashSet().SetEquals(paperIds)) return "dấu vân tay không khớp các câu của đề"; // l10n-ignore
        foreach (var (id, fingerprint) in Fingerprints)
        {
            if (!IsValidFingerprint(fingerprint)) return $"dấu vân tay câu {id} không phải SHA-256 hex"; // l10n-ignore
        }
        return null;
    }

    /// <summary>Luật bên trong <see cref="ScoreResult"/> (cùng <c>ScoreResult.init(from:)</c> của bản macOS).</summary>
    private static string? ResultProblem(ScoreResult r)
    {
        var ids = r.QuestionIds.ToHashSet();
        if (ids.Count != r.QuestionIds.Count) return "danh sách câu của kết quả có id trùng"; // l10n-ignore
        if (r.Total != r.QuestionIds.Count) return $"total = {r.Total} nhưng có {r.QuestionIds.Count} câu"; // l10n-ignore
        if (!r.Outcomes.Keys.ToHashSet().SetEquals(ids)) return "kết quả từng câu không khớp danh sách câu"; // l10n-ignore
        var counted = r.Outcomes.Values.Count(o => o == QuestionOutcome.Correct);
        if (r.Correct != counted) return $"correct = {r.Correct} nhưng có {counted} câu đúng"; // l10n-ignore
        if (r.Sections.Select(s => s.SectionId).Distinct().Count() != r.Sections.Count) return "phần có id trùng"; // l10n-ignore
        if (r.Sections.Any(s => s.Correct < 0 || s.Correct > s.Total)) return "phần có số câu đúng sai"; // l10n-ignore
        if (r.Sections.Sum(s => (long)s.Total) != r.Total || r.Sections.Sum(s => (long)s.Correct) != r.Correct) return "tổng theo phần khác tổng chung"; // l10n-ignore
        if (r.Score1000 != Scorer.Score1000(r.Correct, r.Total)) return "score1000 không khớp"; // l10n-ignore
        if (r.Percent != Scorer.Percent(r.Correct, r.Total)) return "percent không khớp"; // l10n-ignore
        if (r.PassPercent is < 0 or > 100) return "passPercent ngoài 0–100"; // l10n-ignore
        if (r.Passed != Scorer.IsPassed(r.Score1000, r.PassPercent)) return "passed không khớp"; // l10n-ignore
        return null;
    }

    // ---------- Ghi ----------

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string OutcomeRaw(QuestionOutcome o) => o switch
    {
        QuestionOutcome.Correct => "correct",
        QuestionOutcome.Incorrect => "incorrect",
        _ => "unanswered",
    };

    public string Encode()
    {
        var o = new StringBuilder();
        o.Append("{\"payloadVersion\":").Append(N(CurrentVersion));
        o.Append(",\"mode\":").AppendJson(Mode.Raw());
        if (TimeLimitMinutes is { } minutes) o.Append(",\"timeLimitMinutes\":").Append(N(minutes));
        o.Append(",\"paper\":{\"examId\":").AppendJson(Paper.ExamId.ToString());
        o.Append(",\"options\":{\"selection\":{\"kind\":");
        switch (Paper.Options.Selection)
        {
            case QuestionSelection.Sections s:
                o.AppendJson("sections").Append(",\"sectionIds\":");
                AppendStrings(o, s.Ids.Select(id => id.ToString()).Order(StringComparer.Ordinal));
                break;
            case QuestionSelection.Random random:
                o.AppendJson("random").Append(",\"count\":").Append(N(random.Count));
                break;
            case QuestionSelection.Questions q:
                o.AppendJson("questions").Append(",\"questionIds\":");
                AppendStrings(o, q.Ids.Select(id => id.ToString()));
                break;
            default:
                o.AppendJson("all");
                break;
        }
        o.Append("},\"shuffleQuestions\":").Append(Paper.Options.ShuffleQuestions ? "true" : "false");
        o.Append(",\"shuffleOptions\":").Append(Paper.Options.ShuffleOptions ? "true" : "false");
        o.Append(",\"seed\":").AppendJson(Paper.Options.Seed.ToString(CultureInfo.InvariantCulture));
        o.Append("},\"items\":[");
        for (var i = 0; i < Paper.Items.Count; i++)
        {
            var item = Paper.Items[i];
            if (i > 0) o.Append(',');
            o.Append("{\"questionId\":").AppendJson(item.QuestionId.ToString());
            o.Append(",\"sectionId\":").AppendJson(item.SectionId.ToString());
            o.Append(",\"optionOrder\":");
            AppendStrings(o, item.OptionOrder.Select(x => x.ToString()));
            o.Append('}');
        }
        o.Append("]},\"answers\":{");
        var first = true;
        foreach (var (id, set) in Answers.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal))
        {
            if (!first) o.Append(',');
            first = false;
            o.AppendJson(id.ToString()).Append(':');
            AppendStrings(o, set.Order().Select(x => x.ToString()));
        }
        o.Append("},\"flagged\":");
        AppendStrings(o, Flagged.Select(id => id.ToString()).Order(StringComparer.Ordinal));
        o.Append(",\"checkedQuestionIds\":");
        AppendStrings(o, CheckedQuestionIds.Select(id => id.ToString()).Order(StringComparer.Ordinal));
        var r = Result;
        o.Append(",\"result\":{\"total\":").Append(N(r.Total));
        o.Append(",\"correct\":").Append(N(r.Correct));
        o.Append(",\"score1000\":").Append(N(r.Score1000));
        o.Append(",\"percent\":").Append(N(r.Percent));
        o.Append(",\"passPercent\":").Append(N(r.PassPercent));
        o.Append(",\"passed\":").Append(r.Passed ? "true" : "false");
        o.Append(",\"sections\":[");
        for (var i = 0; i < r.Sections.Count; i++)
        {
            var s = r.Sections[i];
            if (i > 0) o.Append(',');
            o.Append("{\"sectionId\":").AppendJson(s.SectionId.ToString());
            o.Append(",\"title\":").AppendJson(s.Title);
            o.Append(",\"total\":").Append(N(s.Total));
            o.Append(",\"correct\":").Append(N(s.Correct)).Append('}');
        }
        o.Append("],\"outcomes\":{");
        first = true;
        foreach (var (id, outcome) in r.Outcomes.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal))
        {
            if (!first) o.Append(',');
            first = false;
            o.AppendJson(id.ToString()).Append(':').AppendJson(OutcomeRaw(outcome));
        }
        o.Append("},\"questionIds\":");
        AppendStrings(o, r.QuestionIds.Select(id => id.ToString()));
        o.Append("},\"fingerprints\":{");
        first = true;
        foreach (var (id, fp) in Fingerprints.OrderBy(kv => kv.Key.ToString(), StringComparer.Ordinal))
        {
            if (!first) o.Append(',');
            first = false;
            o.AppendJson(id.ToString()).Append(':').AppendJson(fp);
        }
        o.Append("}}");
        return o.ToString();
    }

    private static void AppendStrings(StringBuilder o, IEnumerable<string> values)
    {
        o.Append('[');
        var first = true;
        foreach (var v in values)
        {
            if (!first) o.Append(',');
            first = false;
            o.AppendJson(v);
        }
        o.Append(']');
    }

    // ---------- Đọc ----------

    /// <summary>Đọc payload: <c>payloadVersion</c> trước mọi trường khác, rồi kiểu (JSON nghiêm: không khoá trùng, không trường lạ, đúng kiểu), rồi nhất quán.</summary>
    public static AttemptPayload Decode(string text)
    {
        ParsedJson parsed;
        try
        {
            parsed = StrictJson.Parse(text, maxDepth: 16);
        }
        catch (JsonSyntaxException e)
        {
            throw new AttemptPayloadException.Malformed("không phải JSON: " + e.Message); // l10n-ignore
        }
        if (parsed.Root is not JsonObject root) throw new AttemptPayloadException.Malformed("gốc không phải object"); // l10n-ignore
        if (!root.Entries.TryGetValue("payloadVersion", out var versionValue) || versionValue is not JsonNumber versionNumber
            || Reader.PlainInteger(versionNumber.Literal) is not { } version)
        {
            throw new AttemptPayloadException.Malformed("thiếu hoặc sai payloadVersion"); // l10n-ignore
        }
        if (version < 1) throw new AttemptPayloadException.Malformed($"payloadVersion phải ≥ 1, nhận {version}"); // l10n-ignore
        if (version > CurrentVersion) throw new AttemptPayloadException.UnsupportedVersion(version, CurrentVersion);
        if (parsed.DuplicateKeys.Count > 0) throw new AttemptPayloadException.Malformed("khoá trùng: " + string.Join(", ", parsed.DuplicateKeys)); // l10n-ignore
        if (parsed.TrailingCommas.Count > 0) throw new AttemptPayloadException.Malformed("dấu phẩy thừa"); // l10n-ignore

        var payload = Reader.Payload(root);
        if (payload.ConsistencyProblem() is { } problem) throw new AttemptPayloadException.Inconsistent(problem);
        return payload;
    }

    private static class Reader
    {
        private static Exception Bad(string reason) => new AttemptPayloadException.Malformed(reason);

        private static void Keys(JsonObject o, string path, params string[] allowed)
        {
            foreach (var key in o.Entries.Keys)
            {
                if (!allowed.Contains(key)) throw Bad($"{path}: trường lạ \"{key}\""); // l10n-ignore
            }
        }

        private static JsonValue Get(JsonObject o, string key) =>
            o.Entries.TryGetValue(key, out var v) && v is not JsonNull ? v : throw Bad($"thiếu {key}"); // l10n-ignore

        private static JsonObject Obj(JsonObject o, string key) => Get(o, key) as JsonObject ?? throw Bad($"{key}: cần object"); // l10n-ignore

        private static IReadOnlyList<JsonValue> Arr(JsonObject o, string key) => (Get(o, key) as JsonArray)?.Items ?? throw Bad($"{key}: cần mảng"); // l10n-ignore

        private static string Str(JsonValue v, string what) => (v as JsonString)?.Value ?? throw Bad($"{what}: cần chuỗi"); // l10n-ignore

        private static string Str(JsonObject o, string key) => Str(Get(o, key), key);

        private static bool Bool(JsonObject o, string key) => (Get(o, key) as JsonBool)?.Value ?? throw Bad($"{key}: cần true/false"); // l10n-ignore

        /// <summary>Số nguyên của payload: chỉ chữ số thập phân (có thể có dấu trừ), không <c>.</c>/<c>e</c> (chặt như lõi Kotlin).</summary>
        internal static long? PlainInteger(string literal) =>
            literal.Length > 0 && literal.TrimStart('-').All(char.IsAsciiDigit)
            && long.TryParse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;

        private static int Int(JsonValue v, string what)
        {
            if (v is not JsonNumber n || PlainInteger(n.Literal) is not { } value || value < int.MinValue || value > int.MaxValue)
            {
                throw Bad($"{what}: cần số nguyên"); // l10n-ignore
            }
            return (int)value;
        }

        private static int Int(JsonObject o, string key) => Int(Get(o, key), key);

        private static Guid Uuid(string text) => StrictUuid.Parse(text) ?? throw Bad($"UUID sai \"{text}\""); // l10n-ignore

        private static OptionId Option(string text) => OptionId.Of(text) ?? throw Bad($"mã lựa chọn sai \"{text}\""); // l10n-ignore

        private static List<Guid> Uuids(JsonObject o, string key) => Arr(o, key).Select(v => Uuid(Str(v, key))).ToList();

        private static HashSet<Guid> UniqueIds(JsonObject o, string key)
        {
            var list = Uuids(o, key);
            var set = list.ToHashSet();
            if (set.Count != list.Count) throw Bad($"{key} có id trùng"); // l10n-ignore
            return set;
        }

        /// <summary>Map khoá UUID; hai khoá cùng một UUID (khác hoa/thường) là hỏng.</summary>
        private static Dictionary<Guid, JsonValue> UuidMap(JsonObject o, string key)
        {
            var result = new Dictionary<Guid, JsonValue>();
            foreach (var (k, v) in Obj(o, key).Entries)
            {
                if (!result.TryAdd(Uuid(k), v)) throw Bad($"{key}: hai khoá cùng một UUID"); // l10n-ignore
            }
            return result;
        }

        /// <summary>Seed: chuỗi thập phân thuần (không dấu <c>+</c>, không khoảng trắng), vừa 64 bit không dấu.</summary>
        internal static ulong? ParseSeed(string text) =>
            text.Length > 0 && text.All(char.IsAsciiDigit) && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;

        public static AttemptPayload Payload(JsonObject root)
        {
            Keys(root, "", "payloadVersion", "mode", "timeLimitMinutes", "paper", "answers", "flagged", "checkedQuestionIds", "result", "fingerprints");
            var mode = SessionModes.FromRaw(Str(root, "mode")) ?? throw Bad("mode lạ"); // l10n-ignore
            // Vắng mặt ở Luyện tập; null viết ra là hỏng (như lõi Kotlin, review PR #17 mục 8).
            int? timeLimit = root.Entries.TryGetValue("timeLimitMinutes", out var tl) ? Int(tl, "timeLimitMinutes") : null;

            var paper = Obj(root, "paper");
            Keys(paper, "paper", "examId", "options", "items");
            var options = Obj(paper, "options");
            Keys(options, "options", "selection", "shuffleQuestions", "shuffleOptions", "seed");
            var sel = Obj(options, "selection");
            var kind = Str(sel, "kind");
            QuestionSelection selection = kind switch
            {
                "all" => QuestionSelection.All.Instance,
                "sections" => new QuestionSelection.Sections(UniqueIds(sel, "sectionIds")),
                "random" => new QuestionSelection.Random(Int(sel, "count")),
                "questions" => new QuestionSelection.Questions(Uuids(sel, "questionIds")),
                var other => throw Bad($"kind lạ \"{other}\""), // l10n-ignore
            };
            // Mỗi kind chỉ có đúng khoá của nó.
            switch (kind)
            {
                case "all": Keys(sel, "selection", "kind"); break;
                case "sections": Keys(sel, "selection", "kind", "sectionIds"); break;
                case "random": Keys(sel, "selection", "kind", "count"); break;
                default: Keys(sel, "selection", "kind", "questionIds"); break;
            }
            var seed = ParseSeed(Str(options, "seed")) ?? throw Bad("seed phải là số thập phân 64 bit không dấu"); // l10n-ignore
            var items = Arr(paper, "items").Select(v =>
            {
                var item = v as JsonObject ?? throw Bad("items: cần object"); // l10n-ignore
                Keys(item, "items[]", "questionId", "sectionId", "optionOrder");
                var order = Arr(item, "optionOrder").Select(x => Option(Str(x, "optionOrder"))).ToList();
                if (order.Distinct().Count() != order.Count) throw Bad("thứ tự lựa chọn có mã trùng"); // l10n-ignore
                return new PaperItem(Uuid(Str(item, "questionId")), Uuid(Str(item, "sectionId")), order);
            }).ToList();
            var examPaper = new ExamPaper(
                Uuid(Str(paper, "examId")),
                new CompositionOptions(selection, Bool(options, "shuffleQuestions"), Bool(options, "shuffleOptions"), seed),
                items);

            var answers = new Dictionary<Guid, IReadOnlySet<OptionId>>();
            foreach (var (id, value) in UuidMap(root, "answers"))
            {
                var letters = (value as JsonArray)?.Items ?? throw Bad("answers: cần mảng"); // l10n-ignore
                var set = letters.Select(x => Option(Str(x, "answers"))).ToHashSet();
                if (set.Count != letters.Count) throw Bad($"đáp án câu {id} có lựa chọn trùng"); // l10n-ignore
                answers[id] = set;
            }

            var r = Obj(root, "result");
            Keys(r, "result", "total", "correct", "score1000", "percent", "passPercent", "passed", "sections", "outcomes", "questionIds");
            var sections = Arr(r, "sections").Select(v =>
            {
                var s = v as JsonObject ?? throw Bad("sections: cần object"); // l10n-ignore
                Keys(s, "sections[]", "sectionId", "title", "total", "correct");
                return new SectionScore(Uuid(Str(s, "sectionId")), Str(s, "title"), Int(s, "total"), Int(s, "correct"));
            }).ToList();
            var outcomes = new Dictionary<Guid, QuestionOutcome>();
            foreach (var (id, value) in UuidMap(r, "outcomes"))
            {
                outcomes[id] = Str(value, "outcomes") switch
                {
                    "correct" => QuestionOutcome.Correct,
                    "incorrect" => QuestionOutcome.Incorrect,
                    "unanswered" => QuestionOutcome.Unanswered,
                    var other => throw Bad($"kết quả lạ \"{other}\""), // l10n-ignore
                };
            }
            var result = new ScoreResult(
                Int(r, "total"), Int(r, "correct"), Int(r, "score1000"), Int(r, "percent"), Int(r, "passPercent"), Bool(r, "passed"),
                sections, outcomes, Uuids(r, "questionIds"));

            var fingerprints = UuidMap(root, "fingerprints").ToDictionary(kv => kv.Key, kv => Str(kv.Value, "fingerprints"));
            return new AttemptPayload(mode, timeLimit, examPaper, answers, UniqueIds(root, "flagged"), UniqueIds(root, "checkedQuestionIds"), result, fingerprints);
        }
    }
}
