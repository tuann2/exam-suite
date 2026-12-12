using System.Globalization;
using System.Text;
using ExamSuite.Authoring.Editing;
using ExamSuite.Core.Validation;
using ExamSuite.Import;
using ExamSuite.UI.Infrastructure;
using ExamSuite.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace ExamSuite.Admin;

/// <summary>
/// Cửa sổ riêng "Import đề" (import.md phương án 16, 18, 19): hiện tiến độ khi đọc file rồi chuyển sang hộp xác nhận
/// bốn ô có viền (tiêu đề, mã đề tuỳ chọn, ngưỡng đậu, thời gian thi); đóng cửa sổ ở bất kỳ bước nào là Huỷ, không
/// mở cửa sổ soạn đề và không báo lỗi.
/// </summary>
public sealed class ImportWindow : Window
{
    private readonly AdminFeatures _features;
    private readonly string _path;
    private readonly CancellationTokenSource _cts = new();
    private readonly Grid _body = new() { Padding = new Thickness(24) };

    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Minimum = 0, Maximum = 100 };
    private readonly TextBlock _status = Ui.Text("", 14);

    private readonly TextBox _titleBox = new();
    private readonly TextBox _codeBox = new();
    private readonly TextBox _passBox = new();
    private readonly TextBox _timeBox = new();
    private readonly TextBlock _titleError = ErrorText();
    private readonly TextBlock _codeError = ErrorText();
    private readonly TextBlock _passError = ErrorText();
    private readonly TextBlock _timeError = ErrorText();
    private readonly Button _importButton;

    private ImportResult? _result;
    private bool _closed;

    public ImportWindow(AdminFeatures features, string path)
    {
        _features = features;
        _path = path;
        Title = AdminLoc.S("Import.WindowTitle");
        WindowSizing.Apply(this, 580, 520, 480, 420);

        _importButton = Ui.Button(AdminLoc.S("Import.ActionImport"), ConfirmImport, accent: true);
        _importButton.IsEnabled = false;

        var root = new Grid();
        var burgundy = Ui.Brush(AppPalette.AuthoringFill.Light);
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush" }) root.Resources[key] = burgundy;
        root.Children.Add(_body);
        Ui.Accelerator(root, VirtualKey.Escape, VirtualKeyModifiers.None, Cancel);
        Content = root;

        Closed += (_, _) =>
        {
            if (_closed) return;
            _closed = true;
            try { _cts.Cancel(); } catch (ObjectDisposedException) { }
        };

        ShowProgress();
        _ = RunImportAsync();
    }

    private static TextBlock ErrorText() => new()
    {
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Foreground = Ui.Resource("AppCriticalBrush"),
        Visibility = Visibility.Collapsed,
    };

    private void ShowProgress()
    {
        _body.Children.Clear();
        var panel = new StackPanel { Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
        _status.Text = AdminLoc.F("Import.Reading", Path.GetFileName(_path));
        panel.Children.Add(_status);
        panel.Children.Add(_progress);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Ui.Button(Loc.S("Common.Cancel"), Cancel));
        panel.Children.Add(actions);
        _body.Children.Add(panel);
    }

    private async Task RunImportAsync()
    {
        var sharedSection = AdminLoc.S("Import.SharedSection");
        try
        {
            var result = await ExamImporter.ImportFileAsync(
                _path,
                sharedSectionTitle: sharedSection,
                progress: p => DispatcherQueue.TryEnqueue(() =>
                {
                    if (_closed) return;
                    if (p.FractionCompleted > 0)
                    {
                        _progress.IsIndeterminate = false;
                        _progress.Value = Math.Clamp(p.FractionCompleted * 100.0, 0, 100);
                    }
                }),
                ct: _cts.Token);
            if (_closed) return;
            _result = result;
            ShowConfirmation(result);
        }
        catch (OperationCanceledException)
        {
            // Đóng cửa sổ hoặc bấm Huỷ: không báo lỗi (import.md phương án 16).
        }
        catch (ImportException e)
        {
            if (!_closed) ShowError(AdminLoc.F("Import.Failed", Path.GetFileName(_path), AdminMessages.ImportError(e)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!_closed) ShowError(AdminLoc.F("Import.Failed", Path.GetFileName(_path), e.Message));
        }
        finally
        {
            _cts.Dispose();
        }
    }

    private void ShowError(string message)
    {
        _body.Children.Clear();
        var panel = new StackPanel { Spacing = 16, VerticalAlignment = VerticalAlignment.Center };
        var bar = new InfoBar
        {
            IsOpen = true,
            IsClosable = false,
            Severity = InfoBarSeverity.Error,
            Message = message,
        };
        panel.Children.Add(bar);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Ui.Button(Loc.S("Common.Close"), Cancel));
        panel.Children.Add(actions);
        _body.Children.Add(panel);
    }

    private void ShowConfirmation(ImportResult result)
    {
        _body.Children.Clear();

        var root = new Grid { RowSpacing = 12 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        root.Children.Add(Ui.Text(AdminLoc.S("Import.ConfirmHeading"), 20, bold: true));

        var summary = Ui.Secondary(
            AdminLoc.F("Import.Summary",
                Loc.Culture.Number(result.Sections.Count),
                Loc.Culture.Number(result.QuestionCount),
                Loc.Culture.Number(result.Report.DroppedCount),
                Loc.Culture.Number(result.Report.WarningCount)),
            13);
        Grid.SetRow(summary, 1);
        root.Children.Add(summary);

        // Bốn ô có viền, nhãn bên trái, dòng lỗi ngay dưới ô, không có chữ gợi ý trong ô (import.md phương án 19).
        var form = new Grid { ColumnSpacing = 16, RowSpacing = 10 };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        ConfigureBox(_titleBox, AdminLoc.S("Import.FieldTitle"), result.Suggestions.Title);
        ConfigureBox(_codeBox, AdminLoc.S("Import.FieldCode"), result.Suggestions.Code ?? "");
        ConfigureBox(_passBox, AdminLoc.S("Import.FieldPassPercent"), result.Suggestions.PassPercent?.ToString(CultureInfo.InvariantCulture) ?? "");
        ConfigureBox(_timeBox, AdminLoc.S("Import.FieldTimeLimit"), result.Suggestions.TimeLimitMinutes?.ToString(CultureInfo.InvariantCulture) ?? "");

        AddFormRow(form, 0, AdminLoc.S("Import.FieldTitle"), _titleBox, _titleError);
        AddFormRow(form, 1, AdminLoc.S("Import.FieldCode"), _codeBox, _codeError);
        AddFormRow(form, 2, AdminLoc.S("Import.FieldPassPercent"), _passBox, _passError);
        AddFormRow(form, 3, AdminLoc.S("Import.FieldTimeLimit"), _timeBox, _timeError);

        var scroll = new ScrollViewer { HorizontalScrollMode = ScrollMode.Disabled, Content = form };
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        actions.Children.Add(Ui.Button(Loc.S("Common.Cancel"), Cancel));
        actions.Children.Add(_importButton);
        Grid.SetRow(actions, 3);
        root.Children.Add(actions);

        _body.Children.Add(root);
        ValidateFields();
        _titleBox.Focus(FocusState.Programmatic);
    }

    private void ConfigureBox(TextBox box, string label, string value)
    {
        box.Text = value;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => ValidateFields();
    }

    private static void AddFormRow(Grid form, int row, string label, TextBox box, TextBlock error)
    {
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var labelBlock = Ui.Text(label, 14);
        labelBlock.VerticalAlignment = VerticalAlignment.Top;
        labelBlock.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetRow(labelBlock, row);
        Grid.SetColumn(labelBlock, 0);
        form.Children.Add(labelBlock);

        var field = new StackPanel { Spacing = 4 };
        field.Children.Add(box);
        field.Children.Add(error);
        Grid.SetRow(field, row);
        Grid.SetColumn(field, 1);
        form.Children.Add(field);
    }

    private ImportConfirmation? ValidateFields()
    {
        var ok = true;

        var title = ExamValidator.Trimmed(_titleBox.Text.Normalize(NormalizationForm.FormC));
        if (ExamValidator.IsBlank(title))
        {
            SetError(_titleError, AdminLoc.F("Issue.TitleEmpty", Loc.Culture.Number(ExamValidator.TitleMaxLength)));
            ok = false;
        }
        else if (ExamValidator.TextLength(title) > ExamValidator.TitleMaxLength)
        {
            SetError(_titleError, AdminLoc.F("Issue.TitleTooLong", Loc.Culture.Number(ExamValidator.TextLength(title)), Loc.Culture.Number(ExamValidator.TitleMaxLength)));
            ok = false;
        }
        else SetError(_titleError, null);

        var rawCode = ExamValidator.Trimmed(_codeBox.Text.Normalize(NormalizationForm.FormC));
        string? code = rawCode.Length == 0 ? null : rawCode;
        if (code is not null && !ExamValidator.IsValidCode(code))
        {
            SetError(_codeError, AdminLoc.F("Issue.CodeInvalid", code));
            ok = false;
        }
        else SetError(_codeError, null);

        var passText = _passBox.Text.Trim();
        var passOk = int.TryParse(passText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pass) && pass is >= 0 and <= 100;
        if (!passOk)
        {
            SetError(_passError, AdminLoc.F("Issue.PassPercentOutOfRange", passText.Length == 0 ? "—" : passText + "%"));
            ok = false;
        }
        else SetError(_passError, null);

        var timeText = _timeBox.Text.Trim();
        var timeOk = int.TryParse(timeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var time) && time is >= 1 and <= 600;
        if (!timeOk)
        {
            SetError(_timeError, AdminLoc.F("Issue.TimeLimitOutOfRange", timeText.Length == 0 ? "—" : timeText));
            ok = false;
        }
        else SetError(_timeError, null);

        _importButton.IsEnabled = ok && _result is not null;
        return ok ? new ImportConfirmation(title, code, pass, time) : null;
    }

    private static void SetError(TextBlock block, string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            block.Text = "";
            block.Visibility = Visibility.Collapsed;
        }
        else
        {
            block.Text = message;
            block.Visibility = Visibility.Visible;
        }
    }

    private void ConfirmImport()
    {
        if (_result is null || ValidateFields() is not { } confirmation) return;
        var exam = _result.BuildExam(confirmation);
        var doc = AuthoringDocument.Unsaved(exam, _result.Media);
        var report = _result.Report;
        _features.ShowUnsaved(doc, report);
        Close();
    }

    private void Cancel() => Close();
}
