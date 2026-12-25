using System.Globalization;
using ExamSuite.Core.Attempt;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Review;
using ExamSuite.Core.Scoring;
using ExamSuite.Core.Session;
using ExamSuite.Core.Tests;
using ExamSuite.Data;
using Microsoft.Data.Sqlite;
using static ExamSuite.Core.Tests.Build;

namespace ExamSuite.ViewModels.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("examsuite-vm-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Định dạng theo ngôn ngữ giao diện, không theo Region; tìm không dấu.</summary>
public class FormattingTests
{
    [Fact]
    public void Ngôn_ngữ_giao_diện_theo_danh_sách_ưu_tiên_bỏ_vùng_không_khớp_thì_tiếng_Việt()
    {
        Assert.Equal("en", InterfaceCulture.Resolve(["en-GB", "vi-VN"]).Language);
        Assert.Equal("vi", InterfaceCulture.Resolve(["fr-FR", "vi"]).Language);
        Assert.Equal("vi", InterfaceCulture.Resolve(["ja-JP"]).Language);
        Assert.Equal("vi", InterfaceCulture.Resolve([]).Language);
    }

    [Fact]
    public void Số_phần_trăm_ngày_giờ_theo_ngôn_ngữ_giao_diện_dưới_Region_khác()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("1.234", InterfaceCulture.Vietnamese.Number(1234));
            Assert.Equal("1,234", InterfaceCulture.English.Number(1234));
            Assert.Equal("72%", InterfaceCulture.Vietnamese.Percent(72).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal));
            Assert.Equal("72%", InterfaceCulture.English.Percent(72));
            var t = new DateTimeOffset(2026, 10, 15, 14, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 10, 15, 14, 5, 0)));
            Assert.Equal("14:05 15/10/2026", InterfaceCulture.Vietnamese.DateTime(t));
            Assert.Equal("10/15/2026, 2:05 PM", InterfaceCulture.English.DateTime(t));
            Assert.Equal("1000", InterfaceCulture.Scale1000(1000));
            Assert.IsType<GregorianCalendar>(InterfaceCulture.Vietnamese.Culture.DateTimeFormat.Calendar);
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void Đồng_hồ_mm_ss_từ_60_phút_là_h_mm_ss()
    {
        Assert.Equal("05:00", InterfaceCulture.Clock(300));
        Assert.Equal("00:01", InterfaceCulture.Clock(0.2));
        Assert.Equal("59:59", InterfaceCulture.Clock(3599));
        Assert.Equal("1:00:00", InterfaceCulture.Clock(3600));
        Assert.Equal("00:02", InterfaceCulture.Elapsed(2.9));
    }

    [Fact]
    public void Tìm_không_phân_biệt_hoa_thường_và_dấu_d_khớp_đ()
    {
        Assert.True(SearchText.Matches("toan", "Toán cao cấp"));
        Assert.True(SearchText.Matches("de", "Đề mẫu"));
        Assert.True(SearchText.Matches("AN TOAN", "An toàn thông tin"));
        Assert.True(SearchText.Matches("ma-1", "Tiêu đề", "MA-1"));
        Assert.False(SearchText.Matches("vat ly", "Toán"));
        Assert.True(SearchText.Matches("  ", "bất kỳ"));
    }

    [Fact]
    public void Cỡ_chữ_nội_dung_100_115_130_150()
    {
        Assert.Equal(115, ContentZoom.ZoomIn(100));
        Assert.Equal(150, ContentZoom.ZoomIn(150));
        Assert.Equal(100, ContentZoom.ZoomOut(100));
        Assert.Equal(130, ContentZoom.ZoomOut(150));
        Assert.Equal(100, ContentZoom.Normalize(120));
        Assert.False(ContentZoom.CanZoomIn(150));
        Assert.False(ContentZoom.CanZoomOut(100));
    }
}

