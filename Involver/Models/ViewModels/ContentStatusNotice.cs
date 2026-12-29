namespace Involver.Models.ViewModels;

/// <summary>
/// 內容不公開的原因。只有作者與管理者看得到這種內容，詳情頁用它顯示提示並停用互動
/// </summary>
/// <param name="IsDeleted">已刪除（只有管理者看得到）</param>
/// <param name="IsBlocked">被封鎖（作者與管理者看得到）</param>
public sealed record ContentStatusNotice(bool IsDeleted, bool IsBlocked)
{
    /// <summary>
    /// 內容不公開：不能評論、投票、追蹤或 Involve
    /// </summary>
    public bool IsHidden => IsDeleted || IsBlocked;
}
