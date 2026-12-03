using Involver.Services.ContentLists;

namespace Involver.Models.ViewModels.ContentLists;

/// <summary>
/// 清單頁與「喜歡的內容」的一列作品（_ContentListWorkItemPartial）
/// </summary>
public class ContentListWorkItemViewModel
{
    /// <summary>
    /// 作品
    /// </summary>
    public ContentListWork Work { get; init; }

    /// <summary>
    /// 是否顯示上移、下移、移出清單（清單的擁有者）
    /// </summary>
    public bool CanEdit { get; init; }

    /// <summary>
    /// 是否顯示取消喜歡（「喜歡的內容」）
    /// </summary>
    public bool CanUnlike { get; init; }
}
