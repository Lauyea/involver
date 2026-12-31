using DataAccess.Models.Recommendation;

using Involver.Common;

namespace Involver.Services.ContentLists;

/// <summary>
/// 清單與喜歡（Issue #286）：稍後觀看、自訂清單、喜歡的內容。
/// 清單只有擁有者能修改；私人清單只有擁有者看得到，對其他人一律視為不存在
/// </summary>
public interface IContentListService
{
    /// <summary>
    /// 會員的稍後觀看 ID；還沒使用過時為 null
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單 ID</returns>
    Task<int?> GetWatchLaterIdAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 會員的稍後觀看 ID，第一次使用時建立
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單 ID</returns>
    Task<int> GetOrCreateWatchLaterIdAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 把作品加入稍後觀看；作品能加入時才建立稍後觀看
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果，Id 為清單項目 ID、ListId 為稍後觀看的清單 ID；作品不能加入時為 NotFound</returns>
    Task<ContentListCommandResult> AddWatchLaterItemAsync(
        string profileId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 新增自訂清單
    /// </summary>
    /// <param name="ownerId">擁有者</param>
    /// <param name="input">名稱、說明與公開設定</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；成功時帶新的清單 ID</returns>
    Task<ContentListCommandResult> CreateAsync(string ownerId, ContentListInput input, CancellationToken cancellationToken = default);

    /// <summary>
    /// 修改自訂清單的名稱、說明與公開設定；稍後觀看不能修改
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="input">名稱、說明與公開設定</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<ContentListCommandResult> UpdateAsync(string ownerId, int listId, ContentListInput input, CancellationToken cancellationToken = default);

    /// <summary>
    /// 刪除自訂清單（軟刪除，保留清單裡的作品，期限內可以復原）；稍後觀看不能刪除。
    /// 同時清除這位會員已經超過復原期限的清單裡的作品
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<ContentListCommandResult> DeleteAsync(string ownerId, int listId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 復原自己在 <see cref="DataAccess.Common.Parameters.ContentListRestoreDays"/> 天內刪除的自訂清單，
    /// 清單裡的作品、順序與公開設定都恢復原狀。已經復原過時視為成功
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；不是自己的清單、稍後觀看或超過期限時為 NotFound</returns>
    Task<ContentListCommandResult> RestoreAsync(string ownerId, int listId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 把作品加入清單，排在最後。已經在清單裡時視為成功
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；成功時帶清單項目 ID</returns>
    Task<ContentListCommandResult> AddItemAsync(
        string ownerId,
        int listId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 把作品移出清單。項目已經不在時視為成功
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="itemId">清單項目 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<ContentListCommandResult> RemoveItemAsync(string ownerId, int listId, int itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 調整順序：送來的項目依序排在前面，沒送到的（例如期間剛加入的）依原本的順序接在後面
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="itemIds">新的順序</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<ContentListCommandResult> ReorderAsync(string ownerId, int listId, IReadOnlyList<int> itemIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 稍後觀看的「移除已觀看」：移除加入之後看過的作品（文章或作品頁、小說的任何一集）
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；Count 為移除的作品數，ItemIds 為移除的清單項目 ID</returns>
    Task<ContentListCommandResult> RemoveWatchedAsync(string ownerId, int listId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 喜歡一部作品。已經喜歡時視為成功
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；作品不存在、已刪除、被封鎖或是公告與意見回饋時為 NotFound</returns>
    Task<ContentListCommandResult> LikeAsync(string profileId, RecommendationContentType type, int workId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取消喜歡。本來就沒有喜歡時視為成功
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<ContentListCommandResult> UnlikeAsync(string profileId, RecommendationContentType type, int workId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 是否喜歡這部作品
    /// </summary>
    /// <param name="profileId">會員；未登入為 null</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>是否喜歡</returns>
    Task<bool> IsLikedAsync(string profileId, RecommendationContentType type, int workId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 「加入清單」對話框：稍後觀看在最前面（還沒建立也列出），接著是自訂清單，並標出作品是否已經在裡面
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單</returns>
    Task<List<ContentListMembership>> GetMembershipsAsync(
        string ownerId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 「我的清單」頁：稍後觀看、喜歡的內容的數量、自訂清單與最近刪除（還能復原）的清單
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>總覽</returns>
    Task<MyListsOverview> GetOverviewAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 清單頁
    /// </summary>
    /// <param name="listId">清單 ID</param>
    /// <param name="viewerId">瀏覽者；未登入為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單頁資料；清單不存在、已刪除，或是別人的私人清單時為 null</returns>
    Task<ContentListPage> GetListPageAsync(int listId, string viewerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 「喜歡的內容」頁
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>喜歡的作品</returns>
    Task<LikedWorksPage> GetLikedAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 會員的公開清單（個人頁的「清單」分頁），最近更新的在前，一頁 <see cref="ContentListService.PublicListPageSize"/> 個
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="pageIndex">頁碼（從 1 開始）；超出範圍時改成最接近的有效頁碼</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>一頁公開清單</returns>
    Task<PaginatedList<ContentListSummary>> GetPublicListsAsync(string profileId, int pageIndex, CancellationToken cancellationToken = default);
}
