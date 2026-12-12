using ExamSuite.Core.Session;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace ExamSuite.UI.Views;

/// <summary>
/// Hộp Trước khi thi (exam-taking.md): chế độ, tên thí sinh, Tất cả câu / Theo phần / N câu ngẫu nhiên, xáo, thời gian
/// (chỉ Thi), dòng tóm tắt, lý do khoá Bắt đầu ngay dưới tóm tắt. Bắt đầu (Return), Huỷ (Esc).
/// </summary>
public static class PreExamDialog
{
    public static async Task<SessionRequest?> ShowAsync(XamlRoot root, PreExamViewModel vm)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 460 };
        if (vm.Exam.Code is { Length: > 0 } code) panel.Children.Add(Ui.Secondary(code, 13));
        if (vm.Exam.Instructions is { Length: > 0 } instructions) panel.Children.Add(Ui.Markdown(instructions, 14));

        var mode = new RadioButtons { Header = Loc.S("PreExam.Mode"), MaxColumns = 2 };
        mode.Items.Add(Loc.S("Mode.Practice"));
        mode.Items.Add(Loc.S("Mode.Exam"));
        mode.SelectedIndex = vm.Mode == SessionMode.Practice ? 0 : 1;
        mode.IsEnabled = !vm.IsFixedSelection;
        panel.Children.Add(mode);
        if (!vm.PracticeAllowed) panel.Children.Add(Ui.Secondary(Loc.S("PreExam.PracticeLocked"), 12));

        var name = new TextBox { Header = Loc.S("PreExam.Candidate"), Text = vm.CandidateName };
        name.TextChanged += (_, _) => vm.CandidateName = name.Text;
        panel.Children.Add(name);

        var sectionsPanel = new StackPanel { Spacing = 4, Margin = new Thickness(28, 0, 0, 0) };
        var random = new NumberBox
        {
            Header = Loc.S("PreExam.RandomCount"),
            Minimum = 1,
            Maximum = vm.Exam.QuestionCount,
            Value = vm.RandomCount,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            Margin = new Thickness(28, 0, 0, 0),
            MaxWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var selection = new RadioButtons { Header = Loc.S("PreExam.Questions") };
        if (vm.IsFixedSelection)
        {
            panel.Children.Add(Ui.Text(Loc.F("PreExam.FixedSelection", Loc.Culture.Number(vm.QuestionCount))));
        }
        else
        {
            selection.Items.Add(Loc.S("PreExam.AllQuestions"));
            selection.Items.Add(Loc.S("PreExam.BySection"));
            selection.Items.Add(Loc.S("PreExam.Random"));
            selection.SelectedIndex = (int)vm.Selection;
            panel.Children.Add(selection);

            var sectionButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            sectionButtons.Children.Add(Ui.Button(Loc.S("PreExam.SelectAll"), () => vm.SelectAllSections(true)));
            sectionButtons.Children.Add(Ui.Button(Loc.S("PreExam.SelectNone"), () => vm.SelectAllSections(false)));
            sectionsPanel.Children.Add(sectionButtons);
            foreach (var choice in vm.Sections)
            {
                var box = new CheckBox { Content = Loc.F("PreExam.SectionRow", choice.Title, Loc.Culture.Number(choice.QuestionCount)), IsChecked = choice.IsSelected };
                box.Checked += (_, _) => choice.IsSelected = true;
                box.Unchecked += (_, _) => choice.IsSelected = false;
                choice.PropertyChanged += (_, _) => box.IsChecked = choice.IsSelected;
                sectionsPanel.Children.Add(box);
            }
            panel.Children.Add(sectionsPanel);
            random.ValueChanged += (_, _) => vm.RandomCount = double.IsNaN(random.Value) ? 0 : (int)random.Value;
            panel.Children.Add(random);

            var shuffleQuestions = new CheckBox { Content = Loc.S("PreExam.ShuffleQuestions"), IsChecked = vm.ShuffleQuestions };
            shuffleQuestions.Checked += (_, _) => vm.ShuffleQuestions = true;
            shuffleQuestions.Unchecked += (_, _) => vm.ShuffleQuestions = false;
            var shuffleOptions = new CheckBox { Content = Loc.S("PreExam.ShuffleOptions"), IsChecked = vm.ShuffleOptions };
            shuffleOptions.Checked += (_, _) => vm.ShuffleOptions = true;
            shuffleOptions.Unchecked += (_, _) => vm.ShuffleOptions = false;
            panel.Children.Add(shuffleQuestions);
            panel.Children.Add(shuffleOptions);
        }

        var time = new NumberBox
        {
            Header = Loc.S("PreExam.TimeLimit"),
            Minimum = 1,
            Maximum = 600,
            Value = vm.TimeLimitMinutes,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
            MaxWidth = 260,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        time.ValueChanged += (_, _) => vm.TimeLimitMinutes = double.IsNaN(time.Value) ? 0 : (int)time.Value;
        panel.Children.Add(time);

        var summary = Ui.Text("", 14, bold: true);
        var blocker = Ui.Text("", 13, brush: Ui.Resource("AppCriticalBrush"));
        panel.Children.Add(summary);
        panel.Children.Add(blocker);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.S("PreExam.Title") + " · " + vm.Exam.Title,
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            PrimaryButtonText = Loc.S("PreExam.Start"),
            CloseButtonText = Loc.S("Common.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };

        void Refresh()
        {
            time.Visibility = vm.Mode == SessionMode.Exam ? Visibility.Visible : Visibility.Collapsed;
            sectionsPanel.Visibility = !vm.IsFixedSelection && vm.Selection == SelectionKind.Sections ? Visibility.Visible : Visibility.Collapsed;
            random.Visibility = !vm.IsFixedSelection && vm.Selection == SelectionKind.Random ? Visibility.Visible : Visibility.Collapsed;
            var count = Loc.Culture.Number(vm.QuestionCount);
            summary.Text = vm.Mode == SessionMode.Exam
                ? Loc.F("PreExam.SummaryExam", count, Loc.Culture.Number(vm.TimeLimitMinutes), Loc.Culture.Percent(vm.PassPercent))
                : Loc.F("PreExam.SummaryPractice", count, Loc.Culture.Percent(vm.PassPercent));
            blocker.Text = vm.Blocker switch
            {
                StartBlocker.NameEmpty => Loc.S("PreExam.Blocker.NameEmpty"),
                StartBlocker.NoSectionsSelected => Loc.S("PreExam.Blocker.NoSections"),
                StartBlocker.RandomCountOutOfRange => Loc.F("PreExam.Blocker.RandomCount", Loc.Culture.Number(vm.Exam.QuestionCount)),
                StartBlocker.TimeLimitOutOfRange => Loc.S("PreExam.Blocker.TimeLimit"),
                StartBlocker.PracticeLocked => Loc.S("PreExam.Blocker.PracticeLocked"),
                StartBlocker.NoQuestionsToPractice => Loc.S("PreExam.Blocker.NoQuestionsToPractice"),
                _ => "",
            };
            AutomationProperties.SetName(blocker, blocker.Text);
            dialog.IsPrimaryButtonEnabled = vm.CanStart;
        }

        mode.SelectionChanged += (_, _) =>
        {
            vm.Mode = mode.SelectedIndex == 0 ? SessionMode.Practice : SessionMode.Exam;
            mode.SelectedIndex = vm.Mode == SessionMode.Practice ? 0 : 1;
        };
        selection.SelectionChanged += (_, _) => vm.Selection = (SelectionKind)Math.Max(0, selection.SelectedIndex);
        vm.PropertyChanged += (_, _) => Refresh();
        Refresh();
        name.Loaded += (_, _) => name.Focus(FocusState.Programmatic);

        return await Ui.ShowDialogAsync(dialog) == ContentDialogResult.Primary && vm.CanStart ? vm.BuildRequest() : null;
    }
}
