using System.Security.Cryptography;
using ExamSuite.Core.Composition;
using ExamSuite.Core.Model;
using ExamSuite.Core.Session;

namespace ExamSuite.ViewModels;

public enum SelectionKind
{
    All,
    Sections,
    Random,
}

/// <summary>Vì sao Bắt đầu bị khoá (lý do hiện ngay dưới dòng tóm tắt; exam-taking.md, Trước khi thi).</summary>
public enum StartBlocker
{
    None,
    NameEmpty,
    NoSectionsSelected,
    RandomCountOutOfRange,
    TimeLimitOutOfRange,
    PracticeLocked,
    NoQuestionsToPractice,
}

/// <summary>Một phần với ô chọn ở Theo phần.</summary>
public sealed class SectionChoice(ExamSection section) : ObservableObject
{
    private bool _isSelected = true;

    public ExamSection Section { get; } = section;

    public string Title => Section.Title;

    public int QuestionCount => Section.Questions.Count;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }
}

/// <summary>Cách tạo phiên đã chọn ở Trước khi thi, đủ để Bắt đầu và để Làm lại mở đúng lựa chọn.</summary>
public sealed record SessionRequest(SessionMode Mode, CompositionOptions Options, int? TimeLimitMinutes, string CandidateName);

/// <summary>
/// Màn Trước khi thi (exam-taking.md): chế độ, tên thí sinh (nhớ giữa các đề), Tất cả câu / Theo phần / N câu ngẫu nhiên,
/// xáo câu, xáo đáp án, thời gian (chỉ Thi, 1–600), dòng tóm tắt và lý do khoá Bắt đầu. Lựa chọn không nhớ giữa các đề;
/// chỉ tên thí sinh và chế độ lần trước. Làm lại mở với đúng lựa chọn của lần vừa làm; Luyện lại câu sai chỉ đổi được tên.
/// </summary>
public sealed class PreExamViewModel : ObservableObject
{
    private SessionMode _mode;
    private string _candidateName;
    private SelectionKind _selection = SelectionKind.All;
    private int _randomCount;
    private bool _shuffleQuestions;
    private bool _shuffleOptions;
    private int _timeLimitMinutes;
    private readonly IReadOnlyList<Guid>? _fixedQuestions;

    public PreExamViewModel(Exam exam, SessionMode preferredMode, string candidateName, SessionRequest? retake = null, IReadOnlyList<Guid>? practiceIncorrect = null)
    {
        Exam = exam;
        Sections = exam.Sections.Select(s => new SectionChoice(s)).ToList();
        _mode = exam.HideAnswers ? SessionMode.Exam : preferredMode;
        _candidateName = candidateName;
        _randomCount = exam.QuestionCount;
        _timeLimitMinutes = (int)Math.Clamp(exam.TimeLimitMinutes, 1, 600);
        if (practiceIncorrect is not null)
        {
            _fixedQuestions = ExistingQuestions(exam, practiceIncorrect);
            _mode = SessionMode.Practice;
        }
        else if (retake is not null)
        {
            _mode = retake.Mode;
            _shuffleQuestions = retake.Options.ShuffleQuestions;
            _shuffleOptions = retake.Options.ShuffleOptions;
            if (retake.TimeLimitMinutes is { } t) _timeLimitMinutes = t;
            switch (retake.Options.Selection)
            {
                case QuestionSelection.Sections s:
                    _selection = SelectionKind.Sections;
                    foreach (var c in Sections) c.IsSelected = s.Ids.Contains(c.Section.Id);
                    break;
                case QuestionSelection.Random r:
                    _selection = SelectionKind.Random;
                    _randomCount = r.Count;
                    break;
                case QuestionSelection.Questions q:
                    _fixedQuestions = ExistingQuestions(exam, q.Ids);
                    _mode = SessionMode.Practice;
                    _shuffleQuestions = false;
                    _shuffleOptions = false;
                    break;
            }
        }
        // Đề ẩn đáp án chỉ thi được; Luyện lại câu sai giữ Luyện tập và bị khoá kèm lý do (như PreExamModel của bản macOS).
        if (exam.HideAnswers && _fixedQuestions is null) _mode = SessionMode.Exam;
        foreach (var c in Sections) c.PropertyChanged += (_, _) => Changed();
    }

    private static IReadOnlyList<Guid> ExistingQuestions(Exam exam, IReadOnlyList<Guid> ids)
    {
        var known = exam.AllQuestions.Select(q => q.Id).ToHashSet();
        var seen = new HashSet<Guid>();
        return ids.Where(id => known.Contains(id) && seen.Add(id)).ToList();
    }