/// <summary>Tương phản (library.md phương án 8, accessibility-localization.md): chữ nhỏ ≥ 4,5:1, biểu tượng ≥ 3:1.</summary>
public class ContrastTests
{
    [Fact]
    public void Màu_của_app_đạt_tương_phản_trên_mọi_nền_Windows_sáng_và_tối()
    {
        foreach (var bg in AppPalette.LightBackgrounds)
        {
            foreach (var pair in new[] { AppPalette.AccentForeground, AppPalette.Positive, AppPalette.Warning, AppPalette.Critical })
            {
                Assert.True(Rgb.Contrast(pair.Light, bg) >= 4.5, $"{pair.Light} trên {bg}");
                Assert.True(Rgb.Contrast(pair.Light, Rgb.Flatten(pair.Light, AppPalette.TintedBackgroundOpacity, bg)) >= 4.5, $"{pair.Light} trên nền pha của nó");
            }
        }
        foreach (var bg in AppPalette.DarkBackgrounds)
        {
            foreach (var pair in new[] { AppPalette.AccentForeground, AppPalette.Positive, AppPalette.Warning, AppPalette.Critical })
            {
                Assert.True(Rgb.Contrast(pair.Dark, bg) >= 4.5, $"{pair.Dark} trên {bg}");
            }
        }
        Assert.True(Rgb.Contrast(AppPalette.White, AppPalette.AccentFill.Light) >= 4.5);
        Assert.True(Rgb.Contrast(AppPalette.White, AppPalette.AuthoringFill.Light) >= 4.5);
    }

    [Theory]
    [InlineData(ReadingBackground.System, false)]
    [InlineData(ReadingBackground.System, true)]
    [InlineData(ReadingBackground.White, false)]
    [InlineData(ReadingBackground.Sepia, false)]
    [InlineData(ReadingBackground.SoftGray, false)]
    [InlineData(ReadingBackground.Dark, true)]
    public void Năm_bộ_nền_đọc_đạt_tương_phản(ReadingBackground background, bool systemDark)
    {
        var p = ReadingPalette.For(background, systemDark);
        foreach (var bg in new[] { p.Background, p.SelectedOptionBackground, p.ExplanationBackground })
        {
            Assert.True(Rgb.Contrast(p.Text, bg) >= 4.5, $"chữ trên {bg}");
            Assert.True(Rgb.Contrast(p.SecondaryText, bg) >= 4.5, $"chữ phụ trên {bg}");
        }
        foreach (var tone in new[] { p.Accent, p.Positive, p.Critical, p.Warning })
        {
            Assert.True(Rgb.Contrast(tone, p.Background) >= 4.5, $"{tone} trên nền");
            Assert.True(Rgb.Contrast(tone, p.Tinted(tone)) >= 4.5, $"{tone} trên nền pha");
        }
        Assert.True(Rgb.Contrast(p.Border, p.Background) >= 1.2);
    }

    [Theory]
    [InlineData(0x000000u, 0xFFFFFFu, 0xFFFF00u, true)]  // Night sky / Aquatic kiểu nền tối
    [InlineData(0xFFFAEFu, 0x202020u, 0x1C5E75u, false)] // Desert kiểu nền sáng
    public void Contrast_themes_dùng_màu_hệ_thống_không_pha_nền(uint window, uint text, uint hotlight, bool dark)
    {
        var p = ReadingPalette.Contrast(Rgb.Hex(window), Rgb.Hex(text), Rgb.Hex(hotlight));
        Assert.True(p.IsContrast);
        Assert.Equal(dark, p.IsDark);
        Assert.Equal(Rgb.Hex(window), p.Background);
        Assert.Equal(p.Background, p.SelectedOptionBackground);
        Assert.Equal(p.Background, p.ExplanationBackground);
        Assert.Equal(p.Background, p.Tinted(p.Positive));
        foreach (var tone in new[] { p.Text, p.SecondaryText, p.Positive, p.Critical, p.Warning, p.Border }) Assert.Equal(Rgb.Hex(text), tone);
        Assert.Equal(Rgb.Hex(hotlight), p.Accent);
        Assert.False(ReadingPalette.White.IsContrast);
    }
}

public class LibraryViewModelTests
{
    private static string Copy(TempDir dir, string fixture, string? name = null)
    {
        var path = dir.File(name ?? fixture + ".exam");
        File.Copy(Zip.Pack(Repo.ExamDir(fixture)), path, overwrite: true);
        return path;
    }

