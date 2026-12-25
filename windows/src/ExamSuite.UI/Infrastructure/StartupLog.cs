namespace ExamSuite.UI.Infrastructure;

/// <summary>Nhật ký khởi động cho người phát triển (%LocalAppData%\ExamSuite-Log\startup.log); không lên giao diện.</summary>
public static class StartupLog
{
    /// <summary>Chế độ cô lập của UI test ghi vào thư mục tạm.</summary>
    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ExamSuite-Log", "startup.log");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, DateTimeOffset.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + " " + line + Environment.NewLine);
        }
        catch (IOException)
        {
        }
    }
}
