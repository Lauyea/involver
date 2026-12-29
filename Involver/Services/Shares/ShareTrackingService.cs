using System.Security.Cryptography;
using System.Text;

using DataAccess.Data;
using DataAccess.Models.ShareModel;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Shares;

/// <summary>
/// 分享的目標：內容（小說、章節、文章），分享章節時可以指定其中一場投票
/// </summary>
/// <param name="ContentType">內容類型</param>
/// <param name="ContentId">內容 ID</param>
/// <param name="VotingId">章節裡的投票 ID；沒有時為 null</param>
public readonly record struct ShareTarget(ShareContentType ContentType, int ContentId, int? VotingId);

/// <summary>
/// Issue #298：記錄分享與從分享連結進來的讀者，作為飛輪分享圈的指標。
/// 不記錄分享者是誰，分享不給獎勵；進來的讀者用雜湊去除重複
/// </summary>
public class ShareTrackingService(ApplicationDbContext context, TimeProvider timeProvider, IConfiguration configuration)
{
    /// <summary>
    /// 分享連結的來源參數：網址帶 <c>?ref=share</c> 的造訪才算分享帶進的讀者
    /// </summary>
    public const string RefQueryValue = "share";

    /// <summary>
    /// 訪客雜湊的金鑰設定（App Service 的應用程式設定 <c>Shares__VisitorHashKey</c>）。
    /// 有設定時用 HMAC-SHA256，拿到資料庫也無法用窮舉 IPv4 或會員 ID 反推訪客；沒設定時退回 SHA-256（只適合開發環境）
    /// </summary>
    public const string VisitorHashKeySetting = "Shares:VisitorHashKey";

    /// <summary>
    /// 取不到來源 IP 時 <c>AnonymousRateLimiter.GetClientKey</c> 回傳的值；所有這類訪客會變成同一位，所以不記錄
    /// </summary>
    private const string UnknownClientKey = "unknown";

    /// <summary>
    /// User-Agent 含有這些字（不分大小寫）就當成爬蟲或預覽卡的抓取程式，不算讀者。
    /// 社群預覽（facebookexternalhit、Twitterbot、Discordbot；LINE 的預覽也帶 facebookexternalhit）抓的就是帶 <c>?ref=share</c> 的網址。
    /// 不要加 <c>Line/</c>：LINE 內建瀏覽器的真人讀者也有這個字
    /// </summary>
    private static readonly string[] BotMarkers =
    [
        "bot", "crawl", "spider", "slurp", "facebookexternalhit", "embedly", "headless",
        "python", "curl", "wget", "httpclient", "java/", "go-http", "okhttp", "node-fetch", "axios", "scrapy",
    ];

    /// <summary>
    /// 記錄一次分享。內容不存在、已刪除、被封鎖或還沒發布，或投票不在這個章節時不記錄
    /// </summary>
    /// <param name="target">分享的目標</param>
    /// <param name="method">分享的方式</param>
    /// <param name="isMember">分享時是否已登入</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有記錄時為 true</returns>
    public async Task<bool> RecordShareAsync(ShareTarget target, ShareMethod method, bool isMember, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(method) || !await IsShareableAsync(target, cancellationToken))
        {
            return false;
        }

        context.ShareEvents.Add(new ShareEvent
        {
            ContentType = target.ContentType,
            ContentId = target.ContentId,
            VotingId = target.VotingId,
            Method = method,
            IsMember = isMember,
            SharedAt = timeProvider.GetUtcNow().UtcDateTime,
        });
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// 記錄一位從分享連結進來的讀者。同一個訪客對同一份內容只記一次；內容不能分享時不記錄
    /// </summary>
    /// <param name="target">進來看的內容</param>
    /// <param name="visitorKey">
    /// 訪客的識別，只存雜湊：會員用會員 ID；未登入用來源 IP（IPv6 取前 64 位元，見 <c>AnonymousRateLimiter.GetClientKey</c>）。
    /// 未登入不發訪客 cookie，因為網站對非必要 cookie 要先取得同意，而分享進來的新讀者大多還沒同意
    /// </param>
    /// <param name="isMember">是否已登入</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這次有新增紀錄時為 true；重複或不記錄時為 false</returns>
    public async Task<bool> RecordVisitAsync(ShareTarget target, string visitorKey, bool isMember, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(visitorKey) || (!isMember && visitorKey == UnknownClientKey))
        {
            return false;
        }

