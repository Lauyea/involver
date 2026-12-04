#nullable enable

using System.Security.Claims;

using DataAccess.Services;

namespace Involver.Services;

/// <summary>
/// 取得使用者所在時區的 UTC 時差，讓「凌晨」這類成就看的是使用者自己的時鐘
/// </summary>
public interface IUserTimeZoneResolver
{
    /// <summary>
    /// 使用者在指定時間的 UTC 時差。只有正在瀏覽的使用者本人才知道瀏覽器的時區，其他情況一律用台灣時間（GMT+8）
    /// </summary>
    /// <param name="profileId">要計算的使用者</param>
    /// <param name="at">要換算的時間</param>
    /// <returns>UTC 時差</returns>
    TimeSpan GetUtcOffset(string profileId, DateTimeOffset at);
}

/// <summary>
/// 從瀏覽器寫入的 <see cref="CookieName"/> cookie（IANA 時區，例如 Asia/Taipei）取得時區，
/// 讀不到或不認得時用台灣時間
/// </summary>
public class UserTimeZoneResolver(IHttpContextAccessor httpContextAccessor) : IUserTimeZoneResolver
{
    /// <summary>
    /// site.js 寫入瀏覽器時區的 cookie 名稱
    /// </summary>
    public const string CookieName = "tz";

    /// <summary>
    /// 時區名稱的長度上限，超過就不查詢
    /// </summary>
    private const int MaxTimeZoneIdLength = 64;

    /// <inheritdoc />
    public TimeSpan GetUtcOffset(string profileId, DateTimeOffset at)
    {
        var httpContext = httpContextAccessor.HttpContext;

        // 評估別人的成就（例如讀者讀完時評估作者）時，cookie 是目前瀏覽者的，不能拿來用
        if (httpContext == null || httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) != profileId)
        {
            return EpisodePublishing.TaiwanOffset;
        }

        // site.js 用 encodeURIComponent 寫入（Asia%2FTaipei）；已經解碼過的值再解一次不會變
        var cookie = httpContext.Request.Cookies[CookieName];
        var timeZoneId = cookie == null ? null : Uri.UnescapeDataString(cookie);
        if (string.IsNullOrWhiteSpace(timeZoneId)
            || timeZoneId.Length > MaxTimeZoneIdLength
            || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var timeZone))
        {
            return EpisodePublishing.TaiwanOffset;
        }

        return timeZone.GetUtcOffset(at);
    }
}
