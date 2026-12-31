using System.Security.Claims;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Mvc.Controllers;

namespace Involver.Common;

/// <summary>
/// 會員寫入 API 的分組，每組各自計算次數
/// </summary>
public enum MemberWriteGroup
{
    /// <summary>
    /// 沒有另外標記的寫入：按讚、追蹤、投票、編輯、刪除、清單排序等
    /// </summary>
    General,

    /// <summary>
    /// 新增會留在資料庫的內容：評論、留言、投票、清單
    /// </summary>
    Publish,

    /// <summary>
    /// 閱讀時送出的紀錄：觀看、讀到結尾、分享
    /// </summary>
    Reading,

    /// <summary>
    /// 首頁卡片的曝光與點擊
    /// </summary>
    Feed,
}

/// <summary>
/// 指定寫入 API 屬於哪一組（<see cref="MemberWriteLimiter"/>）；沒有標的是 <see cref="MemberWriteGroup.General"/>
/// </summary>
/// <param name="group">分組</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MemberWriteGroupAttribute(MemberWriteGroup group) : Attribute
{
    /// <summary>
    /// 分組
    /// </summary>
    public MemberWriteGroup Group { get; } = group;
}

/// <summary>
/// 登入會員的寫入限流：每位會員在一段時間內能送出的寫入 API 請求有上限，用會員 ID 計算，共用網路的人不會互相影響。
/// 在 Program.cs 串進 <c>GlobalLimiter</c>，所以新增的 API 預設就會受限。
/// 不限制唯讀的方法（GET）、頁面表單（Razor Pages）與未登入的請求（由 <see cref="AnonymousRateLimiter"/> 限制）。
/// 次數存在記憶體，網站重新啟動後歸零
/// </summary>
public static class MemberWriteLimiter
{
    /// <summary>
    /// 設定值名稱：是否啟用，沒有設定時啟用（App Service 的應用程式設定寫成 <c>RateLimiting__MemberWritesEnabled</c>）。
    /// 緊急時可以關掉，不必重新部署
    /// </summary>
    public const string EnabledConfigKey = "RateLimiting:MemberWritesEnabled";

    /// <summary>
    /// 不限制的請求共用的分區名稱
    /// </summary>
    private const string UnlimitedPartition = "unlimited";

    /// <summary>
    /// 每分鐘的上限
    /// </summary>
    /// <param name="group">分組</param>
    /// <returns>次數</returns>
    public static int GetPermitPerMinute(MemberWriteGroup group) => group switch
    {
        MemberWriteGroup.Publish => 20,
        MemberWriteGroup.Reading or MemberWriteGroup.Feed => 60,
        _ => AnonymousRateLimiter.DefaultPermitPerMinute,
    };

    /// <summary>
    /// 每天的上限。只有會一直增加資料的分組才有
    /// </summary>
    /// <param name="group">分組</param>
    /// <returns>次數；沒有上限時為 null</returns>
    public static int? GetPermitPerDay(MemberWriteGroup group) => group switch
    {
        // 一則評論的 HTML 最多約 128 KB，300 則約 40 MB，資料庫的上限是 500 MB
        MemberWriteGroup.Publish => 300,
        MemberWriteGroup.Reading => 1500,
        MemberWriteGroup.Feed => 300,
        _ => null,
    };

    /// <summary>
    /// 建立限流器：每分鐘與每天的上限各自計數
    /// </summary>
    /// <param name="enabled">是否啟用</param>
    /// <returns>依會員與分組分區的限流器</returns>
    public static PartitionedRateLimiter<HttpContext> Create(bool enabled) => PartitionedRateLimiter.CreateChained(
        CreateWindow(enabled, group => GetPermitPerMinute(group), TimeSpan.FromMinutes(1)),
        CreateWindow(enabled, GetPermitPerDay, TimeSpan.FromDays(1)));

    /// <summary>
    /// 建立一個時間窗的限流器。<see cref="Create"/> 以外只有測試使用：每分鐘的上限會先擋下，要單獨建立才測得到每天的上限
    /// </summary>
    /// <param name="enabled">是否啟用</param>
    /// <param name="getPermitLimit">各分組的次數；null 代表不限制</param>
    /// <param name="window">時間窗的長度</param>
    /// <returns>限流器</returns>
    public static PartitionedRateLimiter<HttpContext> CreateWindow(bool enabled, Func<MemberWriteGroup, int?> getPermitLimit, TimeSpan window) =>
        PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            if (!enabled || GetMemberWrite(httpContext) is not { } write || getPermitLimit(write.Group) is not { } permitLimit)
            {
                return RateLimitPartition.GetNoLimiter(UnlimitedPartition);
            }

            return RateLimitPartition.GetFixedWindowLimiter($"{write.Group}:{write.MemberId}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                QueueLimit = 0,
                Window = window,
            });
        });

    /// <summary>
    /// 判斷請求是不是會員的寫入 API
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <returns>會員 ID 與分組；不受限制的請求是 null</returns>
    private static (string MemberId, MemberWriteGroup Group)? GetMemberWrite(HttpContext httpContext)
    {
        var method = httpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method))
        {
            return null;
        }

        // 只有 API 是 controller，頁面表單是 Razor Pages
        var metadata = httpContext.GetEndpoint()?.Metadata;
        if (metadata?.GetMetadata<ControllerActionDescriptor>() is null
            || httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) is not { Length: > 0 } memberId)
        {
            return null;
        }

        return (memberId, metadata.GetMetadata<MemberWriteGroupAttribute>()?.Group ?? MemberWriteGroup.General);
    }
}