    [Fact]
    public async Task Thêm_nhiều_file_báo_gọn_trùng_khác_file_hỏi_Dùng_file_mới_xoá_có_Hoàn_tác()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var vm = new LibraryViewModel(store);
        vm.Load();
        var a = Copy(dir, "kien-thuc-chung");
        var b = Copy(dir, "toi-thieu");
        var bad = dir.File("hong.exam");
        File.WriteAllText(bad, "x");
        var report = await vm.AddFilesAsync([a, b, bad, a]);
        Assert.Equal(2, report.Added.Count);
        Assert.Single(report.Rejected);
        Assert.Single(report.AlreadyInLibrary);
        Assert.Equal(2, vm.Visible.Count);

        var copy = Copy(dir, "kien-thuc-chung", "ban-sao.exam");
        var conflict = Assert.Single((await vm.AddFilesAsync([copy])).Conflicts);
        Assert.Equal(System.IO.Path.GetFullPath(copy), vm.UseNewFile(conflict)!.Entry.Path);

        var item = vm.Visible[0];
        vm.Remove(item);
        Assert.Single(vm.Visible);
        Assert.True(vm.CanUndoRemove);
        var restored = vm.UndoRemove()!;
        Assert.Equal(item.ExamId, restored.ExamId);
        Assert.True(restored.CanStart);
        Assert.Equal(EntryStatusKind.Ready, restored.Status.Kind);
        Assert.Equal(2, vm.Visible.Count);
        Assert.False(vm.CanUndoRemove);
    }

    [Fact]
    public async Task Tìm_và_sắp_xếp_theo_tên_tiếng_Việt_điểm_lần_trước_gần_đây_nhớ_cách_sắp_xếp()
    {
        using var dir = new TempDir();
        var data = dir.File("data");
        var store = LibraryStore.Open(data, AppVariant.Student);
        SampleExams.InstallIfNeeded(store, Repo.Samples, data);
        var vm = new LibraryViewModel(store);
        vm.Load();
        await vm.AddFilesAsync([Copy(dir, "kien-thuc-chung")]);
        Assert.True(vm.ShowWelcome);
        vm.Sort = LibrarySort.Name;
        var titles = vm.Visible.Select(i => i.Title).ToList();
        Assert.Equal(titles.Order(Comparer<string>.Create((x, y) => CultureInfo.GetCultureInfo("vi-VN").CompareInfo.Compare(x, y, CompareOptions.IgnoreCase))).ToList(), titles);
        Assert.Equal(nameof(LibrarySort.Name), store.Setting(SettingKeys.LibrarySort));
        Assert.Equal(LibrarySort.Name, new LibraryViewModel(store).Sort);
        vm.Query = "an toan";
        Assert.All(vm.Visible, i => Assert.Contains("toàn", i.Title, StringComparison.OrdinalIgnoreCase));
        vm.Query = "khong co de nay";
        Assert.True(vm.HasNoMatches);
        vm.Query = "";
        vm.DismissWelcome();
        Assert.False(vm.ShowWelcome);
    }

    [Fact]
    public async Task Làm_mới_cập_nhật_trạng_thái_đề_chưa_Sẵn_sàng_không_bắt_đầu_được()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var path = Copy(dir, "kien-thuc-chung");
        store.Add(path);
        var vm = new LibraryViewModel(store);
        vm.Load();
        Assert.Equal(EntryStatusKind.Checking, vm.Visible[0].Status.Kind);
        Assert.False(vm.Visible[0].CanStart);
        await vm.RefreshAllAsync();
        Assert.True(vm.Visible[0].CanStart);
        File.Delete(path);
        await vm.RefreshAllAsync();
        Assert.Equal(EntryStatusKind.Missing, vm.Visible[0].Status.Kind);
        Assert.False(vm.Visible[0].CanStart);
    }

    [Fact]
    public async Task Thêm_lại_file_hỏng_cập_nhật_trạng_thái_thẻ_và_Hoàn_tác_khôi_phục_cả_ShowWelcome()
    {
        using var dir = new TempDir();
        var data = dir.File("data");
        var store = LibraryStore.Open(data, AppVariant.Student);
        SampleExams.InstallIfNeeded(store, Repo.Samples, data);
        var vm = new LibraryViewModel(store);
        vm.Load();
        await vm.RefreshAllAsync();
        Assert.True(vm.ShowWelcome);

        // Xoá tất cả đề mẫu -> ShowWelcome tắt; Hoàn tác -> ShowWelcome bật lại và thẻ giữ Ready.
        var samples = vm.All.ToList();
        foreach (var s in samples) vm.Remove(s);
        Assert.False(vm.ShowWelcome);
        var restored = vm.UndoRemove()!;
        Assert.True(vm.ShowWelcome);
        Assert.Equal(EntryStatusKind.Ready, restored.Status.Kind);

        // Thêm lại cùng file nhưng file đã bị hỏng: thẻ phải chuyển Corrupt.
        var path = Copy(dir, "kien-thuc-chung");
        await vm.AddFilesAsync([path]);
        var added = vm.Find(store.Entries().Single(e => LibraryStore.SamePath(e.Path, path)).ExamId)!;
        Assert.True(added.CanStart);
        File.WriteAllText(path, "không phải zip");
        var report = await vm.AddFilesAsync([path]);
        Assert.Single(report.Rejected);
        Assert.Equal(EntryStatusKind.Corrupt, added.Status.Kind);
        Assert.False(added.CanStart);
    }
}

