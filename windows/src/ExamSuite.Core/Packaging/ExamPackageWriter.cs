using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExamSuite.Core.Model;

namespace ExamSuite.Core.Packaging;

/// <summary>
/// Ghi gói <c>.exam</c> (docs/product/exam-format.md, mục Gói). <c>exam.json</c> theo schema v1, khoá theo thứ tự của
/// schema, trường tuỳ chọn vắng (null, <c>hideAnswers</c> false) thì không ghi. Ảnh ghi không nén (ảnh đã nén sẵn), theo
/// thứ tự đường dẫn. Lưu file: <see cref="WriteAtomically"/> ghi file tạm cùng thư mục rồi thay (bản Admin, đề mẫu).
/// </summary>
public static class ExamPackageWriter
{
    public static void Write(Exam exam, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> media, Stream output)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8);
        var manifest = zip.CreateEntry(ExamFormat.ManifestName, CompressionLevel.Optimal);
        using (var stream = manifest.Open())
        {
            var bytes = new UTF8Encoding(false).GetBytes(Manifest(exam));
            stream.Write(bytes);
        }
        foreach (var path in media.Keys.Order(StringComparer.Ordinal))
        {
            var entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
            using var stream = entry.Open();
            stream.Write(media[path].Span);
        }
    }

    /// <summary>Ghi gói vào file tạm cạnh <paramref name="path"/> rồi đổi tên đè lên (không để lại file nửa chừng).</summary>
    public static void WriteAtomically(Exam exam, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> media, string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Write(exam, media, stream);
                stream.Flush(flushToDisk: true);
            }
            MoveWithRetry(temp, path);
        }
        finally
        {
            // Dọn file tạm không được che lỗi gốc (trình diệt virus có thể giữ file trong chốc lát).
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Thay file đích bằng file tạm. Windows từ chối thay file đang được tiến trình khác mở (kể cả với
    /// <c>FileShare.Delete</c>, vì <c>MoveFileEx</c> không dùng ngữ nghĩa POSIX); Thư viện chỉ mở file đề trong chốc lát,
    /// nên thử lại tối đa khoảng 2 giây rồi mới báo lỗi.
    /// </summary>
    private static void MoveWithRetry(string temp, string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException && attempt < 20)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary><c>exam.json</c> của đề, khoá theo thứ tự của schema; cũng là cách so cấu trúc hai đề.</summary>
    public static string Manifest(Exam exam)
    {
        var o = new StringBuilder();
        o.Append("{\"formatVersion\":").Append(exam.FormatVersion.ToString(CultureInfo.InvariantCulture));
        o.Append(",\"id\":").AppendJson(exam.Id.ToString());
        o.Append(",\"title\":").AppendJson(exam.Title);
        if (exam.Code is { } code) o.Append(",\"code\":").AppendJson(code);
        o.Append(",\"passPercent\":").Append(exam.PassPercent.ToString(CultureInfo.InvariantCulture));
        o.Append(",\"timeLimitMinutes\":").Append(exam.TimeLimitMinutes.ToString(CultureInfo.InvariantCulture));
        if (exam.HideAnswers) o.Append(",\"hideAnswers\":true");
        if (exam.Instructions is { } instructions) o.Append(",\"instructions\":").AppendJson(instructions);
        o.Append(",\"sections\":[");
        for (var s = 0; s < exam.Sections.Count; s++)
        {
            var section = exam.Sections[s];
            if (s > 0) o.Append(',');
            o.Append("{\"id\":").AppendJson(section.Id.ToString());
            o.Append(",\"title\":").AppendJson(section.Title);
            o.Append(",\"questions\":[");
            for (var q = 0; q < section.Questions.Count; q++)
            {
                if (q > 0) o.Append(',');
                WriteQuestion(section.Questions[q], o);
            }
            o.Append("]}");
        }
        o.Append("]}");
        return o.ToString();
    }

    private static void WriteQuestion(Question question, StringBuilder o)
    {
        o.Append("{\"id\":").AppendJson(question.Id.ToString());
        o.Append(",\"type\":").AppendJson(question.Type.Raw());
        o.Append(",\"text\":").AppendJson(question.Text);
        if (question.Image is { } image) o.Append(",\"image\":").AppendJson(image);
        o.Append(",\"options\":[");
        for (var i = 0; i < question.Options.Count; i++)
        {
            if (i > 0) o.Append(',');
            o.Append("{\"id\":").AppendJson(question.Options[i].Id.ToString());
            o.Append(",\"text\":").AppendJson(question.Options[i].Text).Append('}');
        }
        o.Append("],\"correct\":[");
        for (var i = 0; i < question.Correct.Count; i++)
        {
            if (i > 0) o.Append(',');
            o.AppendJson(question.Correct[i].ToString());
        }
        o.Append(']');
        if (question.Explanation is { } explanation) o.Append(",\"explanation\":").AppendJson(explanation);
        o.Append('}');
    }
}

internal static class JsonWriting
{
    private const string Hex = "0123456789abcdef";

    /// <summary>Chuỗi JSON: thoát <c>"</c>, <c>\</c> và U+0000–U+001F; ký tự khác ghi nguyên.</summary>
    public static StringBuilder AppendJson(this StringBuilder o, string value)
    {
        o.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': o.Append("\\\""); break;
                case '\\': o.Append("\\\\"); break;
                case '\n': o.Append("\\n"); break;
                case '\r': o.Append("\\r"); break;
                case '\t': o.Append("\\t"); break;
                case < ' ': o.Append("\\u00").Append(Hex[c >> 4]).Append(Hex[c & 0x0F]); break;
                default: o.Append(c); break;
            }
        }
        return o.Append('"');
    }
}
