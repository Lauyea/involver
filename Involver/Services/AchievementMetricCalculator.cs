#nullable enable

using System.Globalization;
using System.Net;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.ArticleModel;
using DataAccess.Services;

using Involver.Extensions;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 依資料庫現有的紀錄計算成就指標。每個指標都能從歷史資料算出來，
/// 所以改版或補發時重新計算一次就能得到正確結果。
/// </summary>
/// <remarks>
/// 時間欄位分兩種：<c>Episode.PublishAt</c> 是 UTC，其餘（<c>UpdateTime</c>、<c>ReachedEndAt</c> 等）是伺服器本地時間。
/// 「除夕」「每週發表」以台灣時間判斷；「凌晨讀完章節」「凌晨發布章節」看使用者自己的時鐘（<see cref="IUserTimeZoneResolver"/>），取不到時也用台灣時間。
/// </remarks>
/// <param name="context">資料庫</param>
/// <param name="timeProvider">現在時間與伺服器時區</param>
/// <param name="userTimeZone">使用者的時區；沒有提供時一律用台灣時間</param>
public class AchievementMetricCalculator(ApplicationDbContext context, TimeProvider timeProvider, IUserTimeZoneResolver? userTimeZone = null) : IAchievementMetricCalculator
{
    /// <summary>
    /// 章節發布後多久內讀完算「首映」
    /// </summary>
    public static readonly TimeSpan SoonAfterPublishWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 台灣時間「凌晨」的起點（含）
    /// </summary>
    public const int LateNightStartHour = 2;

    /// <summary>
    /// 台灣時間「凌晨」的終點（不含）
    /// </summary>
    public const int LateNightEndHour = 5;

    /// <summary>
    /// 「短篇作品」的已發布章節數上限（含）
    /// </summary>
    public const int ShortNovelMaxEpisodes = 3;

    /// <summary>
    /// 計算除夕日期的起始年（網站開站前，不會有更早的紀錄）
    /// </summary>
    private const int LunarNewYearFirstYear = 2015;

