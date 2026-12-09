namespace Involver.Services;

/// <summary>
/// 觀看數累加服務。
/// 觀看數以單一 SQL UPDATE 原子累加，不經過 EF 追蹤實體的「讀出、改值、存回」，避免併發瀏覽互相覆寫而掉計數。
/// 由 <see cref="IViewRecordService"/> 在前端回報觀看時呼叫
/// </summary>
public interface IViewCountService
{
    /// <summary>
    /// 累加創作的總觀看數與每日觀看數
    /// </summary>
    /// <param name="novelId">被觀看的創作 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task AddNovelViewAsync(int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 累加文章的總觀看數，並視需要累加每日觀看數
    /// </summary>
    /// <param name="articleId">被觀看的文章（含公告）ID</param>
    /// <param name="countDaily">是否一併累加每日觀看數</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task AddArticleViewAsync(int articleId, bool countDaily = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// 累加章節的觀看數
    /// </summary>
    /// <param name="episodeId">被觀看的章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task AddEpisodeViewAsync(int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 累加個人頁面的觀看數
    /// </summary>
    /// <param name="profileId">被觀看的個人頁面（會員 ID）</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task AddProfileViewAsync(string profileId, CancellationToken cancellationToken = default);
}
