using System.Text.Json;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;

using Involver.Common;
using Involver.Extensions;
using Involver.Services;

using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Involver.Pages.Involvings;

/// <summary>
/// Involve 扣款並存檔之後的成就檢查，五個 Involve 動作共用。失敗只記錄：
/// 已經扣款，這時回報錯誤會讓讀者重送，再扣一次
/// </summary>
/// <param name="context">資料庫</param>
/// <param name="achievementService">成就服務</param>
/// <param name="logger">記錄失敗的 logger</param>
internal sealed class InvolveFollowUp(ApplicationDbContext context, IAchievementService achievementService, ILogger logger)
{
    /// <summary>
    /// 檢查贊助者與收到贊助的創作者的成就，贊助者解鎖的成就放進 TempData，轉址後顯示
    /// </summary>
    /// <param name="involving">已經存檔的 Involve 紀錄</param>
    /// <param name="creatorId">收到贊助的創作者</param>
    /// <param name="creatorMetrics">創作者要檢查的成就指標</param>
    /// <param name="tempData">頁面的 TempData</param>
    /// <param name="cancellationToken">取消權杖；呼叫端傳 <see cref="CancellationToken.None"/>，已經扣款，不因讀者離開而中斷</param>
    public async Task EvaluateAchievementsAsync(
        Involving involving,
        string creatorId,
        IReadOnlyCollection<AchievementMetric> creatorMetrics,
        ITempDataDictionary tempData,
        CancellationToken cancellationToken)
    {
        // In 幣是直接以 SQL 更新，追蹤中的實體仍是舊值；清掉之後，成就服務才會讀到最新的餘額
        context.ChangeTracker.Clear();

        await context.TryFollowUpAsync(logger, "Involver achievements", involving.InvolvingID, async token =>
        {
            var toasts = await achievementService.EvaluateAsync(
                involving.InvolverID,
                [.. AchievementTriggers.Sponsored, AchievementMetric.CreatorsFollowed, AchievementMetric.NovelsFollowed],
                token);
            if (toasts.Count > 0)
            {
                tempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
            }
        }, cancellationToken);

        // 收到贊助的作者也有成就；通知不顯示給贊助者
        await context.TryFollowUpAsync(logger, "Involved creator achievements", involving.InvolvingID,
            token => achievementService.EvaluateAsync(creatorId, creatorMetrics, token), cancellationToken);
    }
}