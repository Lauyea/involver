using DataAccess.Models.ContentListModel;
using DataAccess.Models.Recommendation;

namespace Involver.Services.ContentLists;

/// <summary>
/// 清單操作的結果種類
/// </summary>
public enum ContentListCommandStatus
{
    /// <summary>
    /// 成功
    /// </summary>
    Succeeded,

    /// <summary>
    /// 找不到清單、清單項目或作品；私人清單對其他人也視為找不到
    /// </summary>
    NotFound,

    /// <summary>
    /// 不是清單的擁有者（公開清單）
    /// </summary>
    Forbidden,

    /// <summary>
    /// 輸入不正確，或這種清單不能做這個操作（例如刪除稍後觀看）
    /// </summary>
    Invalid,

    /// <summary>
    /// 清單的數量已達上限
    /// </summary>
    LimitReached,
}

/// <summary>
/// 清單操作的結果
/// </summary>
/// <param name="Status">結果種類</param>
/// <param name="Error">給使用者看的錯誤訊息</param>
/// <param name="Id">新增的清單或清單項目 ID</param>
/// <param name="Count">影響的筆數（例如移除已觀看的作品數）</param>
/// <param name="ListId">作品所在的清單 ID（加入稍後觀看時，前端還不知道清單 ID）</param>
/// <param name="ItemIds">移除的清單項目 ID（移除已觀看時，前端用來移除畫面上的作品並提供復原）</param>
public sealed record ContentListCommandResult(
    ContentListCommandStatus Status,
    string Error = null,
    int? Id = null,
    int Count = 0,
    int? ListId = null,
    IReadOnlyList<int> ItemIds = null)
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => Status == ContentListCommandStatus.Succeeded;

    /// <summary>
    /// 成功
    /// </summary>
    /// <param name="id">新增的 ID</param>
    /// <param name="count">影響的筆數</param>
    /// <returns>結果</returns>
    public static ContentListCommandResult Ok(int? id = null, int count = 0) => new(ContentListCommandStatus.Succeeded, null, id, count);

    /// <summary>
    /// 找不到
    /// </summary>
    /// <returns>結果</returns>
    public static ContentListCommandResult NotFound() => new(ContentListCommandStatus.NotFound, "找不到這個清單或作品");

    /// <summary>
    /// 清單的數量已達上限
    /// </summary>
    /// <param name="error">給使用者看的錯誤訊息</param>
    /// <returns>結果</returns>
    public static ContentListCommandResult LimitReached(string error) => new(ContentListCommandStatus.LimitReached, error);

    /// <summary>
    /// 不是擁有者
    /// </summary>
    /// <returns>結果</returns>
    public static ContentListCommandResult Forbidden() => new(ContentListCommandStatus.Forbidden, "只有清單的擁有者可以修改");

    /// <summary>
    /// 輸入不正確
    /// </summary>
    /// <param name="error">錯誤訊息</param>
    /// <returns>結果</returns>
    public static ContentListCommandResult Invalid(string error) => new(ContentListCommandStatus.Invalid, error);
}

/// <summary>
/// 新增或修改自訂清單的輸入
/// </summary>
public class ContentListInput
{
    /// <summary>
    /// 清單名稱
    /// </summary>
    public string Title { get; set; }

    /// <summary>
    /// 說明（純文字，選填）
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// 公開設定；沒有指定時為私人
    /// </summary>
    public ContentListVisibility Visibility { get; set; } = ContentListVisibility.Private;
}

/// <summary>
/// 清單的摘要（我的清單、個人頁的公開清單）
/// </summary>
public sealed class ContentListSummary
{
    /// <summary>
    /// 清單 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 種類
    /// </summary>
    public ContentListKind Kind { get; init; }

    /// <summary>
    /// 名稱
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 說明
    /// </summary>
    public string Description { get; init; }

    /// <summary>
    /// 公開設定
    /// </summary>
    public ContentListVisibility Visibility { get; init; }

    /// <summary>
    /// 還能閱讀的作品數
    /// </summary>
    public int WorkCount { get; init; }

    /// <summary>
    /// 最後更新時間
    /// </summary>
    public DateTime UpdateTime { get; init; }
}

/// <summary>
/// 「我的清單」頁
/// </summary>
public sealed class MyListsOverview
{
    /// <summary>
    /// 稍後觀看的清單 ID；還沒使用過時為 null
    /// </summary>
    public int? WatchLaterId { get; init; }

    /// <summary>
    /// 稍後觀看裡還能閱讀的作品數
    /// </summary>
    public int WatchLaterCount { get; init; }