    /// <inheritdoc />
    public async Task<long> GetValueAsync(string profileId, AchievementMetric metric, CancellationToken cancellationToken = default)
    {
        return metric switch
        {
            AchievementMetric.ProfileIntroduction => await context.Profiles
                .AnyAsync(p => p.ProfileID == profileId && p.Introduction != null && p.Introduction.Trim() != string.Empty, cancellationToken) ? 1 : 0,
            AchievementMetric.NovelsOpened => await CountNovelsOpenedAsync(profileId, cancellationToken),
            // 用會員的瀏覽紀錄（每篇一筆，一直保留），不用 Views：它是統計用的，每日排程只留 30 天
            AchievementMetric.ArticlesRead => await context.Set<ArticleViewer>()
                .CountAsync(v => v.ProfileID == profileId && v.Article!.Type == ArticleType.General, cancellationToken),
            AchievementMetric.EpisodesReadToEnd => await PublicReads()
                .CountAsync(r => r.ProfileId == profileId && r.ReachedEnd, cancellationToken),
            AchievementMetric.CompletedNovelsRead => await CountCompletedNovelsReadAsync(profileId, cancellationToken),
            // 從自己的閱讀紀錄出發，不掃描全站的分類與作品
            AchievementMetric.CategoriesRead => await PublicReads()
                .Where(r => r.ProfileId == profileId)
                .SelectMany(r => r.Episode!.Novel!.Tags!.Where(t => t.IsCategory))
                .Select(t => t.TagId)
                .Distinct()
                .CountAsync(cancellationToken),
            AchievementMetric.EpisodeReadSoonAfterPublish => await CountReadsSoonAfterPublishAsync(profileId, cancellationToken),
            AchievementMetric.EpisodeReadLateNight => await CountReadsLateNightAsync(profileId, cancellationToken),
            AchievementMetric.VotesCast => await VotesOnOthersWorks(profileId)
                .CountAsync(cancellationToken),
            AchievementMetric.CoinsSpentOnVotes => (long)await VotesOnOthersWorks(profileId)
                .SumAsync(v => v.Value, cancellationToken),
            // 投票與贊助都經過 CoinService.TrySpendAsync 累加，虛擬與實體 In 幣都算。
            // 只有累計的總額，分不出花在私人房間的部分；花掉的是自己的 In 幣，不能靠互刷增加
            AchievementMetric.CoinsSpent => (long)await context.Profiles
                .Where(p => p.ProfileID == profileId)
                .Select(p => p.UsedCoins)
                .FirstOrDefaultAsync(cancellationToken),
            AchievementMetric.CommentsPosted => await OwnComments(profileId)
                .CountAsync(cancellationToken),
            // 只算讚別人的留言與回覆，讚自己的不算（與 AgreesReceived 排除自己對稱）
            AchievementMetric.AgreesGiven => await CountAgreesGivenAsync(profileId, cancellationToken),
            AchievementMetric.AgreesReceived => await CountAgreesReceivedAsync(profileId, cancellationToken),
            AchievementMetric.MaxAgreesOnComment => await GetMaxAgreesOnCommentAsync(profileId, cancellationToken),
            AchievementMetric.FirstCommentOnEpisode => await OwnComments(profileId)
                .Where(c => c.EpisodeID != null)
                .Where(c => !context.Comments.Any(o => o.EpisodeID == c.EpisodeID && o.CommentID < c.CommentID))
                .CountAsync(cancellationToken),
            AchievementMetric.CreatorsFollowed => await context.Follows
                .CountAsync(f => f.FollowerID == profileId && f.ProfileID != null, cancellationToken),
            AchievementMetric.NovelsFollowed => await context.Follows
                .Where(f => f.FollowerID == profileId && f.NovelID != null)
                .WhereNovelNotPrivate(f => f.Novel!)
                .CountAsync(cancellationToken),
            AchievementMetric.DiceRolled => await OwnComments(profileId)
                .SumAsync(c => c.DiceRolledCount, cancellationToken),
            AchievementMetric.DiceCritical => await OwnComments(profileId)
                .SelectMany(c => c.Dices!)
                .CountAsync(d => d.Sides == 20 && d.Value == 20, cancellationToken),
            AchievementMetric.DiceFumble => await OwnComments(profileId)
                .SelectMany(c => c.Dices!)
                .CountAsync(d => d.Sides == 20 && d.Value == 1, cancellationToken),
            AchievementMetric.NovelsPublished => await OwnNovels(profileId)
                .CountAsync(cancellationToken),
            AchievementMetric.EpisodesPublished => await PublishedEpisodes(profileId)
                .CountAsync(cancellationToken),
            AchievementMetric.ArticlesPublished => await context.Articles
                .CountAsync(a => a.ProfileID == profileId && a.Type == ArticleType.General && !a.IsDeleted, cancellationToken),
            AchievementMetric.WordsPublished => await CountWordsPublishedAsync(profileId, cancellationToken),
            AchievementMetric.NovelsCompleted => await OwnNovels(profileId)
                .CountAsync(n => n.End, cancellationToken),
            AchievementMetric.SeriesCreated => await context.Series
                .CountAsync(s => s.ProfileId == profileId && !s.IsDeleted, cancellationToken),
            AchievementMetric.EpisodesScheduled => await context.Episodes
                .Where(e => e.OwnerID == profileId && e.IsScheduled && !e.IsDeleted)
                .WhereNovelNotPrivate(e => e.Novel!)
                .CountAsync(cancellationToken),
            AchievementMetric.TagsUsed => await OwnNovels(profileId)
                    .CountAsync(n => n.Tags!.Any(), cancellationToken)
                + await context.Articles
                    .CountAsync(a => a.ProfileID == profileId && !a.IsDeleted && a.Tags!.Any(), cancellationToken),
            AchievementMetric.VotingsHosted => await context.Votings
                .Where(v => v.OwnerID == profileId)
                .WhereNovelNotPrivate(v => v.Episode!.Novel!)
                .CountAsync(cancellationToken),
            AchievementMetric.WeeklyPublishStreak => GetLongestWeeklyStreak(await GetPublishTimesInTaiwanAsync(profileId, cancellationToken)),
            AchievementMetric.EpisodePublishedLateNight => (await GetPublishTimesAsync(profileId, UserUtcOffset(profileId), cancellationToken))
                .Count(IsLateNight),
            AchievementMetric.UniqueReaders => await PublicReads()
                .Where(r => r.ReachedEnd && r.Episode!.OwnerID == profileId && r.ProfileId != profileId)
                .Select(r => r.ProfileId)
                .Distinct()
                .CountAsync(cancellationToken),
            AchievementMetric.Followers => await context.Follows
                .Where(f => f.ProfileID == profileId && f.FollowerID != profileId)
                .Select(f => f.FollowerID)
                .Distinct()
                .CountAsync(cancellationToken),
            AchievementMetric.FeedbacksPosted => await context.Articles
                .CountAsync(a => a.ProfileID == profileId && a.Type == ArticleType.Feedback && !a.IsDeleted, cancellationToken),
            AchievementMetric.FeedbacksAccepted => await context.Articles
                .CountAsync(a => a.ProfileID == profileId && a.Type == ArticleType.Feedback && a.Accept == true, cancellationToken),
            AchievementMetric.CreatorsSponsored => await PublicInvolvings()
                .Where(i => i.InvolverID == profileId)
                .Select(i => i.ProfileID ?? (i.Novel != null ? i.Novel.ProfileID : i.Article!.ProfileID))
                .Where(creatorId => creatorId != null && creatorId != profileId)
                .Distinct()
                .CountAsync(cancellationToken),
            AchievementMetric.MonthlySponsor => await context.Follows
                    .Where(f => f.NovelID == null || f.Novel!.Visibility == NovelVisibility.Public)
                    .AnyAsync(f => f.FollowerID == profileId && (f.ProfileMonthlyInvolver || f.NovelMonthlyInvolver), cancellationToken)
                || await PublicInvolvings()
                    .AnyAsync(i => i.InvolverID == profileId && i.MonthlyValue > 0, cancellationToken) ? 1 : 0,
            AchievementMetric.SponsorshipsReceived => await PublicInvolvings()
                .CountAsync(i => i.InvolverID != profileId
                    && (i.ProfileID == profileId
                        || (i.Novel != null && i.Novel.ProfileID == profileId)
                        || (i.Article != null && i.Article.ProfileID == profileId)), cancellationToken),
            AchievementMetric.NovelCoinsReceived => await GetMaxNovelCoinsReceivedAsync(profileId, null, cancellationToken),
            AchievementMetric.ShortNovelCoinsReceived => await GetMaxNovelCoinsReceivedAsync(profileId, ShortNovelMaxEpisodes, cancellationToken),
            AchievementMetric.MembershipYears => await GetMembershipYearsAsync(profileId, cancellationToken),
            AchievementMetric.Professional => await context.Profiles
                .AnyAsync(p => p.ProfileID == profileId && p.Professional, cancellationToken) ? 1 : 0,
            AchievementMetric.BetaLogin => 1,
            AchievementMetric.LunarNewYearEve => await CountLunarNewYearEvePostsAsync(profileId, cancellationToken),
            AchievementMetric.AprilFools => TaiwanNow() is { Month: 4, Day: 1 } ? 1 : 0,
            AchievementMetric.StarterSet => await context.Set<ProfileAchievement>()
                .CountAsync(pa => pa.ProfileID == profileId
                    && pa.Achievement!.Category == AchievementCategory.Starter
                    && pa.Achievement.Metric != AchievementMetric.StarterSet, cancellationToken),
            _ => 0,
        };
    }

