using DataAccess.Models.AchievementModel;

namespace Involver.Services;

/// <summary>
/// 計算使用者在某個成就指標上的數值，數值 ≥ 成就門檻時解鎖
/// </summary>
public interface IAchievementMetricCalculator
{
    /// <summary>
    /// 計算指標的目前數值
    /// </summary>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="metric">指標</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>指標數值；不會自動解鎖的指標（<see cref="AchievementMetric.Manual"/>）為 0</returns>
    Task<long> GetValueAsync(string profileId, AchievementMetric metric, CancellationToken cancellationToken = default);
}