        if (!await IsShareableAsync(target, cancellationToken))
        {
            // 錨點的投票已經刪除或不在這個章節時，讀者仍是從分享連結進來的：不記投票，只記章節
            if (target.VotingId == null || !await IsShareableAsync(target with { VotingId = null }, cancellationToken))
            {
                return false;
            }

            target = target with { VotingId = null };
        }

        var visitorHash = HashVisitor(visitorKey, isMember, configuration[VisitorHashKeySetting]);
        var exists = await context.ShareVisits
            .AnyAsync(v => v.VisitorHash == visitorHash && v.ContentType == target.ContentType && v.ContentId == target.ContentId, cancellationToken);
        if (exists)
        {
            return false;
        }

        var visit = new ShareVisit
        {
            ContentType = target.ContentType,
            ContentId = target.ContentId,
            VotingId = target.VotingId,
            VisitorHash = visitorHash,
            IsMember = isMember,
            VisitedAt = timeProvider.GetUtcNow().UtcDateTime,
        };
        context.ShareVisits.Add(visit);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            // 同一個訪客同時送出兩次：唯一索引擋下第二筆，當成重複
            context.Entry(visit).State = EntityState.Detached;
            return false;
        }
    }

    /// <summary>
    /// User-Agent 是否像爬蟲、預覽卡抓取程式或命令列工具（沒有 User-Agent 也算）
    /// </summary>
    /// <param name="userAgent">request 的 User-Agent</param>
    /// <returns>像爬蟲時為 true</returns>
    public static bool IsLikelyBot(string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return true;
        }

        // 手機品牌 Cubot 的 User-Agent 含有「CUBOT」，不是爬蟲
        var normalized = userAgent.Replace("cubot", string.Empty, StringComparison.OrdinalIgnoreCase);
        return BotMarkers.Any(marker => normalized.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 訪客識別的雜湊（十六進位小寫）。會員與未登入訪客加上不同的前綴，不會撞在一起。
    /// 有金鑰時用 HMAC-SHA256，沒有金鑰就無法用窮舉 IPv4 或會員 ID 反推；沒有金鑰時用 SHA-256，可以被窮舉反推，只適合開發環境
    /// </summary>
    /// <param name="visitorKey">會員 ID 或未登入訪客的來源 IP</param>
    /// <param name="isMember">是否為會員</param>
    /// <param name="secret">雜湊金鑰（<see cref="VisitorHashKeySetting"/>）；沒有時為 null</param>
    /// <returns>64 個字元的雜湊</returns>
    public static string HashVisitor(string visitorKey, bool isMember, string secret = null)
    {
        var data = Encoding.UTF8.GetBytes($"{(isMember ? "member" : "visitor")}:{visitorKey}");
        var bytes = string.IsNullOrEmpty(secret)
            ? SHA256.HashData(data)
            : HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), data);
        return Convert.ToHexStringLower(bytes);
    }

    /// <summary>
    /// 內容是否存在而且公開（沒有刪除、沒有被封鎖、章節已經發布）；指定投票時，投票要在這個章節
    /// </summary>
    /// <param name="target">分享的目標</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以分享時為 true</returns>
    private async Task<bool> IsShareableAsync(ShareTarget target, CancellationToken cancellationToken)
    {
        if (target.ContentId <= 0)
        {
            return false;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        switch (target.ContentType)
        {
            case ShareContentType.Novel:
                return target.VotingId == null && await context.Novels
                    .WhereReadable(ContentViewer.Anonymous)
                    .AnyAsync(n => n.NovelID == target.ContentId, cancellationToken);
            case ShareContentType.Article:
                return target.VotingId == null && await context.Articles
                    .WhereReadable(ContentViewer.Anonymous)
                    .AnyAsync(a => a.ArticleID == target.ContentId, cancellationToken);
            case ShareContentType.Episode:
                var published = await context.Episodes
                    .WhereReadable(ContentViewer.Anonymous, nowUtc)
                    .AnyAsync(e => e.EpisodeID == target.ContentId, cancellationToken);
                if (!published)
                {
                    return false;
                }

                return target.VotingId == null || await context.Votings
                    .AnyAsync(v => v.VotingID == target.VotingId && v.EpisodeID == target.ContentId, cancellationToken);
            default:
                return false;
        }
    }
}