    /// <summary>
    /// 伺服器本地時間要加上多少分鐘才是台灣時間（伺服器在台灣時區時為 0）
    /// </summary>
    private double ServerLocalToTaiwanMinutes()
    {
        var serverOffset = timeProvider.LocalTimeZone.GetUtcOffset(timeProvider.GetUtcNow());
        return (EpisodePublishing.TaiwanOffset - serverOffset).TotalMinutes;
    }

    /// <summary>
    /// 使用者所在時區現在的 UTC 時差；取不到時為台灣時間
    /// </summary>
    /// <param name="profileId">使用者</param>
    private TimeSpan UserUtcOffset(string profileId) =>
        userTimeZone?.GetUtcOffset(profileId, timeProvider.GetUtcNow()) ?? EpisodePublishing.TaiwanOffset;

    /// <summary>
    /// 伺服器本地時間要加上多少分鐘才是使用者所在時區的時間
    /// </summary>
    /// <param name="profileId">使用者</param>
    private double ServerLocalToUserMinutes(string profileId) =>
        (UserUtcOffset(profileId) - timeProvider.LocalTimeZone.GetUtcOffset(timeProvider.GetUtcNow())).TotalMinutes;

    /// <summary>
    /// UTC 時間要加上多少分鐘才是伺服器本地時間
    /// </summary>
    private double UtcToServerLocalMinutes() =>
        timeProvider.LocalTimeZone.GetUtcOffset(timeProvider.GetUtcNow()).TotalMinutes;

