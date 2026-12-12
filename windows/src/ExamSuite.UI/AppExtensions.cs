using ExamSuite.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExamSuite.UI;

/// <summary>
/// Chỗ bản Admin gắn thêm vào khung app dùng chung (Đề mới, Mở để sửa…, nút Sửa, hỏi lưu khi thoát, khôi phục nháp), để
/// ExamSuite.UI không tham chiếu phần Soạn đề (ADR 0003). Bản Học viên không truyền gì.
/// </summary>
public interface IAppExtensions
{
    /// <summary>Gọi một lần sau khi cửa sổ Thư viện đã hiện (hỏi khôi phục nháp…).</summary>
    Task AttachAsync(AppShell shell);

    /// <summary>Mục thêm vào menu Tệp, ngay sau Thêm đề….</summary>
    IEnumerable<MenuFlyoutItemBase> FileMenuItems();

    /// <summary>Nút thêm vào thanh công cụ của Thư viện, cạnh Thêm đề….</summary>
    IEnumerable<UIElement> ToolbarButtons();

    /// <summary>Nút và mục menu thêm vào một dòng đề.</summary>
    void AddRowActions(LibraryItem item, Panel actions, MenuFlyout flyout);

    /// <summary>Phím tắt thêm vào cửa sổ Thư viện; <paramref name="selected"/> trả đề đang chọn.</summary>
    void AddAccelerators(UIElement root, Func<LibraryItem?> selected);

    /// <summary>Còn cửa sổ có thay đổi chưa lưu.</summary>
    bool HasUnsavedWork { get; }

    /// <summary>Hỏi lưu từng cửa sổ có thay đổi; <c>false</c> nếu người dùng huỷ thoát.</summary>
    Task<bool> ConfirmExitAsync();

    /// <summary>App thoát: đóng mọi cửa sổ của bản Admin (không hỏi nữa).</summary>
    void CloseAll();
}
