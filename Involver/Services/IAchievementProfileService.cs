#nullable enable

using DataAccess.Models.AchievementModel;

using Involver.Models.ViewModels;

namespace Involver.Services;

/// <summary>
/// 前台的成就查詢：個人成就頁與大放送對話框。只回傳已解鎖的成就
/// </summary>
public interface IAchievementProfileService
{
    /// <summary>
    /// 對話框上最多顯示幾個成就
    /// </summary>
    const int GiveawayHighlightCount = 6;

    /// <summary>
    /// 頁首顯示幾個最稀有的成就
    /// </summary>
    const int RarestCount = 3;

    /// <summary>
    /// 取得使用者已解鎖的成就、稀有度與統計
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="category">只看這個分類；null 為全部</param>
    /// <param name="sort">排序方式</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成就頁的資料</returns>
    Task<ProfileAchievementsViewModel> GetUnlockedAsync(
        string profileId,
        AchievementCategory? category,
        AchievementSort sort,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 有未讀的大放送通知時，標記為已讀並回傳彙總；同一則只會回傳一次
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>彙總；沒有未讀的大放送或沒有任何成就時為 null</returns>
    Task<AchievementGiveawayViewModel?> TakePendingGiveawayAsync(string profileId, CancellationToken cancellationToken = default);
}
