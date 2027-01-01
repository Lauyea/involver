using Involver.Common;

using Microsoft.AspNetCore.Rewrite;

namespace Involver.Extensions;

/// <summary>
/// 網址轉址規則（www 轉到主網域、已搬移或刪除的頁面）
/// </summary>
public static class InvolverRewriteExtensions
{
    /// <summary>
    /// 建立全站的轉址規則。www.involver.tw 用 308 永久轉址到 involver.tw（路徑、查詢字串與 POST 方法會保留，localhost 不轉）；
    /// 已搬移或刪除的頁面、作品頁的舊網址，永久轉址到新網址（查詢字串會保留）
    /// </summary>
    /// <returns>轉址規則</returns>
    public static RewriteOptions CreateInvolverRewriteOptions()
    {
        return new RewriteOptions()
            .AddRedirectToNonWwwPermanent()
            .Add(new LegacyNovelDetailsRule())
            .AddRedirect("(?i)^StatisticalData(/Index)?/?$", "Admin/Users", StatusCodes.Status301MovedPermanently)
            .AddRedirect("(?i)^StatisticalData/Payments(/Index)?/?$", "Admin/Payments", StatusCodes.Status301MovedPermanently)
            .AddRedirect("(?i)^StatisticalData/Payments/Details/?$", "Admin/Payments/Details", StatusCodes.Status301MovedPermanently)
            .AddRedirect("(?i)^StatisticalData/ProfitSharings(/.*)?$", "Admin/Payouts", StatusCodes.Status301MovedPermanently)
            // 「關於 Involver」已刪除，內容由未登入首頁取代
            .AddRedirect("(?i)^Descriptions/AboutInvolver/?$", "/", StatusCodes.Status301MovedPermanently);
    }
}
