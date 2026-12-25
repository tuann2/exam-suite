using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace ExamSuite.UITests;

// Các luồng của overview.md trên bản Windows (plan-windows-v1.md W5): luồng 1 (Luyện tập tới Xem lại bài), luồng 3 (đóng
// cửa sổ làm bài hỏi Bỏ bài?), luồng 4 (bản Admin: Đề mới → Lưu), Import đề… (.txt). Mỗi màn đi qua có kiểm trợ năng
// Axe.Windows. App chạy ở chế độ cô lập trong thư mục tạm; chạy tuần tự vì mỗi test lái một app có cửa sổ.
[Collection("UI")]
public sealed class StudentFlowTests
{
    private const string Sample = "Làm quen với Exam Suite";

    [Fact]
    public void Luồng_1_Luyện_tập_tới_Kết_quả_và_Xem_lại_bài()
    {
        using var app = AppDriver.Launch(admin: false);
        var library = app.Library;
        app.AssertAccessible("Thư viện");

        var row = AppDriver.Find(library, ControlType.ListItem, Sample);
        AppDriver.Click(row, "Luyện tập", "Practice");
        var name = AppDriver.Find(library, ControlType.Edit, "Tên thí sinh", "Candidate name");
        name.Patterns.Value.Pattern.SetValue("UI Test");
        app.AssertAccessible("Trước khi thi");
        AppDriver.Click(library, "Bắt đầu", "Start");

        var attempt = app.WaitWindow(t => t.StartsWith(Sample, StringComparison.Ordinal));
        app.AssertAccessible("Làm bài");
        AppDriver.Click(attempt, "A,");
        AppDriver.Click(attempt, "Rà soát & nộp", "Review & Submit");
        app.AssertAccessible("Rà soát & nộp");
        AppDriver.Click(attempt, "Nộp bài", "Submit");
        // Còn câu chưa làm: hộp "Vẫn nộp?" có nút Nộp bài (mặc định là Quay lại).
        if (AppDriver.TryFind(attempt, ControlType.Button, TimeSpan.FromSeconds(3), "Quay lại", "Go Back") is not null)
            Invoke(AppDriver.Find(attempt, ControlType.Button, "Nộp bài", "Submit"), primaryOf: attempt);

        var review = AppDriver.Find(attempt, ControlType.Button, "Xem lại bài", "Review Answers");
        app.AssertAccessible("Kết quả");
        AppDriver.Invoke(review);
        AppDriver.Find(attempt, ControlType.ComboBox);
        app.AssertAccessible("Xem lại bài");

        attempt.Close();
        app.WaitUntil(() => !app.HasWindow(Sample), "đóng cửa sổ làm bài đã nộp không hỏi");
        library.Close();
        app.WaitUntil(() => app.App.HasExited, "đóng Thư viện thì app thoát");
    }

    [Fact]
    public void Luồng_3_đóng_cửa_sổ_làm_bài_hỏi_Bỏ_bài()
    {
        using var app = AppDriver.Launch(admin: false);
        var library = app.Library;
        AppDriver.Click(AppDriver.Find(library, ControlType.ListItem, Sample), "Thi", "Exam");
        AppDriver.Find(library, ControlType.Edit, "Tên thí sinh", "Candidate name").Patterns.Value.Pattern.SetValue("UI Test");
        AppDriver.Click(library, "Bắt đầu", "Start");
        var attempt = app.WaitWindow(t => t.StartsWith(Sample, StringComparison.Ordinal));

        attempt.Close();
        AppDriver.Click(attempt, "Tiếp tục làm", "Keep Working");
        Thread.Sleep(500);
        Assert.True(app.HasWindow(Sample), "Tiếp tục làm giữ cửa sổ làm bài");

        attempt.Close();
        AppDriver.Click(attempt, "Bỏ bài", "Abandon");
        app.WaitUntil(() => !app.HasWindow(Sample), "Bỏ bài thì cửa sổ làm bài đóng");
    }