public class PreExamViewModelTests
{
    private static readonly Exam ExamWithSections = Simple(6, sections: 3, timeLimitMinutes: 45);

    [Fact]
    public void Mặc_định_tất_cả_câu_tóm_tắt_và_lý_do_khoá_Bắt_đầu()
    {
        var vm = new PreExamViewModel(ExamWithSections, SessionMode.Exam, "  Nguyễn Văn A ");
        Assert.Equal(6, vm.QuestionCount);
        Assert.Equal(45, vm.TimeLimitMinutes);
        Assert.True(vm.CanStart);
        vm.CandidateName = "   ";
        Assert.Equal(StartBlocker.NameEmpty, vm.Blocker);
        vm.CandidateName = "B";
        vm.Selection = SelectionKind.Sections;
        vm.SelectAllSections(false);
        Assert.Equal(StartBlocker.NoSectionsSelected, vm.Blocker);
        vm.Sections[1].IsSelected = true;
        Assert.Equal(2, vm.QuestionCount);
        vm.Selection = SelectionKind.Random;
        vm.RandomCount = 7;
        Assert.Equal(StartBlocker.RandomCountOutOfRange, vm.Blocker);
        vm.RandomCount = 3;
        vm.TimeLimitMinutes = 601;
        Assert.Equal(StartBlocker.TimeLimitOutOfRange, vm.Blocker);
        vm.Mode = SessionMode.Practice;
        Assert.True(vm.CanStart);
    }

    [Fact]
    public void Đề_hideAnswers_khoá_Luyện_tập_yêu_cầu_mang_lựa_chọn_seed_tên_đã_bỏ_khoảng_trắng()
    {
        var hidden = new PreExamViewModel(ExamWithSections with { HideAnswers = true }, SessionMode.Practice, "A");
        Assert.Equal(SessionMode.Exam, hidden.Mode);
        hidden.Mode = SessionMode.Practice;
        Assert.Equal(SessionMode.Exam, hidden.Mode);

        var vm = new PreExamViewModel(ExamWithSections, SessionMode.Practice, " Lan ");
        vm.Selection = SelectionKind.Sections;
        vm.Sections[0].IsSelected = false;
        vm.ShuffleOptions = true;
        var request = vm.BuildRequest(42);
        Assert.Equal("Lan", request.CandidateName);
        Assert.Null(request.TimeLimitMinutes);
        Assert.Equal(42UL, request.Options.Seed);
        Assert.True(request.Options.ShuffleOptions);
        var sections = Assert.IsType<QuestionSelection.Sections>(request.Options.Selection);
        Assert.Equal(2, sections.Ids.Count);
        Assert.NotEqual(vm.BuildRequest().Options.Seed, vm.BuildRequest().Options.Seed);
    }

