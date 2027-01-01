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
        /// 解鎖了新手成就時，會接著評估全收集成就。管理者撤回過的成就不再解鎖。
        /// </summary>
        /// <param name="profileId">使用者 ID；未登入時為 null（不做任何事）</param>
        /// <param name="metrics">這次有變動、需要評估的指標</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次新解鎖的成就通知。替別人評估時（例如被按讚的作者），呼叫端不要把通知顯示給目前的使用者</returns>
        Task<List<Toast>> EvaluateAsync(string? profileId, IReadOnlyCollection<AchievementMetric> metrics, CancellationToken cancellationToken = default);

        /// <summary>
        /// 管理員手動頒發成就（不看條件，停發的成就也可以頒發）。撤回過的成就會恢復原本的紀錄；領過的虛擬 In 幣不重複發放
        /// </summary>
        /// <param name="profileId">使用者 ID</param>
        /// <param name="achievementId">成就 ID</param>
        /// <param name="withReward">是否發放虛擬 In 幣</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>解鎖通知；使用者或成就不存在、已經取得時為 null</returns>
        Task<Toast?> GrantAsync(string profileId, int achievementId, bool withReward, CancellationToken cancellationToken = default);

        /// <summary>
        /// 補發：評估所有可以補發的指標（不含管理員頒發與登入當下的指標），解鎖已經符合條件、還沒取得的成就。管理者撤回過的不補發。
        /// 新增成就、調整門檻或改版重新評估時使用
        /// </summary>
        /// <param name="profileId">使用者 ID</param>
        /// <param name="achievementIds">只補發這些成就；null 時補發全部</param>
        /// <param name="withReward">是否發放虛擬 In 幣</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次新解鎖的成就通知</returns>
        Task<List<Toast>> BackfillAsync(string profileId, IReadOnlyCollection<int>? achievementIds, bool withReward, CancellationToken cancellationToken = default);
    }
}