    private static void Invoke(AutomationElement button, Window primaryOf)
    {
        // Hộp thoại có hai nút cùng tên "Nộp bài" (nút của màn và nút của hộp): nút của hộp là PrimaryButton.
        var primary = primaryOf.FindAllDescendants(cf => cf.ByAutomationId("PrimaryButton")).FirstOrDefault() ?? button;
        AppDriver.Invoke(primary);
    }
}

[Collection("UI")]
public sealed class AdminFlowTests
{
    [Fact]
    public void Luồng_4_Đề_mới_rồi_Lưu()
    {
        var dir = AppDriver.NewDirectory();
        var target = Path.Combine(dir, "de-moi.exam");
        using var app = AppDriver.Launch(admin: true, dir, target);
        var library = app.Library;
        app.AssertAccessible("Thư viện (Admin)");
        AppDriver.Click(library, "Đề mới", "New Exam");
        var editor = app.WaitWindow(t => t != library.Title && !t.StartsWith("PopupHost", StringComparison.Ordinal) && t.Length > 0);
        app.AssertAccessible("Soạn đề");
        editor.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_S);
        app.WaitUntil(() => File.Exists(target) && new FileInfo(target).Length > 0, "Lưu ghi file .exam");
    }

    [Fact]
    public void Import_đề_txt_mở_cửa_sổ_soạn_đề_kèm_báo_cáo()
    {
        var dir = AppDriver.NewDirectory();
        var source = Path.Combine(dir, "de-import.txt");
        File.WriteAllText(source, """
            Q1:
            Thủ đô của Việt Nam là gì?
            A. Hà Nội
            B. Huế
            Correct Answer: A

            Q2:
            Chọn hai số chẵn:
            A) 2
            B) 3
            C) 4
            Answer: A, C

            Q3:
            Câu thiếu đáp án đúng nên bị bỏ, để báo cáo import có một mục:
            A. Một
            B. Hai
            """, new UTF8Encoding(false));
        using var app = AppDriver.Launch(admin: true, dir, source);
        var library = app.Library;
        var file = AppDriver.Find(library, ControlType.MenuItem, "Tệp", "File");
        file.Click();
        app.FindInApp(ControlType.MenuItem, "Import đề…", "Import Exam…").Click();
        var import = app.WaitWindow(t => t is "Import đề" or "Import Exam");
        var open = AppDriver.Find(import, ControlType.Button, "Mở để soạn", "Open in Editor");
        // File .txt không có ngưỡng đậu và thời gian thi: hai ô để trống, người dùng phải điền (import.md, hộp xác nhận).
        AppDriver.Find(import, ControlType.Edit, "Ngưỡng đậu", "Pass mark").Patterns.Value.Pattern.SetValue("70");
        AppDriver.Find(import, ControlType.Edit, "Thời gian thi", "Time limit").Patterns.Value.Pattern.SetValue("30");
        try
        {
            app.WaitUntil(() => open.IsEnabled, "đọc xong file import, nút Mở để soạn bật");
        }
        catch (TimeoutException e)
        {
            var texts = import.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name);
            throw new TimeoutException(e.Message + "; chữ trên cửa sổ: " + string.Join(" | ", texts), e);
        }
        app.AssertAccessible("Import đề: xác nhận");
        AppDriver.Invoke(open);
        var editor = app.WaitWindow(t => t != library.Title && t is not ("Import đề" or "Import Exam") && !t.StartsWith("PopupHost", StringComparison.Ordinal) && t.Length > 0);
        AppDriver.Find(editor, ControlType.Button, "Hiện/ẩn báo cáo import", "Show/Hide Import Report");
        app.AssertAccessible("Soạn đề sau Import");
    }
}

[CollectionDefinition("UI", DisableParallelization = true)]
public sealed class UiCollection;