    [Fact]
    public void Làm_lại_mở_đúng_lựa_chọn_Luyện_lại_câu_sai_chỉ_đổi_được_tên()
    {
        var retake = new SessionRequest(SessionMode.Exam, new CompositionOptions(new QuestionSelection.Random(4), true, false, 1), 30, "A");
        var vm = new PreExamViewModel(ExamWithSections, SessionMode.Practice, "A", retake);
        Assert.Equal((SessionMode.Exam, SelectionKind.Random, 4, true, 30), (vm.Mode, vm.Selection, vm.RandomCount, vm.ShuffleQuestions, vm.TimeLimitMinutes));
        var ids = ExamWithSections.AllQuestions.Take(2).Select(q => q.Id).ToList();
        var practice = new PreExamViewModel(ExamWithSections, SessionMode.Exam, "A", practiceIncorrect: ids);
        Assert.Equal(SessionMode.Practice, practice.Mode);
        practice.Mode = SessionMode.Exam;
        practice.ShuffleQuestions = true;
        Assert.Equal(SessionMode.Practice, practice.Mode);
        var request = practice.BuildRequest(1);
        Assert.Equal(ids, Assert.IsType<QuestionSelection.Questions>(request.Options.Selection).Ids);
        Assert.False(request.Options.ShuffleQuestions);
        Assert.Equal(2, practice.QuestionCount);
    }

    [Fact]
    public void Làm_lại_câu_sai_lọc_câu_đã_xoá_khoá_khi_còn_0_câu_và_hideAnswers_đổi_sang_Thi_khi_Làm_lại()
    {
        var missingId = Guid.NewGuid();
        var existingId = ExamWithSections.AllQuestions.First().Id;
        var retakeQuestions = new SessionRequest(SessionMode.Practice, new CompositionOptions(new QuestionSelection.Questions([existingId, missingId, existingId]), true, true, 1), null, "A");
        var vm = new PreExamViewModel(ExamWithSections, SessionMode.Exam, "A", retakeQuestions);
        Assert.True(vm.IsFixedSelection);
        Assert.Equal(SessionMode.Practice, vm.Mode);
        Assert.Equal(1, vm.QuestionCount);
        Assert.True(vm.CanStart);
        var req = vm.BuildRequest(9);
        Assert.Equal([existingId], Assert.IsType<QuestionSelection.Questions>(req.Options.Selection).Ids);
        Assert.False(req.Options.ShuffleQuestions);
        Assert.False(req.Options.ShuffleOptions);

        // Khi không còn câu nào trong đề: khoá bằng NoQuestionsToPractice, không cho BuildRequest.
        var emptyRetake = new SessionRequest(SessionMode.Practice, new CompositionOptions(new QuestionSelection.Questions([missingId]), false, false, 1), null, "A");
        var blocked = new PreExamViewModel(ExamWithSections, SessionMode.Practice, "A", emptyRetake);
        Assert.Equal(0, blocked.QuestionCount);
        Assert.Equal(StartBlocker.NoQuestionsToPractice, blocked.Blocker);
        Assert.False(blocked.CanStart);

        var emptyPractice = new PreExamViewModel(ExamWithSections, SessionMode.Practice, "A", practiceIncorrect: []);
        Assert.Equal(StartBlocker.NoQuestionsToPractice, emptyPractice.Blocker);

        // Đề chuyển sang hideAnswers = true sau lần trước Luyện tập: Làm lại tự đổi sang Thi.
        var retakePractice = new SessionRequest(SessionMode.Practice, new CompositionOptions(QuestionSelection.All.Instance, false, false, 1), null, "A");
        var hiddenRetake = new PreExamViewModel(ExamWithSections with { HideAnswers = true }, SessionMode.Practice, "A", retakePractice);
        Assert.Equal(SessionMode.Exam, hiddenRetake.Mode);
        Assert.True(hiddenRetake.CanStart);

        // Đề ẩn đáp án nhưng Luyện lại câu sai vẫn bị khoá PracticeLocked.
        var hiddenIncorrect = new PreExamViewModel(ExamWithSections with { HideAnswers = true }, SessionMode.Exam, "A", practiceIncorrect: [existingId]);
        Assert.Equal(StartBlocker.PracticeLocked, hiddenIncorrect.Blocker);
    }
}

