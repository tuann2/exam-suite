using System.Security.Cryptography;
using System.Text;
using ExamSuite.Core.Model;

namespace ExamSuite.Core.Packaging;

/// <summary>
/// Dấu vân tay câu: SHA-256 (hex thường) của dạng chuẩn phiên bản 1, <b>cùng thuật toán với <c>QuestionFingerprint</c>
/// của bản macOS và Android</b> (quy tắc "câu đã sửa sau lần thi" giống hệt). Vector cố định:
/// fixtures/vectors/question-fingerprints.json.
/// <para>
/// Dạng chuẩn: object JSON viết liền, khoá sắp xếp, UTF-8:
/// <c>{"correct":[…],"explanation":"…"|null,"image":"…"|null,"options":[{"id":"A","text":"…"},…],"text":"…","type":"…"}</c>;
/// <c>correct</c> sắp xếp, bỏ trùng; <c>options</c> theo thứ tự file; chuỗi NFC; chỉ escape <c>"</c>, <c>\</c>,
/// U+0000–U+001F (<c>\b \f \n \r \t</c> dạng ngắn, còn lại <c>\u00xx</c> hex thường). Không gồm id câu và phần.
/// </para>
/// </summary>
public static class QuestionFingerprint
{
    public static string Fingerprint(Question question) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJson(question))));

    /// <summary>Dấu vân tay mọi câu theo id; id trùng (đề sai) thì lấy lần xuất hiện đầu.</summary>
    public static IReadOnlyDictionary<Guid, string> Fingerprints(Exam exam)
    {
        var result = new Dictionary<Guid, string>();
        foreach (var q in exam.AllQuestions) result.TryAdd(q.Id, Fingerprint(q));
        return result;
    }

    public static string CanonicalJson(Question question)
    {
        var o = new StringBuilder();
        o.Append("{\"correct\":[");
        o.AppendJoin(',', question.Correct.Distinct().Order().Select(id => Str(id.ToString())));
        o.Append("],\"explanation\":").Append(question.Explanation is { } e ? Str(e) : "null");
        o.Append(",\"image\":").Append(question.Image is { } i ? Str(i) : "null");
        o.Append(",\"options\":[");
        o.AppendJoin(',', question.Options.Select(opt => "{\"id\":" + Str(opt.Id.ToString()) + ",\"text\":" + Str(opt.Text) + "}"));
        o.Append("],\"text\":").Append(Str(question.Text));
        o.Append(",\"type\":").Append(Str(question.Type.Raw()));
        o.Append('}');
        return o.ToString();
    }

    private static string Str(string value)
    {
        var o = new StringBuilder("\"");
        foreach (var rune in value.Normalize(NormalizationForm.FormC).EnumerateRunes())
        {
            var cp = rune.Value;
            switch (cp)
            {
                case '"': o.Append("\\\""); break;
                case '\\': o.Append("\\\\"); break;
                case 0x08: o.Append("\\b"); break;
                case 0x0C: o.Append("\\f"); break;
                case 0x0A: o.Append("\\n"); break;
                case 0x0D: o.Append("\\r"); break;
                case 0x09: o.Append("\\t"); break;
                case < 0x20: o.Append("\\u00").Append(((byte)cp).ToString("x2", System.Globalization.CultureInfo.InvariantCulture)); break;
                default: o.Append(rune.ToString()); break;
            }
        }
        return o.Append('"').ToString();
    }
}
