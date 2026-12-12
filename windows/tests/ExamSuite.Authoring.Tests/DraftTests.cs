using ExamSuite.Authoring.Draft;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Tests;
using ExamSuite.Core.Validation;

namespace ExamSuite.Authoring.Tests;

public class DraftTests
{
    private static string Manifest(Exam exam) => ExamPackageWriter.Manifest(exam);

    private static ExamDraft Sample() => new(Build.Exam([
        Build.Section(1, Build.Question(1), Build.Question(2, QuestionType.Multiple, "AC")),
        Build.Section(2, Build.Question(3)),
    ]));

    [Fact]
    public void Đề_mới_theo_mặc_định()
    {
        var draft = ExamDraft.NewExam();
        Assert.Equal("Đề mới", draft.Exam.Title);
        Assert.Equal(70, draft.Exam.PassPercent);
        Assert.Equal(60, draft.Exam.TimeLimitMinutes);
        Assert.False(draft.Exam.HideAnswers);
        var section = Assert.Single(draft.Exam.Sections);
        Assert.Equal("Phần 1", section.Title);
        Assert.Empty(section.Questions);
        Assert.Contains(draft.Validate(), i => i.Code == IssueCode.SectionHasNoQuestions);

        var english = ExamDraft.NewExam(new DefaultContentNames("New Exam", n => $"Section {n}"));
        Assert.Equal("New Exam", english.Exam.Title);
        Assert.Equal("Section 1", english.Exam.Sections[0].Title);
    }

    [Fact]
    public void Câu_mới_bốn_lựa_chọn_trống_chưa_có_đáp_án()
    {
        var q = AuthoringDefaults.BlankQuestion();
        Assert.Equal(QuestionType.Single, q.Type);
        Assert.Equal("ABCD", string.Concat(q.Options.Select(o => o.Id.Letter)));
        Assert.All(q.Options, o => Assert.Equal("", o.Text));
        Assert.Empty(q.Correct);
    }

    [Fact]
    public void Mọi_thay_đổi_có_thay_đổi_ngược_đúng()
    {
        var draft = Sample();
        var original = Manifest(draft.Exam);
        var inverses = new List<ExamEdit>
        {
            draft.SetTitle("Tên mới"),
            draft.SetCode("MA-1"),
            draft.SetHideAnswers(true),
            draft.AddSection().Inverse,
            draft.RenameSection(0, "Đổi tên"),
            draft.AddQuestion(1),
            draft.MoveQuestion(new QuestionPath(0, 0), 1, 0),
            draft.MoveQuestions(1, [0], 3),
            draft.SetQuestionText(new QuestionPath(0, 0), "Nội dung"),
            draft.AddOption(new QuestionPath(0, 0), "E"),
            draft.RemoveOption(new QuestionPath(0, 0), 0),
            draft.MoveOptions(new QuestionPath(0, 0), [2], 0),
            draft.SetCorrect(new QuestionPath(0, 0), 1, true),
            draft.SetQuestionType(new QuestionPath(0, 0), QuestionType.Single),
            draft.DuplicateQuestion(new QuestionPath(1, 0)).Inverse,
            draft.RemoveQuestion(new QuestionPath(1, 1)),
            draft.MoveSections([2], 0),
            draft.AssignNewSectionId(0),
            draft.SetImage(new QuestionPath(1, 0), [1, 2, 3], "PNG").Inverse,
            draft.RemoveSection(2),
        };
        var changed = Manifest(draft.Exam);
        Assert.NotEqual(original, changed);
        var redo = new List<ExamEdit>();
        for (var i = inverses.Count - 1; i >= 0; i--) redo.Add(draft.Apply(inverses[i]));
        Assert.Equal(original, Manifest(draft.Exam));
        for (var i = redo.Count - 1; i >= 0; i--) draft.Apply(redo[i]);
        Assert.Equal(changed, Manifest(draft.Exam));
    }

    [Fact]
    public void Chữ_cái_theo_vị_trí_đáp_án_đúng_đi_theo_nội_dung()
    {
        var draft = Sample();
        var path = new QuestionPath(0, 1); // nhiều đáp án, đúng A và C
        draft.RemoveOption(path, 0);
        var q = draft.QuestionAt(path)!;
        Assert.Equal("ABC", string.Concat(q.Options.Select(o => o.Id.Letter)));
        Assert.Equal("Lựa chọn C", q.Options[1].Text);
        Assert.Equal([Build.Opt('B')], q.Correct);

        draft.MoveOptions(path, [1], 0);
        q = draft.QuestionAt(path)!;
        Assert.Equal("Lựa chọn C", q.Options[0].Text);
        Assert.Equal([Build.Opt('A')], q.Correct);
    }