    /// <summary>
    /// 喜歡的作品中還能閱讀的數量
    /// </summary>
    public int LikedCount { get; init; }

    /// <summary>
    /// 自訂清單，最近更新的在前
    /// </summary>
    public IReadOnlyList<ContentListSummary> Lists { get; init; } = [];

    /// <summary>
    /// 還能復原的已刪除清單，最近刪除的在前
    /// </summary>
    public IReadOnlyList<DeletedContentListSummary> RecentlyDeleted { get; init; } = [];
}

/// <summary>
/// 已刪除、還能復原的清單（「我的清單」的「最近刪除」）
/// </summary>
public sealed class DeletedContentListSummary
{
    /// <summary>
    /// 清單 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 名稱
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 公開設定（復原後沿用）
    /// </summary>
    public ContentListVisibility Visibility { get; init; }

    /// <summary>
    /// 還能閱讀的作品數
    /// </summary>
    public int WorkCount { get; init; }

    /// <summary>
    /// 刪除時間（已刪除清單的 UpdateTime）
    /// </summary>
    public DateTime DeletedTime { get; init; }

    /// <summary>
    /// 復原期限：超過這個時間就不能復原
    /// </summary>
    public DateTime RestoreDeadline => DeletedTime.AddDays(DataAccess.Common.Parameters.ContentListRestoreDays);
}

/// <summary>
/// 清單或「喜歡的內容」裡的一部作品
/// </summary>
public sealed class ContentListWork
{
    /// <summary>
    /// 清單項目 ID；「喜歡的內容」為 null
    /// </summary>
    public int? ItemId { get; init; }

    /// <summary>
    /// 作品類型
    /// </summary>
    public RecommendationContentType Type { get; init; }

    /// <summary>
    /// 作品 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 標題
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 作者 ProfileID
    /// </summary>
    public string AuthorId { get; init; }

    /// <summary>
    /// 作者用戶名
    /// </summary>
    public string AuthorName { get; init; }

    /// <summary>
    /// 觀看數
    /// </summary>
    public int TotalViews { get; init; }

    /// <summary>
    /// 加入清單或按喜歡的時間
    /// </summary>
    public DateTime AddedTime { get; init; }

    /// <summary>
    /// 作品頁的路徑
    /// </summary>
    public string Page => Type == RecommendationContentType.Novel ? "/Novels/Details" : "/Articles/Details";
}

/// <summary>
/// 清單頁
/// </summary>
public sealed class ContentListPage
{
    /// <summary>
    /// 清單 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 種類
    /// </summary>
    public ContentListKind Kind { get; init; }

    /// <summary>
    /// 名稱
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 說明
    /// </summary>
    public string Description { get; init; }

    /// <summary>
    /// 公開設定
    /// </summary>
    public ContentListVisibility Visibility { get; init; }

    /// <summary>
    /// 擁有者 ProfileID
    /// </summary>
    public string OwnerId { get; init; }

    /// <summary>
    /// 擁有者用戶名
    /// </summary>
    public string OwnerName { get; init; }

    /// <summary>
    /// 瀏覽者是否為擁有者
    /// </summary>
    public bool IsOwner { get; init; }

    /// <summary>
    /// 最後更新時間
    /// </summary>
    public DateTime UpdateTime { get; init; }

    /// <summary>
    /// 依順序排列、還能閱讀的作品
    /// </summary>
    public IReadOnlyList<ContentListWork> Works { get; init; } = [];

    /// <summary>
    /// 已刪除或被封鎖、不再顯示的作品數
    /// </summary>
    public int UnavailableCount { get; init; }
}

/// <summary>
/// 「喜歡的內容」頁
/// </summary>
public sealed class LikedWorksPage
{
    /// <summary>
    /// 還能閱讀的作品，最近喜歡的在前
    /// </summary>
    public IReadOnlyList<ContentListWork> Works { get; init; } = [];

    /// <summary>
    /// 已刪除或被封鎖、不再顯示的作品數
    /// </summary>
    public int UnavailableCount { get; init; }
}

/// <summary>
/// 「加入清單」對話框的一個清單：這部作品是否已經在裡面
/// </summary>
/// <param name="ListId">清單 ID；稍後觀看還沒建立時為 null</param>
/// <param name="Kind">種類</param>
/// <param name="Title">名稱</param>
/// <param name="Visibility">公開設定</param>
/// <param name="ItemId">作品在這個清單的項目 ID；不在清單裡時為 null</param>
public sealed record ContentListMembership(
    int? ListId,
    ContentListKind Kind,
    string Title,
    ContentListVisibility Visibility,
    int? ItemId);