public class AttemptViewModelTests
{
    private static readonly Exam TheExam = Build.Exam(
        [Section(1, Question(1, correct: "B"), Question(2, QuestionType.Multiple, correct: "AC")), Section(2, Question(3, correct: "A", optionCount: 3))],
        timeLimitMinutes: 10);

    private static AttemptViewModel Start(SessionMode mode, FakeClock clock, LibraryStore? store = null, bool shuffleOptions = false) =>
        AttemptViewModel.Start(TheExam, new SessionRequest(mode, new CompositionOptions(QuestionSelection.All.Instance, false, shuffleOptions, 3), mode == SessionMode.Exam ? 10 : null, "A"), clock, store);

    [Fact]
    public void Phím_A_Z_theo_vị_trí_hiển_thị_nhãn_theo_vị_trí_vượt_số_lựa_chọn_thì_bỏ_qua()
    {
        var vm = Start(SessionMode.Exam, new FakeClock(), shuffleOptions: true);
        var options = vm.Options;
        Assert.Equal(["A", "B", "C", "D"], options.Select(o => o.Label).ToList());
        vm.SelectPosition(2);
        Assert.True(vm.Options[2].IsSelected);
        Assert.Equal([options[2].OptionId], vm.Session.Answers[vm.CurrentQuestion.Id]);
        vm.SelectPosition(9);
        Assert.Equal(1, vm.AnsweredCount);
        vm.Next();
        Assert.True(vm.IsMultiple);
        Assert.Equal(2, vm.RequiredCount);
    }

    [Fact]
    public void Kiểm_tra_đáp_án_đánh_Đúng_Sai_trên_lựa_chọn_chỉ_ở_Luyện_tập()
    {
        var vm = Start(SessionMode.Practice, new FakeClock());
        Assert.False(vm.CanCheckAnswer);
        vm.SelectPosition(0);
        Assert.True(vm.CanCheckAnswer);
        vm.CheckAnswer();
        Assert.Equal(QuestionOutcome.Incorrect, vm.CurrentCheck!.Outcome);
        Assert.Equal(OptionMark.Incorrect, vm.Options[0].Mark);
        Assert.Equal(OptionMark.Correct, vm.Options[1].Mark);
        Assert.False(vm.CanCheckAnswer);
        vm.SelectPosition(1);
        Assert.False(vm.Options[1].IsSelected);
        var exam = Start(SessionMode.Exam, new FakeClock());
        exam.SelectPosition(1);
        Assert.False(exam.CanCheckAnswer);
    }

    [Fact]
    public void Đồng_hồ_ba_mức_cảnh_báo_hết_giờ_chuyển_ngay_sang_Rà_soát_khoá()
    {
        var clock = new FakeClock();
        var vm = Start(SessionMode.Exam, clock);
        Assert.Equal("10:00", vm.ClockText);
        Assert.Equal(ClockLevel.Normal, vm.ClockLevel);
        clock.Advance(5 * 60 + 1);
        Assert.Equal([new AttemptNotice.MinutesLeft(5)], vm.Tick());
        Assert.Equal(ClockLevel.Low, vm.ClockLevel);
        clock.Advance(4 * 60);
        Assert.Equal([new AttemptNotice.MinutesLeft(1)], vm.Tick());
        Assert.Equal(ClockLevel.Critical, vm.ClockLevel);
        clock.Advance(100);
        Assert.IsType<AttemptNotice.TimeUp>(Assert.Single(vm.Tick()));
        Assert.True(vm.IsReviewLocked);
        Assert.IsType<SessionPhase.Reviewing>(vm.Phase);
        vm.ReturnToAttempt(0);
        Assert.True(vm.IsReviewLocked);
        var practice = Start(SessionMode.Practice, clock);
        clock.Advance(65);
        Assert.Equal("01:05", practice.ClockText);
    }

