using DataAccess.Models.Recommendation;

namespace Involver.Services;

/// <summary>
/// 系列與續作（Issue #241）：作者把作品歸入系列、設定前作，讀者看到系列與前作／續作導覽
/// </summary>
public interface ISeriesService
{
    /// <summary>
    /// 新增、編輯頁的系列與前作選項
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="ownerId">作品的作者（管理員編輯別人的作品時是作者，不是管理員）</param>
    /// <param name="workId">作品 ID；新作品為 null</param>
    /// <param name="input">目前的值</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>欄位的選項與目前的值</returns>
    Task<SeriesFieldsViewModel> GetFieldsAsync(
        RecommendationContentType type,
        string ownerId,
        int? workId,
        SeriesFieldsInput input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 檢查送出的系列與前作。新增系列時只加入 DbContext，由呼叫端和作品一起存檔
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="ownerId">作品的作者</param>
    /// <param name="workId">作品 ID；新作品為 null</param>
    /// <param name="input">送出的值</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>檢查結果</returns>
    Task<SeriesAssignmentResult> ResolveAsync(
        RecommendationContentType type,
        string ownerId,
        int? workId,
        SeriesFieldsInput input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 作品頁的系列連結、續作串位置、前作與續作、同系列的其他作品
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列與續作資訊；作品不存在時為空的資訊</returns>
    Task<WorkSeriesInfo> GetWorkInfoAsync(RecommendationContentType type, int workId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 列表卡片的「第 N 部」：只回傳續作串至少有兩部看得到的作品
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="ids">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>作品 ID → 位置（從 1 開始）</returns>
    Task<Dictionary<int, int>> GetChainPositionsAsync(RecommendationContentType type, IEnumerable<int> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// 系列頁
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="includeBlocked">是否包含被封鎖的作品（作者本人在創作者中心）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列頁資料；系列不存在或已刪除時為 null</returns>
    Task<SeriesPageData> GetSeriesPageAsync(int seriesId, bool includeBlocked = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者的系列，依最後更新時間排序
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="onlyWithWorks">只列出有作品的系列（個人頁）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>系列</returns>
    Task<List<SeriesSummary>> GetAuthorSeriesAsync(string ownerId, bool onlyWithWorks = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者還沒有系列的作品（創作者中心「加入既有作品」）
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>作品連結，小說在前</returns>
    Task<List<WorkLink>> GetUnassignedWorksAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 新增系列
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="title">名稱</param>
    /// <param name="description">說明</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果；成功時帶新的系列 ID</returns>
    Task<SeriesCommandResult> CreateAsync(string ownerId, string title, string description, CancellationToken cancellationToken = default);

    /// <summary>
    /// 修改系列名稱與說明
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="title">名稱</param>
    /// <param name="description">說明</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<SeriesCommandResult> UpdateAsync(string ownerId, int seriesId, string title, string description, CancellationToken cancellationToken = default);

    /// <summary>
    /// 刪除系列：系列標記刪除，作品解除系列，作品本身與續作關係不受影響
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<SeriesCommandResult> DeleteAsync(string ownerId, int seriesId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 把作者自己的作品加入系列。已經在別的系列的作品會移過來
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="novelIds">小說 ID</param>
    /// <param name="articleIds">文章 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<SeriesCommandResult> AddWorksAsync(
        string ownerId,
        int seriesId,
        IEnumerable<int> novelIds,
        IEnumerable<int> articleIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 把作品移出系列
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<SeriesCommandResult> RemoveWorkAsync(
        string ownerId,
        int seriesId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default);
}
