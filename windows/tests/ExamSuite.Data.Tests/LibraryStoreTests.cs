using System.Security.Cryptography;
using System.Text;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Tests;
using ExamSuite.Data;
using Microsoft.Data.Sqlite;

namespace ExamSuite.Data.Tests;

/// <summary>Thư mục tạm riêng cho mỗi test: kho, file đề tham chiếu tại chỗ.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("examsuite-data-").FullName;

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

public class LibraryDatabaseTests
{
    /// <summary>Đổi schema v1 phải thêm v2 kèm bước chuyển đổi, không sửa v1 (library.md, Lưu trữ).</summary>
    [Fact]
    public void Dấu_vân_tay_schema_v1_không_đổi_ngầm()
    {
        var sql = LibraryDatabase.SchemaSql(1).Replace("\r\n", "\n", StringComparison.Ordinal);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)));
        Assert.Equal(KnownV1Hash, hash);
    }

    // Ghi lại khi tạo v1 (2026-12-12). Đỏ thì không sửa số này: thêm schema v2 và bước chuyển đổi.
    private const string KnownV1Hash = "cc7f55f896cea89ad85c81b75caf87b5e6935cb8982ebe916fbb4b038519435a";

    [Fact]
    public void Kho_v1_dựng_từ_file_schema_mở_được_bằng_code_hiện_tại_dữ_liệu_còn_nguyên()
    {
        using var dir = new TempDir();
        using (var c = new SqliteConnection($"Data Source={dir.File(LibraryDatabase.FileName)};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = LibraryDatabase.SchemaSql(1) + """
                PRAGMA user_version = 1;
                INSERT INTO settings (key, value) VALUES ('samples.installed', '1');
                INSERT INTO attempts VALUES ('00000000-0000-4000-8000-000000000001', '00000000-0000-4000-8000-000000000002', 'Đề',
                    'A', 'exam', '2026-12-12T08:00:00.0000000+00:00', '2026-12-12T08:10:00.0000000+00:00', 600, 800, 80, 1, 5, 4, '{}');
                """;
            cmd.ExecuteNonQuery();
        }
        var store = LibraryStore.Open(dir.Path, AppVariant.Student);
        Assert.Null(store.RecoveredFrom);
        Assert.Equal("1", store.Setting(SettingKeys.SamplesInstalled));
        Assert.Equal(800, Assert.Single(store.Attempts()).Score1000);
    }

    [Fact]
    public void Kho_hỏng_đổi_tên_broken_tạo_kho_mới_không_crash()
    {
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File(LibraryDatabase.FileName), "không phải SQLite");
        var store = LibraryStore.Open(dir.Path, AppVariant.Student);
        Assert.NotNull(store.RecoveredFrom);
        Assert.StartsWith(LibraryDatabase.FileName + ".broken-", System.IO.Path.GetFileName(store.RecoveredFrom), StringComparison.Ordinal);
        Assert.True(System.IO.File.Exists(store.RecoveredFrom));
        Assert.Empty(store.Entries());
    }
}

public class LibraryStoreTests
{
    private static string CopyFixture(TempDir dir, string name, string? target = null)
    {
        var path = dir.File(target ?? name);
        System.IO.File.Copy(name.EndsWith(".oef", StringComparison.Ordinal)
            ? System.IO.Path.Combine(Repo.Fixtures, "oef", name)
            : Zip.Pack(Repo.ExamDir(System.IO.Path.GetFileNameWithoutExtension(name))), path, overwrite: true);
        return path;
    }

    [Fact]
    public void Thêm_đề_exam_và_oef_tham_chiếu_tại_chỗ_thông_tin_thẻ_lưu_trong_kho()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var exam = CopyFixture(dir, "kien-thuc-chung.exam");
        var oef = CopyFixture(dir, "co-ban.oef");
        var a = Assert.IsType<AddOutcome.Added>(store.Add(exam));
        var b = Assert.IsType<AddOutcome.Added>(store.Add(oef));
        Assert.True(a.Status.IsReady);
        Assert.True(b.Status.IsReady);
        Assert.Equal(5, a.Entry.Summary.QuestionCount);
        Assert.True(b.Entry.IsOef);
        Assert.Equal(System.IO.Path.GetFullPath(exam), a.Entry.Path);
        var reopened = LibraryStore.Open(dir.File("data"), AppVariant.Student).Entries();
        Assert.Equal(2, reopened.Count);
        Assert.Contains(reopened, e => e == a.Entry);
    }

    [Fact]
    public void Trùng_id_cùng_file_là_đã_có_khác_file_hỏi_Dùng_file_mới()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var first = CopyFixture(dir, "kien-thuc-chung.exam");
        var second = CopyFixture(dir, "kien-thuc-chung.exam", "ban-sao.exam");
        store.Add(first);
        Assert.IsType<AddOutcome.AlreadyInLibrary>(store.Add(first));
        var conflict = Assert.IsType<AddOutcome.SameExamDifferentFile>(store.Add(second));
        Assert.Single(store.Entries());
        var used = store.UseNewFile(conflict);
        Assert.Equal(System.IO.Path.GetFullPath(second), used.Path);
        Assert.Equal(conflict.Existing.AddedAt, used.AddedAt);
        Assert.Equal(used.Path, Assert.Single(store.Entries()).Path);
    }

    [Fact]
    public void Bản_Học_viên_không_thêm_file_không_Sẵn_sàng_bản_Admin_thêm_đề_có_lỗi()
    {
        using var dir = new TempDir();
        var invalid = dir.File("loi.exam");
        System.IO.File.Copy(Zip.ManifestOnly(System.IO.File.ReadAllBytes(System.IO.Path.Combine(Repo.Fixtures, "invalid", "one-option.json"))), invalid);
        var student = LibraryStore.Open(dir.File("hv"), AppVariant.Student);
        var rejected = Assert.IsType<AddOutcome.Rejected>(student.Add(invalid));
        Assert.Equal(VerdictKind.FailsStrict, rejected.Verdict);
        Assert.IsType<ExamFileError.ValidationFailed>(rejected.Problem.Error);
        var admin = LibraryStore.Open(dir.File("admin"), AppVariant.Admin);
        var added = Assert.IsType<AddOutcome.Added>(admin.Add(invalid));
        Assert.Equal(EntryStatusKind.ReadableWithIssues, added.Status.Kind);
        var text = dir.File("ghi-chu.txt");
        System.IO.File.WriteAllText(text, "x");
        Assert.Equal(FileProblemKind.NotExamFile, Assert.IsType<AddOutcome.Rejected>(student.Add(text)).Problem.Kind);
        var broken = dir.File("hong.exam");
        System.IO.File.WriteAllText(broken, "không phải zip");
        Assert.Equal(VerdictKind.Corrupt, Assert.IsType<AddOutcome.Rejected>(student.Add(broken)).Verdict);
    }

    [Fact]
    public void Làm_mới_mất_file_thành_Không_tìm_thấy_file_đổi_nội_dung_thì_đọc_lại_vị_trí_cũ_chứa_đề_khác_cũng_là_mất()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var path = CopyFixture(dir, "kien-thuc-chung.exam");
        var entry = ((AddOutcome.Added)store.Add(path)).Entry;
        var (same, ready) = store.Refresh(entry, EntryStatus.Ready);
        Assert.Equal(entry, same);
        Assert.True(ready.IsReady);

        System.IO.File.Delete(path);
        Assert.Equal(EntryStatusKind.Missing, store.Refresh(entry, ready).Status.Kind);

        System.IO.File.Copy(Zip.ManifestOnly(System.IO.File.ReadAllBytes(System.IO.Path.Combine(Repo.ExamDir("kien-thuc-chung"), "exam.json"))), path);
        var (_, invalid) = store.Refresh(entry, EntryStatus.Missing);
        Assert.Equal(EntryStatusKind.Invalid, invalid.Kind);
        Assert.IsType<ExamFileError.MissingMedia>(invalid.Problem!.Error);

        System.IO.File.Copy(Zip.Pack(Repo.ExamDir("toi-thieu")), path, overwrite: true);
        Assert.Equal(EntryStatusKind.Missing, store.Refresh(entry, invalid).Status.Kind);
    }

    [Fact]
    public void Tìm_file_phải_cùng_id_đề()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var path = CopyFixture(dir, "kien-thuc-chung.exam");
        var entry = ((AddOutcome.Added)store.Add(path)).Entry;
        var moved = dir.File("đã dời.exam");
        System.IO.File.Move(path, moved);
        var other = CopyFixture(dir, "toi-thieu.exam");
        Assert.IsType<RelocateOutcome.DifferentExam>(store.Relocate(entry.ExamId, other));
        var relocated = Assert.IsType<RelocateOutcome.Relocated>(store.Relocate(entry.ExamId, moved));
        Assert.Equal(System.IO.Path.GetFullPath(moved), relocated.Entry.Path);
        Assert.True(relocated.Status.IsReady);
    }

    [Fact]
    public void Xoá_khỏi_thư_viện_không_xoá_file_không_xoá_lịch_sử_có_Hoàn_tác()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var path = CopyFixture(dir, "kien-thuc-chung.exam");
        var entry = ((AddOutcome.Added)store.Add(path)).Entry;
        store.SaveAttempt(new AttemptRecord(Guid.NewGuid(), entry.ExamId, "Đề", "A", "exam", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 60, 800, 80, true, 5, 4, "{}"));
        var removed = store.Remove(entry.ExamId)!;
        Assert.Empty(store.Entries());
        Assert.True(System.IO.File.Exists(path));
        Assert.Single(store.Attempts(entry.ExamId));
        Assert.True(store.Restore(removed));
        Assert.Equal(entry, Assert.Single(store.Entries()));
        Assert.False(store.Restore(removed));
    }

    [Fact]
    public void Lần_thi_mới_nhất_trước_lọc_theo_đề_lần_gần_nhất_mỗi_đề()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        var exam = Guid.NewGuid();
        var t = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);
        AttemptRecord Make(Guid examId, int minutes, int score) =>
            new(Guid.NewGuid(), examId, "Đề", "A", "practice", t, t.AddMinutes(minutes), 60, score, score / 10, score >= 700, 5, 4, "{}");
        store.SaveAttempt(Make(exam, 1, 500));
        store.SaveAttempt(Make(exam, 3, 900));
        store.SaveAttempt(Make(Guid.NewGuid(), 2, 700));
        Assert.Equal([900, 700, 500], store.Attempts().Select(a => a.Score1000).ToList());
        Assert.Equal([900, 500], store.Attempts(exam).Select(a => a.Score1000).ToList());
        Assert.Equal(900, store.LatestAttempts()[exam].Score1000);
        var one = store.Attempts()[0];
        Assert.Equal(one, store.Attempt(one.Id));
    }

    [Fact]
    public void Cài_đặt_nhỏ_ghi_đọc_xoá()
    {
        using var dir = new TempDir();
        var store = LibraryStore.Open(dir.File("data"), AppVariant.Student);
        Assert.Null(store.Setting(SettingKeys.LibrarySort));
        store.SetSetting(SettingKeys.LibrarySort, "name");
        store.SetSetting(SettingKeys.LibrarySort, "recent");
        Assert.Equal("recent", store.Setting(SettingKeys.LibrarySort));
        store.SetSetting(SettingKeys.LibrarySort, null);
        Assert.Null(store.Setting(SettingKeys.LibrarySort));
    }

    [Fact]
    public void Đề_mẫu_đóng_gói_vào_Samples_đọc_nghiêm_được_chỉ_cài_một_lần_xoá_thì_không_tự_tạo_lại()
    {
        using var dir = new TempDir();
        var data = dir.File("data");
        var store = LibraryStore.Open(data, AppVariant.Student);
        var results = SampleExams.InstallIfNeeded(store, Repo.Samples, data);
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.IsType<AddOutcome.Added>(r.Outcome));
        var entries = store.Entries();
        Assert.All(entries, e => Assert.True(e.IsSample));
        Assert.All(entries, e => Assert.StartsWith(AppDataPaths.Samples(data), e.Path, StringComparison.OrdinalIgnoreCase));
        store.Remove(entries[0].ExamId);
        Assert.Empty(SampleExams.InstallIfNeeded(store, Repo.Samples, data));
        Assert.Single(store.Entries());
    }

    [Fact]
    public void Tên_file_đề_mẫu_hợp_lệ_trên_Windows_không_trùng()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("An toàn thông tin cơ bản.exam", SampleExams.UniqueFileName("An toàn thông tin cơ bản", used));
        Assert.Equal("An toàn thông tin cơ bản (2).exam", SampleExams.UniqueFileName("An toàn thông tin cơ bản", used));
        Assert.Equal("a b c.exam", SampleExams.UniqueFileName("a/b:c?.", used));
        Assert.Equal("De mau.exam", SampleExams.UniqueFileName("CON", used));
    }

    [Fact]
    public void Đường_dẫn_thư_mục_dữ_liệu_tách_bản_Debug_và_hai_bản_app()
    {
        Assert.EndsWith("ExamSuite", AppDataPaths.Default(AppVariant.Student, false), StringComparison.Ordinal);
        Assert.EndsWith("ExamSuite-Debug", AppDataPaths.Default(AppVariant.Student, true), StringComparison.Ordinal);
        Assert.EndsWith("ExamSuiteAdmin", AppDataPaths.Default(AppVariant.Admin, false), StringComparison.Ordinal);
    }
}
