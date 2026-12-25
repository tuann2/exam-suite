using ExamSuite.UI.Infrastructure;
using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;

namespace ExamSuite.Admin;

/// <summary>Hộp chọn file của Windows cho Soạn đề (gắn với cửa sổ chủ; app không đóng gói cần InitializeWithWindow).</summary>
public static class AdminPickers
{
    public static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".heic"];
    public static readonly string[] ImportExtensions = [".txt", ".docx", ".vce", ".oef"];

    private static void Attach(object picker, Window owner) =>
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(owner));

    public static async Task<string?> PickImportFileAsync(Window owner)
    {
        if (PickerOverride.ChosenFile is { } chosen) return chosen;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var ext in ImportExtensions) picker.FileTypeFilter.Add(ext);
        Attach(picker, owner);
        var file = await picker.PickSingleFileAsync();
        return string.IsNullOrEmpty(file?.Path) ? null : file.Path;
    }

    public static async Task<string?> PickExamToEditAsync(Window owner)
    {
        if (PickerOverride.ChosenFile is { } chosen) return chosen;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".exam");
        Attach(picker, owner);
        var file = await picker.PickSingleFileAsync();
        return string.IsNullOrEmpty(file?.Path) ? null : file.Path;
    }

    public static async Task<string?> PickImageAsync(Window owner)
    {
        if (PickerOverride.ChosenFile is { } chosen) return chosen;
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary, ViewMode = PickerViewMode.Thumbnail };
        foreach (var ext in ImageExtensions) picker.FileTypeFilter.Add(ext);
        Attach(picker, owner);
        var file = await picker.PickSingleFileAsync();
        return string.IsNullOrEmpty(file?.Path) ? null : file.Path;
    }

    /// <summary>Lưu thành: chọn chỗ và tên file <c>.exam</c>; <c>null</c> nếu huỷ.</summary>
    public static async Task<string?> PickSaveLocationAsync(Window owner, string suggestedFileName)
    {
        if (PickerOverride.ChosenFile is { } chosen) return chosen;
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedFileName), DefaultFileExtension = ".exam" };
        picker.FileTypeChoices.Add(AdminLoc.S("Admin.ExamFileType"), [".exam"]);
        Attach(picker, owner);
        var file = await picker.PickSaveFileAsync();
        return string.IsNullOrEmpty(file?.Path) ? null : file.Path;
    }
}
