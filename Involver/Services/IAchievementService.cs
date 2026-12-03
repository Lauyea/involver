#nullable enable

using DataAccess.Models.AchievementModel;

using Involver.Common;

namespace Involver.Services
{
    /// <summary>
    /// 成就的評估與發放
    /// </summary>
    public interface IAchievementService
    {
        /// <summary>
        /// 評估指定指標的成就：解鎖啟用中、尚未取得、指標數值已達門檻的成就，並發放獎勵。
        /// 解鎖了新手成就時，會接著評估全收集成就。
        /// </summary>
        /// <param name="profileId">使用者 ID；未登入時為 null（不做任何事）</param>
        /// <param name="metrics">這次有變動、需要評估的指標</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次新解鎖的成就通知。替別人評估時（例如被按讚的作者），呼叫端不要把通知顯示給目前的使用者</returns>
        Task<List<Toast>> EvaluateAsync(string? profileId, IReadOnlyCollection<AchievementMetric> metrics, CancellationToken cancellationToken = default);
    }
}
