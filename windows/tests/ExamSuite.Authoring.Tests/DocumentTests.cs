using ExamSuite.Authoring.Draft;
using ExamSuite.Authoring.Editing;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Tests;
using ExamSuite.Core.Validation;

namespace ExamSuite.Authoring.Tests;

public sealed class DocumentTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("examsuite-authoring-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Temp(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Lưu_rồi_mở_lại_ra_đúng_đề_kể_cả_ảnh()
    {
        var doc = AuthoringDocument.New();
        doc.Perform(d => d.AddQuestion(0));
        doc.Perform(d => d.SetQuestionText(new QuestionPath(0, 0), "Thủ đô của Việt Nam?"));
        doc.Perform(d => d.SetOptionText(new QuestionPath(0, 0), 0, "Hà Nội"));
        doc.Perform(d => d.SetCorrect(new QuestionPath(0, 0), 0, true));
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 5, 6];
        doc.Perform(d => d.SetImage(new QuestionPath(0, 0), png, "png").Inverse);
        var path = Temp("de.exam");
        doc.Save(path);
        Assert.False(doc.IsDirty);
        Assert.Equal(Path.GetFullPath(path), doc.FilePath);

        var reopened = AuthoringDocument.Open(path);
        Assert.Equal(ExamPackageWriter.Manifest(doc.Draft.ForSaving().Exam), ExamPackageWriter.Manifest(reopened.Exam));
        var image = reopened.Exam.Sections[0].Questions[0].Image!;
        Assert.Equal(png, reopened.Draft.Media[image]);
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    public void Mở_dễ_đề_có_lỗi_vẫn_sửa_được()
    {
        var file = Zip.ManifestOnly(File.ReadAllBytes(Path.Combine(Repo.Fixtures, "invalid", "duplicate-question-id.json")));
        Assert.ThrowsAny<ExamFileError>(() => ExamPackageReader.Read(file));
        var doc = AuthoringDocument.Open(file);
        Assert.Contains(doc.Validate(), i => i.Code == IssueCode.DuplicateID);
    }

    [Fact]
    public void Mở_fixture_có_ảnh_giữ_byte_ảnh()
    {
        var file = Zip.Pack(Repo.ExamDir("kien-thuc-chung"));
        var doc = AuthoringDocument.Open(file);
        var media = Assert.Single(doc.Draft.Media);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Repo.ExamDir("kien-thuc-chung"), "media", Path.GetFileName(media.Key))), media.Value);
        doc.Save(Temp("ban-sao.exam"));
        var (_, again) = ExamPackageReader.ReadWithMedia(Temp("ban-sao.exam"), ReadMode.Strict);
        Assert.Equal(media.Value, again[media.Key]);
    }

    [Fact]
    public void Gõ_chữ_gộp_theo_đoạn_gõ_thao_tác_cấu_trúc_đóng_đoạn()
    {
        var doc = AuthoringDocument.New();
        doc.Perform(d => d.SetTitle("A"), "title");
        doc.Perform(d => d.SetTitle("AB"), "title");
        doc.Perform(d => d.SetTitle("ABC"), "title");
        doc.Perform(d => d.AddSection().Inverse);
        doc.Perform(d => d.SetTitle("ABCD"), "title");
        doc.Undo();
        Assert.Equal("ABC", doc.Exam.Title);
        doc.Undo();
        Assert.Single(doc.Exam.Sections);
        doc.Undo();
        Assert.Equal("Đề mới", doc.Exam.Title);
        Assert.False(doc.History.CanUndo);
        doc.Redo();
        Assert.Equal("ABC", doc.Exam.Title);
    }

    [Fact]
    public void Đã_sửa_theo_trạng_thái_lúc_lưu()
    {
        var doc = AuthoringDocument.New();
        Assert.False(doc.IsDirty);
        doc.Perform(d => d.SetTitle("X"), "title");
        Assert.True(doc.IsDirty);
        doc.Save(Temp("a.exam"));
        Assert.False(doc.IsDirty);
        doc.Perform(d => d.SetTitle("XY"), "title"); // đoạn gõ đã đóng khi lưu: bước mới
        Assert.True(doc.IsDirty);
        doc.Undo();
        Assert.False(doc.IsDirty);
        doc.Undo();
        Assert.True(doc.IsDirty);
        doc.Redo();
        Assert.False(doc.IsDirty);
        doc.Redo();
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void Kết_quả_import_chưa_lưu_coi_là_đã_sửa()
    {
        var doc = AuthoringDocument.Unsaved(Build.Exam([Build.Section(1, Build.Question(1))]), new Dictionary<string, byte[]>());
        Assert.True(doc.IsDirty);
        Assert.Null(doc.FilePath);
        Assert.Throws<InvalidOperationException>(() => doc.Save());
    }

    [Fact]
    public void Lưu_lỗi_giữ_nguyên_file_cũ()
    {
        var doc = AuthoringDocument.New();
        var path = Temp("giu.exam");
        doc.Save(path);
        var before = File.ReadAllBytes(path);
        doc.Perform(d => d.SetTitle("Đổi"), "title");
        Assert.ThrowsAny<Exception>(() => doc.Save(Path.Combine(_dir, "khong-co", "x.exam")));
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.True(doc.IsDirty);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void Tên_file_gợi_ý_bỏ_ký_tự_cấm()
    {
        var doc = AuthoringDocument.New();
        doc.Perform(d => d.SetTitle("Toán: lớp 10/11?"));
        Assert.Equal("Toán_ lớp 10_11_.exam", doc.SuggestedFileName());
    }

    [Fact]
    public void Nháp_khôi_phục_chỉ_hiện_khi_không_cửa_sổ_nào_giữ()
    {
        var store = new RecoveryStore(Temp("Recovery"));
        var doc = AuthoringDocument.New();
        doc.Perform(d => d.SetTitle("Nháp"));
        var slot = store.Claim(doc.DocumentId);
        var (exam, media) = doc.Draft.ForSaving();
        slot.Write(exam, media, @"C:\de\goc.exam", DateTimeOffset.Parse("2026-12-12T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Empty(store.FindOrphans()); // cửa sổ còn giữ

        slot.Dispose(); // app tắt đột ngột: khoá nhả, nháp còn
        var orphan = Assert.Single(store.FindOrphans());
        Assert.Equal(doc.DocumentId, orphan.DocumentId);
        Assert.Equal("Nháp", orphan.Title);
        Assert.Equal(@"C:\de\goc.exam", orphan.OriginalPath);

        var (restored, restoredSlot) = store.Restore(orphan);
        Assert.True(restored.IsDirty);
        Assert.Equal("Nháp", restored.Exam.Title);
        Assert.Equal(@"C:\de\goc.exam", restored.FilePath);
        Assert.Equal(doc.DocumentId, restored.DocumentId);
        Assert.Empty(store.FindOrphans());

        restoredSlot.Clear(); // lưu xong, cửa sổ còn mở
        Assert.False(File.Exists(Path.Combine(orphan.Directory, RecoveryStore.DraftFile)));
        Assert.True(Directory.Exists(orphan.Directory));
        restoredSlot.Discard(); // đóng sạch
        Assert.Empty(store.FindOrphans());
        Assert.False(Directory.Exists(orphan.Directory));
    }

    [Fact]
    public void Bỏ_nháp_và_dọn_thư_mục_chưa_có_nháp()
    {
        var store = new RecoveryStore(Temp("Recovery"));
        var a = store.Claim(Guid.NewGuid());
        a.Write(Build.Exam([Build.Section(1, Build.Question(1))]), new Dictionary<string, ReadOnlyMemory<byte>>(), null);
        a.Dispose();
        var empty = store.Claim(Guid.NewGuid());
        empty.Dispose();
        var orphan = Assert.Single(store.FindOrphans());
        Assert.Null(orphan.OriginalPath);
        Assert.False(Directory.Exists(empty.Directory));
        store.Discard(orphan);
        Assert.Empty(store.FindOrphans());
    }
}
