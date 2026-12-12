using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;

namespace ExamSuite.Data;

/// <summary>
/// File kho SQLite của Thư viện (<c>Library.db</c> trong thư mục dữ liệu của bản app). Schema có phiên bản qua
/// <c>PRAGMA user_version</c>; v1 là <c>Schema/v1.sql</c>. Kho không mở được thì không crash: đổi tên thành
/// <c>Library.db.broken-&lt;thời điểm&gt;</c>, tạo kho mới và báo (library.md, Lưu trữ).
/// </summary>
public sealed class LibraryDatabase
{
    public const int CurrentVersion = 1;
    public const string FileName = "Library.db";

    private readonly string _connectionString;

    private LibraryDatabase(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
    }

    public string Path { get; }

    /// <summary>Tên file kho cũ đã đổi khi không mở được (để giao diện báo); null nếu mở bình thường.</summary>
    public string? RecoveredFrom { get; private set; }

    public static string SchemaSql(int version)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"ExamSuite.Data.Schema.v{version.ToString(CultureInfo.InvariantCulture)}.sql")
            ?? throw new InvalidOperationException($"thiếu Schema/v{version}.sql"); // l10n-ignore
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static LibraryDatabase Open(string directory, DateTimeOffset? now = null)
    {
        Directory.CreateDirectory(directory);
        var db = new LibraryDatabase(System.IO.Path.Combine(directory, FileName));
        try
        {
            db.Migrate();
        }
        catch (Exception e) when (e is SqliteException or InvalidDataException)
        {
            SqliteConnection.ClearAllPools();
            var stamp = (now ?? DateTimeOffset.UtcNow).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var broken = db.Path + ".broken-" + stamp;
            if (File.Exists(db.Path)) File.Move(db.Path, broken, overwrite: true);
            foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            {
                if (File.Exists(db.Path + suffix)) File.Move(db.Path + suffix, broken + suffix, overwrite: true);
            }
            db = new LibraryDatabase(db.Path) { RecoveredFrom = broken };
            db.Migrate();
        }
        return db;
    }

    public SqliteConnection Connect()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Migrate()
    {
        using var connection = Connect();
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA integrity_check;";
            if (check.ExecuteScalar() as string != "ok") throw new InvalidDataException("integrity_check"); // l10n-ignore
        }
        var version = UserVersion(connection);
        if (version < 0 || version > CurrentVersion) throw new InvalidDataException($"kho v{version} không hợp lệ (app hiểu tới v{CurrentVersion})"); // l10n-ignore
        if (version == 0)
        {
            using var tx = connection.BeginTransaction();
            using (var create = connection.CreateCommand())
            {
                create.Transaction = tx;
                create.CommandText = SchemaSql(1) + "\nPRAGMA user_version = 1;";
                create.ExecuteNonQuery();
            }
            tx.Commit();
        }
        // Khi có v2: if (version == 1) { áp Schema/v2.sql (bước chuyển) trong một transaction, kèm test mở kho v1 }.
        using (var wal = connection.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL;";
            wal.ExecuteNonQuery();
        }
    }

    internal static long UserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return (long)(command.ExecuteScalar() ?? 0L);
    }
}
