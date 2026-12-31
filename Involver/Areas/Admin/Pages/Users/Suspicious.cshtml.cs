using DataAccess.Data;
using DataAccess.Services.Abuse;

using Involver.Authorization.Admin;
using Involver.Services.Recommendations;

using Microsoft.AspNetCore.Authorization;

namespace Involver.Areas.Admin.Pages.Users;

/// <summary>
/// 可疑帳號（Issue #327）：短時間大量領成就獎勵、集中註冊、新帳號集中投票，以及未登入觀看集中的作品。
/// 開啟時計算；處理方式是到用戶詳細資料頁封鎖、撤銷投票，或到成就頁撤回成就
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="recommendationSettings">推薦設定（門檻）</param>
[Authorize(Policy = AdminPolicies.Users)]
public class SuspiciousModel(
    ApplicationDbContext context,
    IRecommendationSettingsService recommendationSettings) : AdminPageModel
{
    /// <summary>
    /// 異常名單
    /// </summary>
    public AbuseReport Report { get; private set; }

    /// <summary>
    /// 使用中的門檻
    /// </summary>
    public DataAccess.Services.Recommendations.RecommendationSettings Settings { get; private set; }

    /// <summary>
    /// 計算異常名單
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Settings = (await recommendationSettings.GetActiveAsync(cancellationToken)).Settings;
        Report = await new AbuseAnomalyDetector(context).DetectAsync(Settings, DateTime.UtcNow, DateTime.Now, cancellationToken);
    }
}
