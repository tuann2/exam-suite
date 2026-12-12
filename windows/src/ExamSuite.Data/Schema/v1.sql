-- Kho Thư viện bản Windows, schema v1 (ADR 0015). Không sửa file này: đổi schema thì thêm v2.sql kèm bước chuyển đổi
-- và test; test LibraryDatabaseTests khoá dấu vân tay của file.
CREATE TABLE entries (
    exam_id TEXT PRIMARY KEY NOT NULL,
    path TEXT NOT NULL,
    is_sample INTEGER NOT NULL DEFAULT 0,
    added_at TEXT NOT NULL,
    file_size INTEGER,
    file_mtime TEXT,
    title TEXT NOT NULL,
    code TEXT,
    question_count INTEGER NOT NULL,
    section_count INTEGER NOT NULL,
    image_count INTEGER NOT NULL,
    time_limit_minutes INTEGER NOT NULL,
    pass_percent INTEGER NOT NULL,
    hide_answers INTEGER NOT NULL,
    format_version INTEGER NOT NULL
);
CREATE TABLE attempts (
    id TEXT PRIMARY KEY NOT NULL,
    exam_id TEXT NOT NULL,
    exam_title TEXT NOT NULL,
    candidate_name TEXT NOT NULL,
    mode TEXT NOT NULL,
    started_at TEXT NOT NULL,
    submitted_at TEXT NOT NULL,
    elapsed_seconds REAL NOT NULL,
    score1000 INTEGER NOT NULL,
    percent INTEGER NOT NULL,
    passed INTEGER NOT NULL,
    total INTEGER NOT NULL,
    correct INTEGER NOT NULL,
    payload TEXT NOT NULL
);
CREATE INDEX attempts_exam ON attempts (exam_id, submitted_at);
CREATE TABLE settings (
    key TEXT PRIMARY KEY NOT NULL,
    value TEXT NOT NULL
);