    public Exam Exam { get; }

    public IReadOnlyList<SectionChoice> Sections { get; }

    /// <summary>Luyện lại câu sai: chỉ đổi được tên thí sinh.</summary>
    public bool IsFixedSelection => _fixedQuestions is not null;

    public bool PracticeAllowed => !Exam.HideAnswers;

    public SessionMode Mode
    {
        get => _mode;
        set
        {
            if (value == SessionMode.Practice && !PracticeAllowed) return;
            if (IsFixedSelection) return;
            if (Set(ref _mode, value)) Changed();
        }
    }

    public string CandidateName
    {
        get => _candidateName;
        set
        {
            if (Set(ref _candidateName, value)) Changed();
        }
    }

    public SelectionKind Selection
    {
        get => _selection;
        set
        {
            if (!IsFixedSelection && Set(ref _selection, value)) Changed();
        }
    }

    public int RandomCount
    {
        get => _randomCount;
        set
        {
            if (Set(ref _randomCount, value)) Changed();
        }
    }

    public bool ShuffleQuestions
    {
        get => _shuffleQuestions;
        set
        {
            if (!IsFixedSelection && Set(ref _shuffleQuestions, value)) Changed();
        }
    }

    public bool ShuffleOptions
    {
        get => _shuffleOptions;
        set
        {
            if (!IsFixedSelection && Set(ref _shuffleOptions, value)) Changed();
        }
    }

    public int TimeLimitMinutes
    {
        get => _timeLimitMinutes;
        set
        {
            if (Set(ref _timeLimitMinutes, value)) Changed();
        }
    }

    public void SelectAllSections(bool selected)
    {
        foreach (var c in Sections) c.IsSelected = selected;
    }

    /// <summary>Số câu của lựa chọn hiện tại (cho dòng tóm tắt "60 câu · 90 phút · đậu 70%").</summary>
    public int QuestionCount => _fixedQuestions?.Count ?? Selection switch
    {
        SelectionKind.Sections => Sections.Where(s => s.IsSelected).Sum(s => s.QuestionCount),
        SelectionKind.Random => RandomCount,
        _ => Exam.QuestionCount,
    };

    public int PassPercent => (int)Exam.PassPercent;

    public StartBlocker Blocker
    {
        get
        {
            if (Mode == SessionMode.Practice && !PracticeAllowed) return StartBlocker.PracticeLocked;
            if (CandidateName.Trim().Length == 0) return StartBlocker.NameEmpty;
            if (IsFixedSelection && _fixedQuestions!.Count == 0) return StartBlocker.NoQuestionsToPractice;
            if (!IsFixedSelection && Selection == SelectionKind.Sections && QuestionCount == 0) return StartBlocker.NoSectionsSelected;
            if (!IsFixedSelection && Selection == SelectionKind.Random && (RandomCount < 1 || RandomCount > Exam.QuestionCount)) return StartBlocker.RandomCountOutOfRange;
            if (Mode == SessionMode.Exam && (TimeLimitMinutes < ExamSession.TimeLimitMin || TimeLimitMinutes > ExamSession.TimeLimitMax)) return StartBlocker.TimeLimitOutOfRange;
            return StartBlocker.None;
        }
    }

    public bool CanStart => Blocker == StartBlocker.None;

    /// <summary>Yêu cầu tạo phiên với seed mới (ngẫu nhiên của hệ thống) mỗi lần Bắt đầu.</summary>
    public SessionRequest BuildRequest(ulong? seed = null)
    {
        if (!CanStart) throw new InvalidOperationException(Blocker.ToString());
        QuestionSelection selection = _fixedQuestions is { } ids
            ? new QuestionSelection.Questions(ids)
            : Selection switch
            {
                SelectionKind.Sections => new QuestionSelection.Sections(Sections.Where(s => s.IsSelected).Select(s => s.Section.Id).ToHashSet()),
                SelectionKind.Random => new QuestionSelection.Random(RandomCount),
                _ => QuestionSelection.All.Instance,
            };
        var options = new CompositionOptions(selection, !IsFixedSelection && ShuffleQuestions, !IsFixedSelection && ShuffleOptions,
            seed ?? BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)));
        return new SessionRequest(Mode, options, Mode == SessionMode.Exam ? TimeLimitMinutes : null, CandidateName.Trim());
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(QuestionCount));
        OnPropertyChanged(nameof(Blocker));
        OnPropertyChanged(nameof(CanStart));
    }
}
