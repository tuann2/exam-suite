using System.Text;
using ExamSuite.Core.Model;
using ExamSuite.Core.Packaging;
using ExamSuite.Core.Validation;

namespace ExamSuite.Authoring.Draft;

/// <summary>
/// Tên mặc định app ghi vào <b>nội dung đề</b> ("Đề mới", "Phần N") theo ngôn ngữ giao diện lúc tạo (Nt0 chốt
/// 2026-10-17): tầng giao diện truyền tên đã tra; <see cref="Vietnamese"/> cho test và nơi gọi không có giao diện.
/// </summary>
public sealed record DefaultContentNames(string ExamTitle, Func<int, string> SectionTitle)
{
    public static readonly DefaultContentNames Vietnamese = new("Đề mới", n => "Phần " + n.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

/// <summary>Giá trị mặc định khi tạo mới (authoring.md, phương án 2 và 7).</summary>
public static class AuthoringDefaults
{
    public const long PassPercent = 70;
    public const long TimeLimitMinutes = 60;
    public const int BlankQuestionOptionCount = 4;

    /// <summary>Đề mới: id mới, "Đề mới", 70%, 60 phút, một phần "Phần 1" chưa có câu.</summary>
    public static Exam NewExam(DefaultContentNames? names = null, Guid? id = null, Guid? sectionId = null)
    {
        names ??= DefaultContentNames.Vietnamese;
        return new Exam(Exam.CurrentFormatVersion, id ?? Guid.NewGuid(), names.ExamTitle, null, PassPercent, TimeLimitMinutes, false, null,
            [new ExamSection(sectionId ?? Guid.NewGuid(), names.SectionTitle(1), [])]);
    }

    /// <summary>Câu trống của Thêm câu: một đáp án, bốn lựa chọn trống A–D, chưa có đáp án đúng.</summary>
    public static Question BlankQuestion(Guid? id = null, int optionCount = BlankQuestionOptionCount) =>
        new(id ?? Guid.NewGuid(), QuestionType.Single, "", null,
            Enumerable.Range(0, optionCount).Select(i => new ExamOption(OptionId.At(i)!.Value, "")).ToList(), [], null);
}

/// <summary>Một lựa chọn theo vị trí: nội dung, có đúng không, và mã cũ (chỉ cho lựa chọn thứ 27 trở đi của đề đọc dễ).</summary>
internal readonly record struct OptionEntry(string Text, bool IsCorrect, OptionId OriginalId);

/// <summary>
/// Đề đang soạn (authoring.md): <see cref="Exam"/> + byte ảnh, cùng các thao tác sửa. Không giao diện; mỗi thao tác trả
/// thay đổi ngược để giao diện ghi vào lịch sử Hoàn tác.
/// <list type="bullet">
/// <item>Chữ cái lựa chọn theo vị trí; thao tác trên lựa chọn đặt lại chữ cái, đáp án đúng đi theo nội dung.</item>
/// <item>Không đổi tên hay ghi đè ảnh đã có (dấu vân tay câu băm theo đường dẫn ảnh).</item>
/// <item>Ảnh không còn câu nào dùng vẫn giữ trong <see cref="Media"/> (Hoàn tác không mất ảnh), bị bỏ khi lưu.</item>
/// <item>Không chặn trạng thái sai: <see cref="Validate"/> báo, không chặn lưu (exam-format.md).</item>
/// </list>
/// </summary>
public sealed class ExamDraft
{
    private readonly Dictionary<string, byte[]> _media;
    private List<ExamEdit>? _recorder;

    public ExamDraft(Exam exam, IReadOnlyDictionary<string, byte[]>? media = null)
    {
        Exam = exam;
        _media = media is null ? new(StringComparer.Ordinal) : new(media, StringComparer.Ordinal);
    }

    public Exam Exam { get; private set; }

    /// <summary>Ảnh đang giữ (cả ảnh không còn câu dùng, cho Hoàn tác).</summary>
    public IReadOnlyDictionary<string, byte[]> Media => _media;

    public static ExamDraft NewExam(DefaultContentNames? names = null) => new(AuthoringDefaults.NewExam(names));

    /// <summary>Kiểm đề với ảnh có trong gói (cùng quy tắc với bản Học viên).</summary>
    public IReadOnlyList<ValidationIssue> Validate() => ExamValidator.Validate(Exam, _media.Keys.ToHashSet(StringComparer.Ordinal));

    // ---- Áp thay đổi nguyên thuỷ ----

    /// <summary>Áp <paramref name="edit"/> và trả về thay đổi ngược. Lỗi thì đề không đổi.</summary>
    public ExamEdit Apply(ExamEdit edit)
    {
        var inverse = ApplyPrimitive(edit);
        _recorder?.Add(inverse);
        return inverse;
    }

    /// <summary>Gộp nhiều thao tác thành một bước Hoàn tác. <paramref name="body"/> lỗi thì đề trở về như trước.</summary>
    public ExamEdit Batch(Action<ExamDraft> body)
    {
        var backupExam = Exam;
        var backupMedia = new Dictionary<string, byte[]>(_media, StringComparer.Ordinal);
        var outer = _recorder;
        _recorder = [];
        try
        {
            body(this);
        }
        catch
        {
            Exam = backupExam;
            _media.Clear();
            foreach (var (k, v) in backupMedia) _media[k] = v;
            _recorder = outer;
            throw;
        }
        var recorded = _recorder;
        recorded.Reverse();
        var inverse = new ExamEdit.Group(recorded);
        _recorder = outer;
        _recorder?.Add(inverse);
        return inverse;
    }

    private ExamEdit ApplyPrimitive(ExamEdit edit)
    {
        var sections = Exam.Sections;
        switch (edit)
        {
            case ExamEdit.SetProperties(var p):
            {
                var old = ExamProperties.Of(Exam);
                Exam = Exam with
                {
                    Title = p.Title,
                    Code = p.Code,
                    PassPercent = p.PassPercent,
                    TimeLimitMinutes = p.TimeLimitMinutes,
                    HideAnswers = p.HideAnswers,
                    Instructions = p.Instructions,
                };
                return new ExamEdit.SetProperties(old);
            }
            case ExamEdit.InsertSection(var section, var index):
            {
                if (index < 0 || index > sections.Count) throw new ExamEditException(ExamEditErrorCode.InvalidSectionIndex, value: index);
                SetSections(sections.ToList().Inserted(index, section));
                return new ExamEdit.RemoveSection(index);
            }
            case ExamEdit.RemoveSection(var index):
            {
                CheckSection(index);
                var removed = sections[index];
                var list = sections.ToList();
                list.RemoveAt(index);
                SetSections(list);
                return new ExamEdit.InsertSection(removed, index);
            }
            case ExamEdit.SetSectionTitle(var title, var index):
            {
                CheckSection(index);
                var old = sections[index].Title;
                ReplaceSection(index, sections[index] with { Title = title });
                return new ExamEdit.SetSectionTitle(old, index);
            }
            case ExamEdit.PermuteSections(var order):
            {
                var inverse = InversePermutation(order, sections.Count);
                SetSections(order.Select(i => sections[i]).ToList());
                return new ExamEdit.PermuteSections(inverse);
            }
            case ExamEdit.InsertQuestion(var question, var at):
            {
                CheckSection(at.Section);
                var questions = sections[at.Section].Questions;
                if (at.Question < 0 || at.Question > questions.Count) throw PathError(at);
                ReplaceSection(at.Section, sections[at.Section] with { Questions = questions.ToList().Inserted(at.Question, question) });
                return new ExamEdit.RemoveQuestion(at);
            }
            case ExamEdit.RemoveQuestion(var at):
            {
                CheckQuestion(at);
                var list = sections[at.Section].Questions.ToList();
                var removed = list[at.Question];
                list.RemoveAt(at.Question);
                ReplaceSection(at.Section, sections[at.Section] with { Questions = list });
                return new ExamEdit.InsertQuestion(removed, at);
            }
            case ExamEdit.MoveQuestion(var from, var to):
            {
                CheckQuestion(from);
                CheckSection(to.Section);
                var destinationCount = sections[to.Section].Questions.Count - (from.Section == to.Section ? 1 : 0);
                if (to.Question < 0 || to.Question > destinationCount) throw PathError(to);
                var lists = sections.Select(s => s.Questions.ToList()).ToList();
                var moved = lists[from.Section][from.Question];
                lists[from.Section].RemoveAt(from.Question);
                lists[to.Section].Insert(to.Question, moved);
                SetSections(sections.Select((s, i) => i == from.Section || i == to.Section ? s with { Questions = lists[i] } : s).ToList());
                return new ExamEdit.MoveQuestion(to, from);
            }
            case ExamEdit.PermuteQuestions(var sectionIndex, var order):
            {
                CheckSection(sectionIndex);
                var old = sections[sectionIndex].Questions;
                var inverse = InversePermutation(order, old.Count);
                ReplaceSection(sectionIndex, sections[sectionIndex] with { Questions = order.Select(i => old[i]).ToList() });
                return new ExamEdit.PermuteQuestions(sectionIndex, inverse);
            }
            case ExamEdit.ReplaceQuestion(var question, var at):
            {
                CheckQuestion(at);
                var list = sections[at.Section].Questions.ToList();
                var old = list[at.Question];
                list[at.Question] = question;
                ReplaceSection(at.Section, sections[at.Section] with { Questions = list });
                return new ExamEdit.ReplaceQuestion(old, at);
            }
            case ExamEdit.InsertMedia(var path, var data):
            {
                if (_media.TryGetValue(path, out var existing))
                {
                    if (!existing.AsSpan().SequenceEqual(data)) throw new ExamEditException(ExamEditErrorCode.MediaNameCollision, path);
                    return ExamEdit.None;
                }
                _media[path] = data;
                return new ExamEdit.RemoveMedia(path);
            }
            case ExamEdit.RemoveMedia(var path):
            {
                if (!_media.Remove(path, out var old)) return ExamEdit.None;
                return new ExamEdit.InsertMedia(path, old);
            }
            case ExamEdit.Group(var edits):
            {
                var backupExam = Exam;
                var backupMedia = new Dictionary<string, byte[]>(_media, StringComparer.Ordinal);
                var inverses = new List<ExamEdit>(edits.Count);
                try
                {
                    foreach (var e in edits) inverses.Add(ApplyPrimitive(e));
                }
                catch
                {
                    Exam = backupExam;
                    _media.Clear();
                    foreach (var (k, v) in backupMedia) _media[k] = v;
                    throw;
                }
                inverses.Reverse();
                return new ExamEdit.Group(inverses);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(edit));
        }
    }

    private void SetSections(IReadOnlyList<ExamSection> sections) => Exam = Exam with { Sections = sections };

    private void ReplaceSection(int index, ExamSection section)
    {
        var list = Exam.Sections.ToList();
        list[index] = section;
        SetSections(list);
    }

    private void CheckSection(int index)
    {
        if (index < 0 || index >= Exam.Sections.Count) throw new ExamEditException(ExamEditErrorCode.InvalidSectionIndex, value: index);
    }

    private void CheckQuestion(QuestionPath path)
    {
        if (path.Section < 0 || path.Section >= Exam.Sections.Count || path.Question < 0 || path.Question >= Exam.Sections[path.Section].Questions.Count)
            throw PathError(path);
    }

    private static ExamEditException PathError(QuestionPath path) =>
        new(ExamEditErrorCode.InvalidQuestionPath, path.Section.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + path.Question.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Hoán vị ngược của <paramref name="order"/>; lỗi nếu không phải hoán vị của 0..count-1.</summary>
    internal static int[] InversePermutation(IReadOnlyList<int> order, int count)
    {
        if (order.Count != count) throw new ExamEditException(ExamEditErrorCode.InvalidPermutation);
        var inverse = Enumerable.Repeat(-1, count).ToArray();
        for (var newIndex = 0; newIndex < order.Count; newIndex++)
        {
            var oldIndex = order[newIndex];
            if (oldIndex < 0 || oldIndex >= count || inverse[oldIndex] != -1) throw new ExamEditException(ExamEditErrorCode.InvalidPermutation);
            inverse[oldIndex] = newIndex;
        }
        return inverse;
    }

    /// <summary>
    /// Như kéo thả trong danh sách: các phần tử ở <paramref name="source"/> (giữ thứ tự tương đối) đặt trước phần tử đang ở
    /// vị trí <paramref name="destination"/> của mảng gốc; <c>destination == count</c> là cuối. Trả hoán vị (mới[i] = cũ[order[i]]).
    /// </summary>
    public static int[]? MoveOrder(int count, IEnumerable<int> source, int destination)
    {
        var set = source.ToHashSet();
        if (destination < 0 || destination > count || set.Any(i => i < 0 || i >= count)) return null;
        var before = Enumerable.Range(0, destination).Where(i => !set.Contains(i));
        var after = Enumerable.Range(destination, count - destination).Where(i => !set.Contains(i));
        return before.Concat(set.Order()).Concat(after).ToArray();
    }

    // ---- Tìm ----

    public QuestionPath? PathOf(Guid questionId)
    {
        for (var si = 0; si < Exam.Sections.Count; si++)
        {
            var qs = Exam.Sections[si].Questions;
            for (var qi = 0; qi < qs.Count; qi++)
                if (qs[qi].Id == questionId) return new QuestionPath(si, qi);
        }
        return null;
    }

    public Question? QuestionAt(QuestionPath path) =>
        path.Section >= 0 && path.Section < Exam.Sections.Count && path.Question >= 0 && path.Question < Exam.Sections[path.Section].Questions.Count
            ? Exam.Sections[path.Section].Questions[path.Question]
            : null;

    // ---- Thuộc tính đề ----

    /// <summary>Đặt thuộc tính đề. Như cũ thì không đổi gì và trả <see cref="ExamEdit.None"/>.</summary>
    public ExamEdit SetProperties(ExamProperties properties) =>
        properties == ExamProperties.Of(Exam) ? ExamEdit.None : Apply(new ExamEdit.SetProperties(properties));

    public ExamEdit UpdateProperties(Func<ExamProperties, ExamProperties> change) => SetProperties(change(ExamProperties.Of(Exam)));

    public ExamEdit SetTitle(string title) => UpdateProperties(p => p with { Title = title });

    /// <summary>Chuỗi rỗng nghĩa là không có mã đề.</summary>
    public ExamEdit SetCode(string? code) => UpdateProperties(p => p with { Code = NullIfEmpty(code) });

    public ExamEdit SetPassPercent(long value) => UpdateProperties(p => p with { PassPercent = value });

    public ExamEdit SetTimeLimitMinutes(long value) => UpdateProperties(p => p with { TimeLimitMinutes = value });

    public ExamEdit SetHideAnswers(bool value) => UpdateProperties(p => p with { HideAnswers = value });

    public ExamEdit SetInstructions(string? text) => UpdateProperties(p => p with { Instructions = NullIfEmpty(text) });

    // ---- Phần ----

    /// <summary>"Phần N" với N = số phần + 1, tăng tiếp nếu trùng tên đã có (không phân biệt hoa thường, bỏ khoảng trắng hai đầu).</summary>
    public string SuggestedSectionTitle(DefaultContentNames? names = null)
    {
        names ??= DefaultContentNames.Vietnamese;
        var existing = Exam.Sections.Select(s => TitleKey(s.Title)).ToHashSet(StringComparer.Ordinal);
        var n = Exam.Sections.Count + 1;
        while (existing.Contains(TitleKey(names.SectionTitle(n)))) n++;
        return names.SectionTitle(n);
    }

    private static string TitleKey(string title) => title.Trim().ToLowerInvariant();

    /// <summary>Thêm phần rỗng ở <paramref name="index"/> (mặc định cuối đề).</summary>
    public (Guid Id, ExamEdit Inverse) AddSection(string? title = null, int? index = null, Guid? id = null, DefaultContentNames? names = null)
    {
        var section = new ExamSection(id ?? Guid.NewGuid(), title ?? SuggestedSectionTitle(names), []);
        return (section.Id, Apply(new ExamEdit.InsertSection(section, index ?? Exam.Sections.Count)));
    }

    public ExamEdit RemoveSection(int index) => Apply(new ExamEdit.RemoveSection(index));

    public ExamEdit RenameSection(int index, string title)
    {
        CheckSection(index);
        return Exam.Sections[index].Title == title ? ExamEdit.None : Apply(new ExamEdit.SetSectionTitle(title, index));
    }

    /// <summary>Cấp id mới cho phần (sửa id trùng của đề đọc dễ; id phần không gắn với lịch sử thi).</summary>
    public ExamEdit AssignNewSectionId(int index, Guid? newId = null)
    {
        CheckSection(index);
        var updated = Exam.Sections[index] with { Id = newId ?? Guid.NewGuid() };
        return Apply(new ExamEdit.Group([new ExamEdit.RemoveSection(index), new ExamEdit.InsertSection(updated, index)]));
    }

    public ExamEdit MoveSections(IEnumerable<int> source, int destination)
    {
        var order = MoveOrder(Exam.Sections.Count, source, destination) ?? throw new ExamEditException(ExamEditErrorCode.InvalidPermutation);
        return IsIdentity(order) ? ExamEdit.None : Apply(new ExamEdit.PermuteSections(order));
    }

    // ---- Câu ----

    public ExamEdit AddQuestion(int section, Question? question = null, int? index = null)
    {
        CheckSection(section);
        var at = new QuestionPath(section, index ?? Exam.Sections[section].Questions.Count);
        return Apply(new ExamEdit.InsertQuestion(question ?? AuthoringDefaults.BlankQuestion(), at));
    }

    /// <summary>Xoá câu (không hỏi lại; có Hoàn tác). Ảnh của câu vẫn giữ tới khi lưu.</summary>
    public ExamEdit RemoveQuestion(QuestionPath path) => Apply(new ExamEdit.RemoveQuestion(path));

    /// <summary>Nhân bản: cùng nội dung (cả ảnh), id mới, ngay sau câu gốc.</summary>
    public (Guid Id, ExamEdit Inverse) DuplicateQuestion(QuestionPath path, Guid? newId = null)
    {
        CheckQuestion(path);
        var copy = Exam.Sections[path.Section].Questions[path.Question] with { Id = newId ?? Guid.NewGuid() };
        return (copy.Id, Apply(new ExamEdit.InsertQuestion(copy, path with { Question = path.Question + 1 })));
    }

    /// <summary>Cấp id mới cho câu (chỉ để sửa id trùng; câu không còn nối với lần thi cũ).</summary>
    public ExamEdit AssignNewQuestionId(QuestionPath path, Guid? newId = null) => UpdateQuestion(path, q => q with { Id = newId ?? Guid.NewGuid() });

    /// <summary>Chuyển câu sang phần đích (giữ id); <paramref name="index"/> là vị trí cuối cùng (mặc định cuối phần).</summary>
    public ExamEdit MoveQuestion(QuestionPath from, int section, int? index = null)
    {
        CheckQuestion(from);
        CheckSection(section);
        var count = Exam.Sections[section].Questions.Count - (section == from.Section ? 1 : 0);
        var to = new QuestionPath(section, index ?? count);
        return to == from ? ExamEdit.None : Apply(new ExamEdit.MoveQuestion(from, to));
    }

    public ExamEdit MoveQuestions(int section, IEnumerable<int> source, int destination)
    {
        CheckSection(section);
        var order = MoveOrder(Exam.Sections[section].Questions.Count, source, destination) ?? throw new ExamEditException(ExamEditErrorCode.InvalidPermutation);
        return IsIdentity(order) ? ExamEdit.None : Apply(new ExamEdit.PermuteQuestions(section, order));
    }

    /// <summary>Sửa một câu (giữ chỗ). Câu không đổi thì trả <see cref="ExamEdit.None"/>.</summary>
    public ExamEdit UpdateQuestion(QuestionPath path, Func<Question, Question> change)
    {
        CheckQuestion(path);
        var old = Exam.Sections[path.Section].Questions[path.Question];
        var updated = change(old);
        return SameQuestion(old, updated) ? ExamEdit.None : Apply(new ExamEdit.ReplaceQuestion(updated, path));
    }

    public ExamEdit SetQuestionText(QuestionPath path, string text) => UpdateQuestion(path, q => q with { Text = text });

    /// <summary>Chuỗi rỗng nghĩa là không có giải thích (dấu vân tay phân biệt "không có" với chuỗi rỗng).</summary>
    public ExamEdit SetExplanation(QuestionPath path, string? text) => UpdateQuestion(path, q => q with { Explanation = NullIfEmpty(text) });

    /// <summary>Đổi loại câu. Nhiều → Một khi đang có hơn một đáp án đúng: giữ đáp án đúng đầu tiên (phương án 4).</summary>
    public ExamEdit SetQuestionType(QuestionPath path, QuestionType type) => UpdateQuestion(path, q =>
    {
        if (q.Type == type) return q;
        q = q with { Type = type };
        if (type != QuestionType.Single) return q;
        var entries = Entries(q);
        var first = entries.FindIndex(e => e.IsCorrect);
        if (first >= 0)
            for (var i = 0; i < entries.Count; i++)
                if (i != first) entries[i] = entries[i] with { IsCorrect = false };
        return WithEntries(q, entries);
    });

    // ---- Lựa chọn ----

    public ExamEdit AddOption(QuestionPath path, string text = "", int? index = null) => UpdateQuestion(path, q =>
    {
        var entries = Entries(q);
        var position = index ?? entries.Count;
        if (position < 0 || position > entries.Count) throw new ExamEditException(ExamEditErrorCode.InvalidOptionIndex, value: position);
        if (entries.Count >= ExamValidator.OptionCountMax) throw new ExamEditException(ExamEditErrorCode.TooManyOptions);
        entries.Insert(position, new OptionEntry(text, false, OptionId.At(0)!.Value));
        return WithEntries(q, entries);
    });

    /// <summary>Xoá lựa chọn; các lựa chọn sau lùi chữ cái, đáp án đúng đi theo nội dung. Xoá được cả khi còn dưới 2.</summary>
    public ExamEdit RemoveOption(QuestionPath path, int index) => UpdateQuestion(path, q =>
    {
        var entries = Entries(q);
        if (index < 0 || index >= entries.Count) throw new ExamEditException(ExamEditErrorCode.InvalidOptionIndex, value: index);
        entries.RemoveAt(index);
        return WithEntries(q, entries);
    });

    public ExamEdit MoveOptions(QuestionPath path, IEnumerable<int> source, int destination) => UpdateQuestion(path, q =>
    {
        var entries = Entries(q);
        var order = MoveOrder(entries.Count, source, destination) ?? throw new ExamEditException(ExamEditErrorCode.InvalidPermutation);
        return WithEntries(q, order.Select(i => entries[i]).ToList());
    });

    public ExamEdit SetOptionText(QuestionPath path, int index, string text) => UpdateQuestion(path, q =>
    {
        if (index < 0 || index >= q.Options.Count) throw new ExamEditException(ExamEditErrorCode.InvalidOptionIndex, value: index);
        var options = q.Options.ToList();
        options[index] = options[index] with { Text = text };
        return q with { Options = options };
    });

    /// <summary>Đánh dấu đúng/sai. Một đáp án: đánh dấu đúng thì bỏ các lựa chọn khác (radio). Nhiều đáp án: chỉ lựa chọn đó.</summary>
    public ExamEdit SetCorrect(QuestionPath path, int index, bool isCorrect) => UpdateQuestion(path, q =>
    {
        var entries = Entries(q);
        if (index < 0 || index >= entries.Count) throw new ExamEditException(ExamEditErrorCode.InvalidOptionIndex, value: index);
        if (q.Type == QuestionType.Single && isCorrect)
            for (var i = 0; i < entries.Count; i++) entries[i] = entries[i] with { IsCorrect = i == index };
        else entries[index] = entries[index] with { IsCorrect = isCorrect };
        return WithEntries(q, entries);
    });

    internal static List<OptionEntry> Entries(Question q)
    {
        var correct = q.CorrectSet;
        return q.Options.Select(o => new OptionEntry(o.Text, correct.Contains(o.Id), o.Id)).ToList();
    }

    /// <summary>
    /// Dựng lại lựa chọn (A, B, C… theo vị trí) và đáp án đúng (theo thứ tự vị trí, không lặp). Mã đáp án không trỏ tới
    /// lựa chọn nào (đề đọc dễ) bị bỏ, vì sau khi đổi chữ cái nó có thể trỏ nhầm.
    /// </summary>
    internal static Question WithEntries(Question q, IReadOnlyList<OptionEntry> entries)
    {
        var options = new List<ExamOption>(entries.Count);
        var correct = new List<OptionId>();
        for (var i = 0; i < entries.Count; i++)
        {
            if (OptionId.At(i) is not { } id)
            {
                options.Add(new ExamOption(entries[i].OriginalId, entries[i].Text));
                continue;
            }
            options.Add(new ExamOption(id, entries[i].Text));
            if (entries[i].IsCorrect) correct.Add(id);
        }
        return q with { Options = options, Correct = correct };
    }

    // ---- Ảnh ----

    /// <summary>
    /// Thêm hoặc thay ảnh của câu bằng byte gốc. Ảnh trùng byte với ảnh đã có dùng lại đúng đường dẫn đó; ảnh mới tên
    /// <c>media/&lt;16 hex SHA-256&gt;.&lt;đuôi&gt;</c>. Từ chối đuôi lạ, ảnh vượt giới hạn mỗi ảnh, gói vượt tổng dung lượng
    /// hay số entry mà bộ đọc nhận (để file lưu ra mở lại được). Câu đang dùng đúng byte này: không đổi gì.
    /// </summary>
    public (string Path, ExamEdit Inverse) SetImage(QuestionPath path, byte[] data, string extension, ExamPackageLimits? limits = null)
    {
        limits ??= ExamPackageLimits.Default;
        CheckQuestion(path);
        var ext = extension.TrimStart('.').ToLowerInvariant();
        if (!MediaNaming.AllowedExtensions.Contains(ext)) throw new ExamEditException(ExamEditErrorCode.UnsupportedImageType, extension);
        if (data.LongLength > limits.MediaEntryBytes)
            throw new ExamEditException(ExamEditErrorCode.ImageTooLarge, value: data.LongLength, limit: limits.MediaEntryBytes);

        var current = Exam.Sections[path.Section].Questions[path.Question];
        if (current.Image is { } currentPath && _media.TryGetValue(currentPath, out var currentData) && currentData.AsSpan().SequenceEqual(data))
            return (currentPath, ExamEdit.None);

        string imagePath;
        var canonical = MediaNaming.PathFor(data, ext);
        if (_media.TryGetValue(canonical, out var same) && same.AsSpan().SequenceEqual(data)) imagePath = canonical;
        else if (_media.Where(m => MediaNaming.IsValidPath(m.Key) && m.Value.AsSpan().SequenceEqual(data)).Select(m => m.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } existing)
            imagePath = existing;
        else if (_media.ContainsKey(canonical)) throw new ExamEditException(ExamEditErrorCode.MediaNameCollision, canonical);
        else imagePath = canonical;

        var question = current with { Image = imagePath };
        var after = Exam with { Sections = Exam.Sections.Select((s, si) => si != path.Section ? s : s with { Questions = s.Questions.Select((q, qi) => qi == path.Question ? question : q).ToList() }).ToList() };
        var referenced = after.AllQuestions.Select(q => q.Image).OfType<string>().Where(p => p == imagePath || _media.ContainsKey(p)).ToHashSet(StringComparer.Ordinal);
        if (referenced.Count + 1 > limits.EntryCount) throw new ExamEditException(ExamEditErrorCode.TooManyImages, limit: limits.EntryCount);
        long total = Encoding.UTF8.GetByteCount(ExamPackageWriter.Manifest(after with { FormatVersion = Exam.CurrentFormatVersion }));
        foreach (var p in referenced) total += p == imagePath ? data.LongLength : _media[p].LongLength;
        if (total > limits.TotalUncompressedBytes) throw new ExamEditException(ExamEditErrorCode.PackageTooLarge, limit: limits.TotalUncompressedBytes);

        var inverse = Apply(new ExamEdit.Group([new ExamEdit.InsertMedia(imagePath, data), new ExamEdit.ReplaceQuestion(question, path)]));
        return (imagePath, inverse);
    }

    /// <summary>Bỏ ảnh khỏi câu; byte ảnh vẫn giữ cho Hoàn tác, bị bỏ khi lưu nếu không câu nào dùng.</summary>
    public ExamEdit RemoveImage(QuestionPath path) => UpdateQuestion(path, q => q with { Image = null });

    // ---- Lưu ----

    /// <summary>Đề để ghi (định dạng hiện hành) và chỉ những ảnh còn câu dùng. Tham chiếu ảnh thiếu (đề đọc dễ) giữ nguyên.</summary>
    public (Exam Exam, IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Media) ForSaving()
    {
        var referenced = Exam.AllQuestions.Select(q => q.Image).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var media = _media.Where(m => referenced.Contains(m.Key)).ToDictionary(m => m.Key, m => (ReadOnlyMemory<byte>)m.Value, StringComparer.Ordinal);
        return (Exam with { FormatVersion = Exam.CurrentFormatVersion }, media);
    }

    // ---- Tiện ích ----

    internal static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static bool IsIdentity(int[] order) => order.Select((v, i) => v == i).All(x => x);

    /// <summary>So nội dung hai câu (record so danh sách theo tham chiếu nên so từng phần).</summary>
    internal static bool SameQuestion(Question a, Question b) =>
        a.Id == b.Id && a.Type == b.Type && a.Text == b.Text && a.Image == b.Image && a.Explanation == b.Explanation
        && a.Options.SequenceEqual(b.Options) && a.Correct.SequenceEqual(b.Correct);
}

internal static class ListExtensions
{
    public static List<T> Inserted<T>(this List<T> list, int index, T item)
    {
        list.Insert(index, item);
        return list;
    }
}
