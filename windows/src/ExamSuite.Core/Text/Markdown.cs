using System.Text;

namespace ExamSuite.Core.Text;

/// <summary>Một đoạn chữ với kiểu Markdown cơ bản (exam-format.md: đậm, nghiêng, mã trong dòng).</summary>
public sealed record MarkdownSpan(string Text, bool Bold = false, bool Italic = false, bool Code = false);

/// <summary>
/// Markdown cơ bản của nội dung đề, chỉ cú pháp trong dòng, giữ xuống dòng (như <c>PlainMarkdown</c> của bản macOS và
/// <c>Markdown</c> của Android): <c>**đậm**</c>/<c>__đậm__</c>, <c>*nghiêng*</c>/<c>_nghiêng_</c>, <c>`mã`</c>,
/// <c>[chữ](liên kết)</c> (giữ chữ), escape <c>\*</c>. Không bảng, ảnh, HTML. Cặp ký hiệu không đóng thì giữ nguyên chữ.
/// </summary>
public static class Markdown
{
    private const string Punctuation = "\\`*_{}[]()#+-.!~|<>\"'";

    /// <summary>
    /// Trần lồng nhau của đậm/nghiêng/liên kết. Câu hợp lệ dài 10.000 code point có thể lồng hàng nghìn cấp; vượt trần thì
    /// phần trong giữ nguyên chữ, không đệ quy tiếp (không tràn ngăn xếp; review độc lập PR #17, mục 4).
    /// </summary>
    public const int MaxNesting = 32;

    /// <summary>Chữ trơn đã bỏ ký hiệu, cho câu đọc của Narrator.</summary>
    public static string PlainText(string source) => string.Concat(Spans(source).Select(s => s.Text));

    public static IReadOnlyList<MarkdownSpan> Spans(string source)
    {
        var output = new List<MarkdownSpan>();
        Parse(source, bold: false, italic: false, output, depth: 0);
        return Merge(output);
    }

    private static void Parse(string s, bool bold, bool italic, List<MarkdownSpan> output, int depth)
    {
        if (depth > MaxNesting)
        {
            if (s.Length > 0) output.Add(new MarkdownSpan(s, bold, italic));
            return;
        }
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length > 0) output.Add(new MarkdownSpan(text.ToString(), bold, italic));
            text.Clear();
        }
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length && Punctuation.Contains(s[i + 1], StringComparison.Ordinal))
            {
                text.Append(s[i + 1]);
                i += 2;
            }
            else if (c == '`')
            {
                var run = RunLength(s, i, '`');
                var close = FindRun(s, i + run, '`', run);
                if (close < 0)
                {
                    text.Append(s, i, run);
                    i += run;
                }
                else
                {
                    Flush();
                    var content = s[(i + run)..close];
                    if (content.Length >= 2 && content[0] == ' ' && content[^1] == ' ' && !string.IsNullOrWhiteSpace(content))
                    {
                        content = content[1..^1];
                    }
                    output.Add(new MarkdownSpan(content, bold, italic, Code: true));
                    i = close + run;
                }
            }
            else if (c == '[')
            {
                var end = MatchingBracket(s, i);
                if (end > 0 && end + 1 < s.Length && s[end + 1] == '(' && s.IndexOf(')', end + 2) > 0)
                {
                    Flush();
                    Parse(s[(i + 1)..end], bold, italic, output, depth + 1);
                    i = s.IndexOf(')', end + 2) + 1;
                }
                else
                {
                    text.Append(c);
                    i++;
                }
            }
            else if ((c == '*' || c == '_') && CanOpen(s, i, c))
            {
                var full = RunLength(s, i, c);
                var run = Math.Min(full, 3);
                var close = FindClosing(s, i + run, c, run);
                if (close < 0)
                {
                    text.Append(s, i, full);
                    i += full;
                }
                else
                {
                    Flush();
                    Parse(s[(i + run)..close], bold || run >= 2, italic || run != 2, output, depth + 1);
                    i = close + run;
                }
            }
            else
            {
                text.Append(c);
                i++;
            }
        }
        Flush();
    }

    private static int RunLength(string s, int from, char c)
    {
        var n = 0;
        while (from + n < s.Length && s[from + n] == c) n++;
        return n;
    }

    private static int FindRun(string s, int from, char c, int length)
    {
        var i = from;
        while (i < s.Length)
        {
            if (s[i] == c)
            {
                var n = RunLength(s, i, c);
                if (n == length) return i;
                i += n;
            }
            else
            {
                i++;
            }
        }
        return -1;
    }

    /// <summary>Mở được khi ký tự sau không phải khoảng trắng; <c>_</c> không mở giữa chữ (<c>snake_case</c>).</summary>
    private static bool CanOpen(string s, int i, char c)
    {
        var afterIndex = i + RunLength(s, i, c);
        if (afterIndex >= s.Length) return false;
        if (char.IsWhiteSpace(s[afterIndex])) return false;
        if (c == '_' && i > 0 && char.IsLetterOrDigit(s[i - 1])) return false;
        return true;
    }

    /// <summary>Dấu đóng cùng loại, đủ độ dài, ký tự trước không phải khoảng trắng; <c>_</c> không đóng giữa chữ.</summary>
    private static int FindClosing(string s, int from, char c, int length)
    {
        var i = from;
        while (i < s.Length)
        {
            if (s[i] == '\\')
            {
                i += 2;
            }
            else if (s[i] == '`')
            {
                var run = RunLength(s, i, '`');
                var close = FindRun(s, i + run, '`', run);
                i = close < 0 ? i + run : close + run;
            }
            else if (s[i] == c)
            {
                var n = RunLength(s, i, c);
                char? before = i - 1 >= 0 ? s[i - 1] : null;
                char? after = i + n < s.Length ? s[i + n] : null;
                var closes = n >= length && i > from && before is { } b && !char.IsWhiteSpace(b)
                    && !(c == '_' && after is { } a && char.IsLetterOrDigit(a));
                if (closes) return i + (n - length);
                i += n;
            }
            else
            {
                i++;
            }
        }
        return -1;
    }

    private static int MatchingBracket(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '[':
                    depth++;
                    break;
                case ']':
                    if (--depth == 0) return i;
                    break;
                case '\n':
                    return -1;
            }
        }
        return -1;
    }

    private static List<MarkdownSpan> Merge(List<MarkdownSpan> spans)
    {
        var output = new List<MarkdownSpan>();
        foreach (var span in spans)
        {
            if (span.Text.Length == 0) continue;
            if (output.Count > 0 && output[^1] is var last && last.Bold == span.Bold && last.Italic == span.Italic && last.Code == span.Code)
            {
                output[^1] = last with { Text = last.Text + span.Text };
            }
            else
            {
                output.Add(span);
            }
        }
        return output;
    }
}