    [Fact]
    public void Đổi_nhiều_sang_một_đáp_án_giữ_đáp_án_đầu()
    {
        var draft = Sample();
        var path = new QuestionPath(0, 1);
        draft.SetQuestionType(path, QuestionType.Single);
        Assert.Equal([Build.Opt('A')], draft.QuestionAt(path)!.Correct);
    }

    [Fact]
    public void Một_đáp_án_đánh_dấu_như_radio_nhiều_đáp_án_như_ô_đánh_dấu()
    {
        var draft = Sample();
        draft.SetCorrect(new QuestionPath(0, 0), 2, true);
        Assert.Equal([Build.Opt('C')], draft.QuestionAt(new QuestionPath(0, 0))!.Correct);
        draft.SetCorrect(new QuestionPath(0, 1), 1, true);
        Assert.Equal("ABC", string.Concat(draft.QuestionAt(new QuestionPath(0, 1))!.Correct.Select(c => c.Letter)));
    }

    [Fact]
    public void Không_quá_26_lựa_chọn()
    {
        var draft = new ExamDraft(Build.Exam([Build.Section(1, Build.Question(1, optionCount: 26))]));
        var e = Assert.Throws<ExamEditException>(() => draft.AddOption(new QuestionPath(0, 0)));
        Assert.Equal(ExamEditErrorCode.TooManyOptions, e.Code);
    }

    [Fact]
    public void Không_đổi_thì_không_tạo_bước()
    {
        var draft = Sample();
        Assert.True(draft.SetTitle(draft.Exam.Title).IsEmpty);
        Assert.True(draft.SetQuestionText(new QuestionPath(0, 0), draft.Exam.Sections[0].Questions[0].Text).IsEmpty);
        Assert.True(draft.MoveQuestions(0, [0], 0).IsEmpty);
    }

    [Fact]
    public void Chuỗi_rỗng_là_không_có_mã_giải_thích_hướng_dẫn()
    {
        var draft = Sample();
        draft.SetCode("");
        draft.SetInstructions("");
        draft.SetExplanation(new QuestionPath(0, 0), "");
        Assert.Null(draft.Exam.Code);
        Assert.Null(draft.Exam.Instructions);
        Assert.Null(draft.Exam.Sections[0].Questions[0].Explanation);
    }

    [Fact]
    public void Tên_phần_gợi_ý_bỏ_qua_tên_trùng()
    {
        var draft = Sample(); // Phần 1, Phần 2
        draft.RenameSection(1, " phần 3 ");
        Assert.Equal("Phần 4", draft.SuggestedSectionTitle());
    }

    [Fact]
    public void Nhân_bản_id_mới_ngay_sau_câu_gốc()
    {
        var draft = Sample();
        var (id, _) = draft.DuplicateQuestion(new QuestionPath(0, 0));
        var copy = draft.Exam.Sections[0].Questions[1];
        Assert.Equal(id, copy.Id);
        Assert.NotEqual(Build.Id(1), id);
        Assert.Equal(draft.Exam.Sections[0].Questions[0].Text, copy.Text);
    }

    [Fact]
    public void Thứ_tự_kéo_thả()
    {
        Assert.Equal([1, 2, 0, 3], ExamDraft.MoveOrder(4, [0], 3)!);
        Assert.Equal([3, 0, 1, 2], ExamDraft.MoveOrder(4, [3], 0)!);
        Assert.Equal([0, 2, 3, 1], ExamDraft.MoveOrder(4, [1], 4)!);
        Assert.Null(ExamDraft.MoveOrder(4, [4], 0));
        Assert.Throws<ExamEditException>(() => ExamDraft.InversePermutation([0, 0, 1], 3));
    }

    [Fact]
    public void Nhóm_lỗi_giữa_chừng_không_đổi_đề()
    {
        var draft = Sample();
        var before = Manifest(draft.Exam);
        Assert.Throws<ExamEditException>(() => draft.Apply(new ExamEdit.Group([new ExamEdit.SetSectionTitle("X", 0), new ExamEdit.RemoveSection(9)])));
        Assert.Equal(before, Manifest(draft.Exam));
        Assert.Throws<ExamEditException>(() => draft.Batch(d =>
        {
            d.SetTitle("Y");
            d.RemoveSection(9);
        }));
        Assert.Equal(before, Manifest(draft.Exam));
    }