    [Fact]
    public void Rà_soát_đếm_đã_làm_chưa_làm_đánh_dấu_bảng_câu_hỏi_nộp_cần_xác_nhận_khi_còn_câu_chưa_làm()
    {
        var vm = Start(SessionMode.Exam, new FakeClock());
        vm.SelectPosition(1);
        vm.Next();
        vm.ToggleFlag();
        vm.OpenReview();
        Assert.Equal((1, 2, 1), (vm.AnsweredCount, vm.UnansweredCount, vm.FlaggedCount));
        Assert.Equal([1, 2], vm.UnansweredIndices);
        Assert.Equal([1], vm.FlaggedIndices);
        Assert.True(vm.SubmitNeedsConfirmation);
        var cells = vm.Cells;
        Assert.True(cells[0].IsAnswered);
        Assert.True(cells[1].IsFlagged && cells[1].IsCurrent);
        vm.ReturnToAttempt(2);
        Assert.Equal(2, vm.CurrentIndex);
        Assert.Equal("Phần 2", vm.CurrentSectionTitle);
    }

    [Fact]
    public void Nộp_lưu_lần_thi_vào_Lịch_sử_payload_đọc_lại_được_Kết_quả_và_Xem_lại()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var clock = new FakeClock();
        var vm = Start(SessionMode.Practice, clock, store);
        vm.SelectPosition(1);
        vm.Next();
        vm.SelectPosition(0);
        vm.ToggleFlag();
        clock.Advance(42);
        vm.OpenReview();
        var submitted = vm.Submit()!;
        Assert.Null(submitted.SaveError);
        Assert.True(vm.IsSubmitted);
        Assert.False(vm.HasUnsubmittedWork);
        var saved = Assert.Single(store.Attempts());
        Assert.Equal(submitted.Record, saved);
        Assert.Equal(333, saved.Score1000);
        Assert.Equal(42, saved.ElapsedSeconds, 3);
        Assert.Equal(submitted.Payload.Encode(), AttemptPayload.Decode(saved.Payload).Encode());

        var results = new ResultsViewModel(saved, ResultsViewModel.TryDecode(saved), null);
        Assert.False(results.Passed);
        Assert.Null(results.PercentChange);
        Assert.Equal(2, results.Sections.Count);
        Assert.Equal(SessionMode.Practice, results.RetakeRequest!.Mode);

        var review = new ReviewViewModel(results.Payload!, TheExam);
        Assert.Equal(3, review.Count(ReviewFilter.All));
        review.Filter = ReviewFilter.Incorrect;
        Assert.Equal([1], review.Rows.Select(r => r.Index).ToList());
        Assert.Equal(1, review.SelectedIndex);
        review.Filter = ReviewFilter.All;
        review.SelectedIndex = 0;
        Assert.True(review.CanGoNext);
        Assert.False(review.CanGoPrevious);
        review.GoNext();
        Assert.Equal(1, review.SelectedIndex);
        Assert.Equal(2, review.PracticeIncorrectIds.Count);
    }
}

public class ResultsViewModelTests
{
    private static AttemptRecord Record(int percent, string mode, int minutes, Guid? exam = null) =>
        new(Guid.NewGuid(), exam ?? Id(1), "Đề", "A", mode, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMinutes(minutes), 60, percent * 10, percent, percent >= 70, 10, percent / 10, "{}");

    [Fact]
    public void So_với_lần_trước_cùng_đề_cùng_chế_độ_nộp_trước_lần_này()
    {
        var current = Record(80, "exam", 10);
        var history = new[] { Record(60, "exam", 5), Record(90, "practice", 8), Record(70, "exam", 7), current, Record(10, "exam", 20) };
        var previous = ResultsViewModel.PreviousSameMode(history, current)!;
        Assert.Equal(70, previous.Percent);
        Assert.Equal(10, new ResultsViewModel(current, null, previous).PercentChange);
        Assert.Null(ResultsViewModel.PreviousSameMode([current], current));
        Assert.Null(ResultsViewModel.TryDecode(current));
    }