    /// <summary>
    /// 現在的台灣時間
    /// </summary>
    private DateTime TaiwanNow() => EpisodePublishing.UtcToTaiwan(timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>
    /// 當地時間是否在凌晨
    /// </summary>
    private static bool IsLateNight(DateTime localTime) =>
        localTime.Hour >= LateNightStartHour && localTime.Hour < LateNightEndHour;

    // 私人房間（Issue #396）裡的活動都不計入成就：別人看不到，容易用分身帳號互刷。下面的查詢都先排除它。
    // 依作品目前的可見度計算，私人改公開後會開始計入。
    // 閱讀的指標例外，一律從 PublicReads 出發：依讀的當時是不是私人房間判斷，所以改成私人之前的公開閱讀照常計入，
    // 私人改公開後要重新讀過才計入（Issue #488）。觀看不必排除，因為私人房間不寫入 Views

    /// <summary>
    /// 在公開的作品裡的章節閱讀紀錄
    /// </summary>
    /// <returns>閱讀紀錄查詢</returns>
    private IQueryable<DataAccess.Models.Recommendation.EpisodeRead> PublicReads() =>
        context.EpisodeReads.Where(r => !r.IsPrivate);

    /// <summary>
    /// 這位會員的評論，不含私人房間裡的
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <returns>評論查詢</returns>
    private IQueryable<DataAccess.Models.Comment> OwnComments(string profileId) =>
        context.Comments
            .Where(c => c.ProfileID == profileId)
            .WhereNotPrivate();

    /// <summary>
    /// 這位會員在公開的作品裡的回覆
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <returns>回覆查詢</returns>
    private IQueryable<DataAccess.Models.Message> OwnMessages(string profileId) =>
        context.Messages
            .Where(m => m.ProfileID == profileId)
            .Where(m => context.Comments.WhereNotPrivate().Any(c => c.CommentID == m.CommentID));

    /// <summary>
    /// 這位作者沒有刪除的小說，不含私人房間
    /// </summary>
    /// <param name="profileId">作者</param>
    /// <returns>小說查詢</returns>
    private IQueryable<DataAccess.Models.NovelModel.Novel> OwnNovels(string profileId) =>
        context.Novels
            .Where(n => n.ProfileID == profileId && !n.IsDeleted)
            .WhereNotPrivate();

    /// <summary>
    /// 對象不是私人房間的 Involve 紀錄
    /// </summary>
    /// <returns>Involve 紀錄查詢</returns>
    private IQueryable<DataAccess.Models.Involving> PublicInvolvings() =>
        context.Involvings
            .Where(i => i.NovelID == null || i.Novel!.Visibility == NovelVisibility.Public);

    /// <summary>
    /// 這位作者已發布、沒有刪除的章節，不含私人房間的
    /// </summary>
    private IQueryable<DataAccess.Models.NovelModel.Episode> PublishedEpisodes(string profileId) =>
        context.Episodes
            .Where(e => e.OwnerID == profileId && !e.IsDeleted)
            .WhereNovelNotPrivate(e => e.Novel!)
            .WherePublished(timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>
    /// 這位會員投的票，不含私人房間裡的；投在自己作品的不算（與贊助、讚的指標排除自己一致）
    /// </summary>
    /// <param name="profileId">投票者</param>
    private IQueryable<DataAccess.Models.NovelModel.Vote> VotesOnOthersWorks(string profileId) =>
        context.Votes
            .Where(v => v.OwnerID == profileId && v.NormalOption!.Voting!.Episode!.Novel!.ProfileID != profileId)
            // 已經沒有選項的舊票找不到作品，照樣計算
            .Where(v => v.NormalOptionID == null || v.NormalOption!.Voting!.Episode!.Novel!.Visibility == NovelVisibility.Public);

    /// <summary>
    /// 打開過的創作數：瀏覽紀錄（只保留一段時間）與章節閱讀紀錄的聯集
    /// </summary>
    private async Task<long> CountNovelsOpenedAsync(string profileId, CancellationToken cancellationToken)
    {
        var viewed = context.Views
            .Where(v => v.UserId == profileId && v.NovelId != null)
            .Select(v => v.NovelId!.Value);
        var read = PublicReads()
            .Where(r => r.ProfileId == profileId)
            .Select(r => r.Episode!.NovelID);

        return await viewed.Union(read).CountAsync(cancellationToken);
    }

    /// <summary>
    /// 已完結、而且每一個已發布章節都讀到結尾的作品數
    /// </summary>
    private async Task<long> CountCompletedNovelsReadAsync(string profileId, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        // 只檢查自己讀到結尾過的作品，不掃描全站的完結作品
        var publicReads = PublicReads();
        var readNovelIds = publicReads
            .Where(r => r.ProfileId == profileId && r.ReachedEnd)
            .Select(r => r.Episode!.NovelID)
            .Distinct();

        return await context.Novels
            .Where(n => readNovelIds.Contains(n.NovelID) && n.End && !n.IsDeleted)
            .Where(n => n.Episodes!.Any(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc)))
            .Where(n => n.Episodes!
                .Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc))
                .All(e => publicReads.Any(r => r.EpisodeId == e.EpisodeID && r.ProfileId == profileId && r.ReachedEnd)))
            .CountAsync(cancellationToken);
    }

    /// <summary>
    /// 在章節發布後 <see cref="SoonAfterPublishWindow"/> 內讀到結尾的次數（不含作者自己）。
    /// 沒有排程的章節以最後更新時間當作發布時間。
    /// </summary>
    private async Task<long> CountReadsSoonAfterPublishAsync(string profileId, CancellationToken cancellationToken)
    {
        var utcToLocal = UtcToServerLocalMinutes();
        var window = SoonAfterPublishWindow.TotalMinutes;

        return await PublicReads()
            .Where(r => r.ProfileId == profileId && r.ReachedEnd && r.ReachedEndAt != null && r.Episode!.OwnerID != profileId)
            .Select(r => new
            {
                ReadAt = r.ReachedEndAt!.Value,
                PublishedAt = r.Episode!.PublishAt != null ? r.Episode.PublishAt.Value.AddMinutes(utcToLocal) : r.Episode.UpdateTime,
            })
            .CountAsync(x => x.ReadAt >= x.PublishedAt && x.ReadAt <= x.PublishedAt.AddMinutes(window), cancellationToken);
    }

    /// <summary>
    /// 在讀者自己時區的凌晨讀到結尾的次數（取不到時區時用台灣時間）。
    /// 以現在的時差換算所有紀錄，日光節約時間切換前後的紀錄可能差一小時
    /// </summary>
    private async Task<long> CountReadsLateNightAsync(string profileId, CancellationToken cancellationToken)
    {
        var toUser = ServerLocalToUserMinutes(profileId);

        return await PublicReads()
            .Where(r => r.ProfileId == profileId && r.ReachedEnd && r.ReachedEndAt != null)
            .Select(r => r.ReachedEndAt!.Value.AddMinutes(toUser).Hour)
            .CountAsync(hour => hour >= LateNightStartHour && hour < LateNightEndHour, cancellationToken);
    }

    /// <summary>
    /// 讚別人的留言與回覆的數量，不含私人房間裡的
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>數量</returns>
    private async Task<long> CountAgreesGivenAsync(string profileId, CancellationToken cancellationToken)
    {
        var publicComments = context.Comments.WhereNotPrivate();
        return await context.Agrees
            .Where(a => a.ProfileID == profileId)
            .CountAsync(a => (a.CommentID != null && a.Comment!.ProfileID != profileId && publicComments.Any(c => c.CommentID == a.CommentID))
                || (a.MessageID != null && a.Message!.ProfileID != profileId && publicComments.Any(c => c.CommentID == a.Message.CommentID)), cancellationToken);
    }

    /// <summary>
    /// 自己的留言與回覆被別人讚的數量。
    /// 每筆 Agree 只會屬於一則留言或一則回覆（有 CHECK 約束），分開計數再相加，各自走 ProfileID 索引
    /// </summary>
    private async Task<long> CountAgreesReceivedAsync(string profileId, CancellationToken cancellationToken)
    {
        var commentAgreeCount = await OwnComments(profileId)
            .SelectMany(c => c.Agrees!)
            .CountAsync(a => a.ProfileID != profileId, cancellationToken);

        var messageAgreeCount = await OwnMessages(profileId)
            .SelectMany(m => m.Agrees!)
            .CountAsync(a => a.ProfileID != profileId, cancellationToken);

        return commentAgreeCount + messageAgreeCount;
    }

    /// <summary>
    /// 單則留言或回覆得到別人讚的最多數量
    /// </summary>
    private async Task<long> GetMaxAgreesOnCommentAsync(string profileId, CancellationToken cancellationToken)
    {
        var commentMax = await OwnComments(profileId)
            .Select(c => c.Agrees!.Count(a => a.ProfileID != profileId))
            .OrderByDescending(count => count)
            .FirstOrDefaultAsync(cancellationToken);

        var messageMax = await OwnMessages(profileId)
            .Select(m => m.Agrees!.Count(a => a.ProfileID != profileId))
            .OrderByDescending(count => count)
            .FirstOrDefaultAsync(cancellationToken);

        return Math.Max(commentMax, messageMax);
    }

    /// <summary>
    /// 作者單一作品收到別人的 In 幣（贊助與投票都記在 <c>Involvings.TotalValue</c>，管理員撤銷的票已扣回），取最多的一部。
    /// 不用 <c>Novel.TotalCoins</c>，因為它包含作者贊助或投給自己作品的 In 幣
    /// </summary>
    /// <param name="profileId">作者</param>
    /// <param name="maxEpisodes">只算已發布章節數在 1 到這個數量之間的作品；null 時不限制</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task<long> GetMaxNovelCoinsReceivedAsync(string profileId, int? maxEpisodes, CancellationToken cancellationToken)
    {
        var novels = OwnNovels(profileId);

        if (maxEpisodes is { } max)
        {
            // 條件與 EpisodePublishing.WherePublished 一致
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            novels = novels
                .Select(n => new
                {
                    Novel = n,
                    Published = context.Episodes
                        .Count(e => e.NovelID == n.NovelID && !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc)),
                })
                .Where(x => x.Published >= 1 && x.Published <= max)
                .Select(x => x.Novel);
        }

        // SQLite 不支援以 decimal 排序，各作品的合計取回後再取最大值（一位作者的作品數不多）
        var totals = await novels
            .Select(n => context.Involvings
                .Where(i => i.NovelID == n.NovelID && i.InvolverID != profileId)
                .Sum(i => i.TotalValue))
            .ToListAsync(cancellationToken);

        return totals.Count == 0 ? 0 : (long)totals.Max();
    }

    /// <summary>
    /// 已發布章節的累計字數：去掉 HTML 標籤、還原 HTML 實體後，不計空白的字元數
    /// </summary>
    private async Task<long> CountWordsPublishedAsync(string profileId, CancellationToken cancellationToken)
    {
        long total = 0;
        await foreach (var content in PublishedEpisodes(profileId).Select(e => e.Content).AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            total += CountCharacters(content);
        }

        return total;
    }

    /// <summary>
    /// 計算 HTML 內容的字數（不計空白）
    /// </summary>
    /// <param name="html">HTML 內容</param>
    /// <returns>字數</returns>
    public static long CountCharacters(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return 0;
        }

        var text = WebUtility.HtmlDecode(html.StripHTML());
        long count = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        while (enumerator.MoveNext())
        {
            if (!string.IsNullOrWhiteSpace(enumerator.GetTextElement()))
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 已發布章節的發布時間（台灣時間）。沒有排程的章節以最後更新時間當作發布時間
    /// </summary>
    private Task<List<DateTime>> GetPublishTimesInTaiwanAsync(string profileId, CancellationToken cancellationToken) =>
        GetPublishTimesAsync(profileId, EpisodePublishing.TaiwanOffset, cancellationToken);

    /// <summary>
    /// 已發布章節的發布時間，換算成指定時差的當地時間。沒有排程的章節以最後更新時間當作發布時間。
    /// 以現在的時差換算所有紀錄，日光節約時間切換前後的紀錄可能差一小時
    /// </summary>
    /// <param name="profileId">作者</param>
    /// <param name="utcOffset">要換算成的 UTC 時差</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task<List<DateTime>> GetPublishTimesAsync(string profileId, TimeSpan utcOffset, CancellationToken cancellationToken)
    {
        var serverLocalToTarget = utcOffset - timeProvider.LocalTimeZone.GetUtcOffset(timeProvider.GetUtcNow());
        var times = await PublishedEpisodes(profileId)
            .Select(e => new { e.PublishAt, e.UpdateTime })
            .ToListAsync(cancellationToken);

        return times
            .Select(t => t.PublishAt is { } publishAt
                ? DateTime.SpecifyKind(publishAt + utcOffset, DateTimeKind.Unspecified)
                : t.UpdateTime + serverLocalToTarget)
            .ToList();
    }

    /// <summary>
    /// 連續每週都有發表的最長週數（週一為一週的開始，以台灣時間計算）
    /// </summary>
    /// <param name="taiwanTimes">發表時間（台灣時間）</param>
    /// <returns>最長連續週數</returns>
    public static long GetLongestWeeklyStreak(IEnumerable<DateTime> taiwanTimes)
    {
        var weeks = taiwanTimes
            .Select(t => DateOnly.FromDateTime(t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7))))
            .Distinct()
            .Order()
            .ToList();

        long longest = 0;
        long current = 0;
        DateOnly? previous = null;
        foreach (var week in weeks)
        {
            current = previous is { } p && p.AddDays(7) == week ? current + 1 : 1;
            longest = Math.Max(longest, current);
            previous = week;
        }

        return longest;
    }

    /// <summary>
    /// 註冊滿幾年
    /// </summary>
    private async Task<long> GetMembershipYearsAsync(string profileId, CancellationToken cancellationToken)
    {
        var enrollmentDate = await context.Profiles
            .Where(p => p.ProfileID == profileId)
            .Select(p => p.EnrollmentDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (enrollmentDate == default)
        {
            return 0;
        }

        var now = timeProvider.GetLocalNow().DateTime;
        var years = now.Year - enrollmentDate.Year;
        if (enrollmentDate.AddYears(years) > now)
        {
            years--;
        }

        return Math.Max(years, 0);
    }

    /// <summary>
    /// 在台灣時間農曆除夕發表章節或留言的次數
    /// </summary>
    private async Task<long> CountLunarNewYearEvePostsAsync(string profileId, CancellationToken cancellationToken)
    {
        var eves = GetLunarNewYearEves(LunarNewYearFirstYear, TaiwanNow().Year + 1)
            .Select(d => d.ToDateTime(TimeOnly.MinValue))
            .ToList();
        var toTaiwan = ServerLocalToTaiwanMinutes();

        var comments = await OwnComments(profileId)
            .CountAsync(c => eves.Contains(c.UpdateTime.AddMinutes(toTaiwan).Date), cancellationToken);

        var episodes = (await GetPublishTimesInTaiwanAsync(profileId, cancellationToken))
            .Count(t => eves.Contains(t.Date));

        return comments + episodes;
    }

    /// <summary>
    /// 農曆除夕的國曆日期
    /// </summary>
    /// <param name="firstYear">起始年（含）</param>
    /// <param name="lastYear">結束年（含）</param>
    /// <returns>每年除夕的日期</returns>
    public static IEnumerable<DateOnly> GetLunarNewYearEves(int firstYear, int lastYear)
    {
        var calendar = new TaiwanLunisolarCalendar();
        for (var year = firstYear; year <= lastYear; year++)
        {
            // 正月初一的前一天是除夕；TaiwanLunisolarCalendar 的年份是民國年
            var newYear = calendar.ToDateTime(year - 1911, 1, 1, 0, 0, 0, 0);
            yield return DateOnly.FromDateTime(newYear.AddDays(-1));
        }
    }
}
