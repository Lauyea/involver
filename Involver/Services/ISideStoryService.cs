namespace Involver.Services;

/// <summary>
/// 主線與支線（Issue #340）：系列裡的小說分成主線、正典支線、IF／番外，支線可以掛到主線的章節
/// </summary>
public interface ISideStoryService
{
    /// <summary>
    /// 創作者中心「作品定位」頁的資料
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>表單資料；不是作者自己系列裡的小說時為 null</returns>
    Task<SeriesPlacementForm> GetPlacementFormAsync(string ownerId, int seriesId, int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 儲存小說的定位、支線狀態與掛載的主線章節。定位是主線時清除支線的設定
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="input">送出的值</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<SeriesPlacementResult> UpdatePlacementAsync(
        string ownerId,
        int seriesId,
        int novelId,
        SeriesPlacementInput input,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 主線章節末尾「這段時間發生的支線」：同系列、指定了這一章的支線（讀者看得到的）
    /// </summary>
    /// <param name="episodeId">主線章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>支線，依建立時間；這一章不是系列主線的章節時為空</returns>
    Task<List<SideStoryLink>> GetEpisodeSideStoriesAsync(int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 支線頁的劇透提醒與建議先讀到的主線章節
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>提醒；不是系列裡的支線時為 null</returns>
    Task<SideStoryNotice> GetNoticeAsync(int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 主線章節刪除時，把掛在這一章的支線的章節設回 null（文字說明保留）
    /// </summary>
    /// <param name="episodeId">被刪除的章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>更新的支線數</returns>
    Task<int> ClearAnchorsForEpisodeAsync(int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 小說刪除時，把掛在它任何一章的支線的章節設回 null（文字說明保留）
    /// </summary>
    /// <param name="novelId">被刪除的小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>更新的支線數</returns>
    Task<int> ClearAnchorsForNovelAsync(int novelId, CancellationToken cancellationToken = default);
}
