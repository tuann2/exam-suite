using System.Text;
using ExamSuite.Core.Text;
using ExamSuite.Core.Validation;

namespace ExamSuite.Import;

/// <summary>Chuẩn hoá chuỗi khi import (import.md, Luồng): NFC, bỏ khoảng trắng hai đầu, nối dòng, thoát Markdown khi cần.</summary>
internal static class TextNormalizer
{
    /// <summary>NFC rồi bỏ code point <c>White_Space</c> ở hai đầu (cùng định nghĩa với <see cref="ExamValidator"/>).</summary>
    public static string Clean(string s) => ExamValidator.Trimmed(s.Normalize(NormalizationForm.FormC));

    public static string TrimWhitespace(string s) => ExamValidator.Trimmed(s);

    public static bool IsBlank(string s) => ExamValidator.IsBlank(s);

    /// <summary>Nối các dòng (đã bỏ khoảng trắng hai đầu) theo quy tắc txt của import.md.</summary>
    public static string JoinLines(IReadOnlyList<string> lines)
    {
        var paragraphs = new List<string>();
        var current = "";
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                if (current.Length > 0) paragraphs.Add(current);
                current = "";
            }
            else if (current.Length == 0)
            {
                current = line;
            }
            else if (EndsWithJoiningHyphen(current))
            {
                current += line;
            }
            else
            {
                current += " " + line;
            }
        }
        if (current.Length > 0) paragraphs.Add(current);
        return string.Join("\n\n", paragraphs);
    }

    private static bool EndsWithJoiningHyphen(string s)
    {
        if (s.Length < 2 || s[^1] != '-') return false;
        var before = s[^2];
        return !char.IsWhiteSpace(before) && before != '-';
    }

    private const string MarkdownSpecials = "\\`*_[]<>~";

    /// <summary>
    /// <c>true</c> nếu văn bản trơn hiển thị khác đi khi đọc bằng bộ Markdown cơ bản của app (ví dụ <c>*a*</c>,
    /// <c>`code`</c>, <c>[a](b)</c>, <c>\*</c>), tức cần thoát ký tự; không thì giữ nguyên (<c>s3:*</c>, <c>snake_case</c>).
    /// </summary>
    public static bool NeedsMarkdownEscaping(string plain)
    {
        var hasSpecial = false;
        foreach (var c in plain)
        {
            if (MarkdownSpecials.Contains(c, StringComparison.Ordinal))
            {
                hasSpecial = true;
                break;
            }
        }
        if (!hasSpecial) return false;
        var spans = Markdown.Spans(plain);
        if (spans.Any(s => s.Bold || s.Italic || s.Code)) return true;
        return string.Concat(spans.Select(s => s.Text)) != plain;
    }

    public static string EscapeMarkdown(string plain)
    {
        var o = new StringBuilder(plain.Length);
        foreach (var c in plain)
        {
            if (MarkdownSpecials.Contains(c, StringComparison.Ordinal)) o.Append('\\');
            o.Append(c);
        }
        return o.ToString();
    }

    public static string MarkdownFromPlain(string plain) => NeedsMarkdownEscaping(plain) ? EscapeMarkdown(plain) : plain;
}
