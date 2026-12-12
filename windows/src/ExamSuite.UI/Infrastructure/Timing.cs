using System.Diagnostics;
using System.Globalization;

namespace ExamSuite.UI.Infrastructure;

/// <summary>
/// Đo thời gian thao tác đề lớn (large-exams.md, W5): chỉ khi biến môi trường <c>EXAMSUITE_TIMING=1</c>, ghi dòng
/// <c>Timing: &lt;mã&gt; &lt;ms&gt;</c> vào nhật ký khởi động. Bảng mã và số đo ở docs/notes/windows-measurements.md.
/// </summary>
public static class Timing
{
    public static bool Enabled { get; } = Environment.GetEnvironmentVariable("EXAMSUITE_TIMING") == "1";

    /// <summary>Đo một đoạn: <c>using (Timing.Measure("attempt.start")) …</c>; tắt thì không tốn gì.</summary>
    public static Scope Measure(string name) => new(Enabled ? name : null, Enabled ? Stopwatch.GetTimestamp() : 0);

    public static void Record(string name, TimeSpan elapsed)
    {
        if (Enabled) StartupLog.Write("Timing: " + name + " " + elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture));
    }

    /// <summary>Thời gian từ lúc tiến trình bắt đầu (mở app tới khi Thư viện hiện).</summary>
    public static void RecordSinceProcessStart(string name)
    {
        if (Enabled) Record(name, DateTime.Now - Process.GetCurrentProcess().StartTime);
    }

    public readonly struct Scope(string? name, long start) : IDisposable
    {
        public void Dispose()
        {
            if (name is not null) Record(name, Stopwatch.GetElapsedTime(start));
        }
    }
}