    [Fact]
    public void Ảnh_tên_theo_SHA256_dùng_lại_ảnh_trùng_bỏ_ảnh_thừa_khi_lưu()
    {
        var draft = Sample();
        byte[] png = [137, 80, 78, 71, 1, 2, 3];
        var (path, _) = draft.SetImage(new QuestionPath(0, 0), png, "PNG");
        Assert.Equal(MediaNaming.PathFor(png, "png"), path);
        var (again, inverse) = draft.SetImage(new QuestionPath(0, 0), png, "png");
        Assert.Equal(path, again);
        Assert.True(inverse.IsEmpty);
        var (other, _) = draft.SetImage(new QuestionPath(1, 0), png, "png");
        Assert.Equal(path, other);
        Assert.Single(draft.Media);

        draft.RemoveImage(new QuestionPath(0, 0));
        draft.RemoveImage(new QuestionPath(1, 0));
        Assert.Single(draft.Media); // giữ cho Hoàn tác
        Assert.Empty(draft.ForSaving().Media);
    }

    [Fact]
    public void Ảnh_sai_loại_hoặc_quá_lớn_bị_từ_chối()
    {
        var draft = Sample();
        Assert.Equal(ExamEditErrorCode.UnsupportedImageType, Assert.Throws<ExamEditException>(() => draft.SetImage(new QuestionPath(0, 0), [1], "bmp")).Code);
        var limits = ExamPackageLimits.Default with { MediaEntryBytes = 4 };
        Assert.Equal(ExamEditErrorCode.ImageTooLarge, Assert.Throws<ExamEditException>(() => draft.SetImage(new QuestionPath(0, 0), [1, 2, 3, 4, 5], "png", limits)).Code);
        var total = ExamPackageLimits.Default with { TotalUncompressedBytes = 100 };
        Assert.Equal(ExamEditErrorCode.PackageTooLarge, Assert.Throws<ExamEditException>(() => draft.SetImage(new QuestionPath(0, 0), [1, 2, 3], "png", total)).Code);
        Assert.Null(draft.Exam.Sections[0].Questions[0].Image);
        Assert.Empty(draft.Media);
    }

    [Fact]
    public void Không_ghi_đè_ảnh_đã_có_khác_byte()
    {
        byte[] a = [1, 2, 3];
        var path = MediaNaming.PathFor(a, "png");
        var draft = new ExamDraft(Sample().Exam, new Dictionary<string, byte[]> { [path] = [9, 9] });
        Assert.Equal(ExamEditErrorCode.MediaNameCollision, Assert.Throws<ExamEditException>(() => draft.SetImage(new QuestionPath(0, 0), a, "png")).Code);
    }

    [Fact]
    public void Vị_trí_lỗi_theo_dòng_và_trường()
    {
        var draft = Sample();
        draft.SetOptionText(new QuestionPath(1, 0), 2, "  ");
        var issues = draft.Validate();
        var option = issues.Single(i => i.Code == IssueCode.OptionTextEmpty);
        var target = IssueTarget.Of(option);
        Assert.Equal(new TreeRow.QuestionRow(new QuestionPath(1, 0)), target.Row);
        Assert.Equal(IssueField.Text, target.Field);
        Assert.Equal(2, target.OptionIndex);
        var index = new IssueIndex(issues);
        Assert.Single(index.For(new TreeRow.QuestionRow(new QuestionPath(1, 0))));
        Assert.Equal(IssueSeverity.Error, IssueIndex.WorstSeverity(index.For(new TreeRow.QuestionRow(new QuestionPath(1, 0)))));
        Assert.Empty(index.For(TreeRow.Exam));
    }

    [Fact]
    public void Cấp_id_mới_sửa_id_trùng_theo_vị_trí()
    {
        var exam = Build.Exam([Build.Section(1, Build.Question(1), Build.Question(1))]);
        var draft = new ExamDraft(exam);
        Assert.Contains(draft.Validate(), i => i.Code == IssueCode.DuplicateID);
        draft.AssignNewQuestionId(new QuestionPath(0, 1));
        Assert.DoesNotContain(draft.Validate(), i => i.Code == IssueCode.DuplicateID);
        Assert.Equal(Build.Id(1), draft.Exam.Sections[0].Questions[0].Id);
    }
}