    [Fact]
    public void So_với_lần_trước_bỏ_qua_đề_khác_và_phân_biệt_bằng_StartedAt_và_Id_khi_cùng_thời_điểm_nộp()
    {
        var examA = Id(1);
        var examB = Id(2);
        var t = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);
        var otherExam = new AttemptRecord(Guid.NewGuid(), examB, "Đề B", "A", "exam", t.AddMinutes(-2), t.AddMinutes(-1), 60, 990, 99, true, 10, 10, "{}");
        var id1 = Guid.Parse("00000000-0000-4000-8000-000000000001");
        var id2 = Guid.Parse("00000000-0000-4000-8000-000000000002");
        var olderSameSubmit = new AttemptRecord(id2, examA, "Đề A", "A", "exam", t.AddMinutes(-5), t, 300, 600, 60, false, 10, 6, "{}");
        var newerSameSubmit = new AttemptRecord(id1, examA, "Đề A", "A", "exam", t.AddMinutes(-5), t, 300, 800, 80, true, 10, 8, "{}");
        var earlierStart = new AttemptRecord(Guid.NewGuid(), examA, "Đề A", "A", "exam", t.AddMinutes(-10), t, 600, 500, 50, false, 10, 5, "{}");

        Assert.Equal(olderSameSubmit.Id, ResultsViewModel.PreviousSameMode([otherExam, olderSameSubmit, newerSameSubmit, earlierStart], newerSameSubmit)!.Id);
        Assert.Equal(earlierStart.Id, ResultsViewModel.PreviousSameMode([otherExam, olderSameSubmit, newerSameSubmit, earlierStart], olderSameSubmit)!.Id);
        Assert.Null(ResultsViewModel.PreviousSameMode([otherExam, newerSameSubmit], newerSameSubmit));
    }

    [Fact]
    public void TryDecode_trả_null_khi_payload_lệch_tóm_tắt_lần_thi()
    {
        var exam = Simple(3);
        var attempt = AttemptViewModel.Start(exam, new SessionRequest(SessionMode.Practice, new CompositionOptions(QuestionSelection.All.Instance, false, false, 1), null, "A"), new FakeClock(), null);
        attempt.OpenReview();
        var record = attempt.Submit()!.Record;
        Assert.NotNull(ResultsViewModel.TryDecode(record));
        Assert.Null(ResultsViewModel.TryDecode(record with { ExamId = Guid.NewGuid() }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Mode = "exam" }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Score1000 = record.Score1000 + 1 }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Percent = record.Percent + 1 }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Passed = !record.Passed }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Correct = record.Correct + 1 }));
        Assert.Null(ResultsViewModel.TryDecode(record with { Total = record.Total + 1 }));
    }

    [Fact]
    public void Phần_yếu_nhất_theo_phần_trăm_hiển_thị_bằng_nhau_thì_phần_đứng_trước_phần_0_trên_0_không_tính()
    {
        var exam = Simple(3);
        var attempt = AttemptViewModel.Start(exam, new SessionRequest(SessionMode.Practice, new CompositionOptions(QuestionSelection.All.Instance, false, false, 1), null, "A"), new FakeClock(), null);
        attempt.OpenReview();
        var payload = attempt.Submit()!.Payload;
        var sections = new List<SectionScore>
        {
            new(Id(1), "A", 3, 1),
            new(Id(2), "B", 0, 0),
            new(Id(3), "C", 100, 33),
        };
        var p = payload with { Result = payload.Result with { Sections = sections } };
        var vm = new ResultsViewModel(Record(40, "practice", 1), p, null);
        Assert.Equal([true, false, false], vm.Sections.Select(s => s.IsWeakest).ToList());
        Assert.True(vm.Sections[1].IsEmpty);
        var single = payload with { Result = payload.Result with { Sections = [new(Id(1), "A", 3, 1), new(Id(2), "B", 0, 0)] } };
        Assert.DoesNotContain(new ResultsViewModel(Record(40, "practice", 1), single, null).Sections, s => s.IsWeakest);
    }
}
