using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Services;
using DataAccess.Services.Recommendations;

using Involver.Models.ViewModels.Feed;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;


namespace Involver.Services.Recommendations;

/// <summary>
/// 組出會員首頁 Feed：繼續閱讀、投票進行中、為你推薦、熱門／新作。
/// 推薦只讀排程預先算好的 <see cref="UserRecommendation"/>，不在請求時計算；所有區塊都排除已刪除、封鎖的作品。
/// </summary>
public interface IHomeFeedService
{
    /// <summary>
    /// 組出某位會員的 Feed
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>Feed</returns>
    Task<HomeFeedViewModel> BuildAsync(string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 熱門作品：近 7 天不重複讀者最多（作者本人、Banned、註冊未滿 <see cref="RecommendationSettings.TrustMinAccountAgeDays"/> 天的帳號不計），快取幾分鐘
    /// </summary>
    /// <param name="count">筆數，最多 <see cref="HomeFeedService.TrendingPageCount"/></param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>作品卡片，依讀者數由多到少</returns>
    Task<List<ContentCardViewModel>> GetTrendingAsync(int count = HomeFeedService.DiscoverCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// 儲存會員喜歡的主分類（冷啟動），取代原本的選擇
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="tagIds">分類標籤 ID（最多 <see cref="HomeFeedService.MaxPreferredCategories"/> 個，不是小說適用分類的會略過）</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task SavePreferredCategoriesAsync(string profileId, IEnumerable<int> tagIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 讀取作品卡片需要的欄位，只包含觀看者看得到的作品。個人檔案的作品、書架也用這個組卡片
    /// </summary>
    /// <param name="ids">作品 ID</param>
    /// <param name="viewer">觀看者；公開的區塊與會快取的結果一律用 <see cref="ContentViewer.Anonymous"/></param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>以作品 ID 為鍵的卡片；找不到或不能顯示的作品不會出現</returns>
    Task<Dictionary<int, ContentCardViewModel>> LoadNovelCardsAsync(IEnumerable<int> ids, ContentViewer viewer, CancellationToken cancellationToken = default);

    /// <summary>
    /// 讀取文章卡片需要的欄位（只限一般文章，排除刪除、封鎖）
    /// </summary>
    /// <param name="ids">文章 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>以文章 ID 為鍵的卡片；找不到或不能顯示的文章不會出現</returns>
    Task<Dictionary<int, ContentCardViewModel>> LoadArticleCardsAsync(IEnumerable<int> ids, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="cache">快取</param>
/// <param name="settingsService">推薦設定（熱門排行排除新帳號的天數）</param>
/// <param name="categoryService">分類</param>
/// <param name="seriesService">系列與續作（卡片的「第 N 部」）；未指定時直接使用 <see cref="SeriesService"/></param>
public class HomeFeedService(
    ApplicationDbContext context,
    IMemoryCache cache,
    IRecommendationSettingsService settingsService,
    ICategoryService categoryService,
    ISeriesService seriesService = null) : IHomeFeedService
{
    private readonly ISeriesService _seriesService = seriesService ?? new SeriesService(context);

    /// <summary>
    /// 冷啟動最多選幾個主分類
    /// </summary>
    public const int MaxPreferredCategories = 3;

    /// <summary>
    /// 繼續閱讀最多幾部
    /// </summary>
    public const int ContinueReadingCount = 12;

    /// <summary>
    /// 投票最多幾個
    /// </summary>
    public const int VotingCount = 6;

    /// <summary>
    /// 為你推薦顯示幾張
    /// </summary>
    public const int RecommendedCount = 12;

    /// <summary>
    /// 熱門、新作各幾張
    /// </summary>
    public const int DiscoverCount = 8;

    /// <summary>
    /// 熱門創作頁顯示的筆數（快取也存這麼多，首頁再從中取前幾名）
    /// </summary>
    public const int TrendingPageCount = 24;

    /// <summary>
    /// 熱門以最近幾天的不重複讀者計算
    /// </summary>
    public const int TrendingDays = 7;

    /// <summary>
    /// 繼續閱讀只看最近幾天更新的章節
    /// </summary>
    public const int ContinueReadingDays = 180;

    /// <summary>
    /// 熱門、新作的快取時間
    /// </summary>
    public static readonly TimeSpan DiscoverCacheDuration = TimeSpan.FromMinutes(10);

    private const string TrendingCacheKey = "Feed:Trending";
    private const string NewestCacheKey = "Feed:Newest";

    /// <inheritdoc />
    public async Task<HomeFeedViewModel> BuildAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        var follows = await GetFollowedNovelsAsync(profileId, cancellationToken);
        var followedNovelIds = follows.Select(f => f.NovelId).ToList();

        // 先找出各區塊要列哪些作品，卡片最後一次讀完
        var unread = await GetUnreadNovelsAsync(profileId, follows, cancellationToken);
        var (sequelNovels, sequelArticles) = await GetNewSequelsAsync(profileId, cancellationToken);
        var candidates = await GetRecommendationsAsync(profileId, followedNovelIds, cancellationToken);

        var novelCards = await LoadNovelCardsAsync(
            [
                .. unread.Select(u => u.NovelId),
                .. sequelNovels.Select(s => s.Id),
                .. candidates.Where(r => r.ContentType == RecommendationContentType.Novel).Select(r => r.ContentId),
            ],
            ContentViewer.Anonymous,
            cancellationToken);

        // 繼續閱讀也列出自己是作者或成員的私人房間（Issue #488）；另外讀，推薦與續作的卡片維持只有公開的作品
        var privateCards = await LoadNovelCardsAsync(
            unread.Select(u => u.NovelId).Where(id => !novelCards.ContainsKey(id)), new ContentViewer(profileId), cancellationToken);
        var articleCards = await LoadArticleCardsAsync(
            [
                .. sequelArticles.Select(s => s.Id),
                .. candidates.Where(r => r.ContentType == RecommendationContentType.Article).Select(r => r.ContentId),
            ],
            cancellationToken);

        var continueReading = MergeContinueReading(
            BuildContinueReading(unread, novelCards.Concat(privateCards).ToDictionary()),
            BuildNewSequels(sequelNovels, novelCards, sequelArticles, articleCards));

        // 喜歡的分類只列小說適用的分類，只適用文章的分類不顯示
        var categories = await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken);
        var preferredCategoryIds = await context.ProfileCategoryPreferences
            .Where(p => p.ProfileId == profileId && p.Tag!.IsCategory && (p.Tag.CategoryScope & CategoryScope.Novel) != 0)
            .OrderBy(p => p.Tag!.CategoryOrder)
            .Select(p => p.TagId)
            .ToListAsync(cancellationToken);

        var recommended = BuildRecommended(profileId, candidates, novelCards, articleCards);
        var needsCategoryPicker = recommended.Count == 0 && preferredCategoryIds.Count == 0 && categories.Count > 0;
        if (recommended.Count == 0 && preferredCategoryIds.Count > 0)
        {
            // 剛選完分類、排程還沒算到這位會員：先用選的分類找作品
            recommended = await GetByPreferredCategoriesAsync(profileId, preferredCategoryIds, cancellationToken);
        }

        var recommendedNovelIds = recommended
            .Where(c => c.ContentType == RecommendationContentType.Novel)
            .Select(c => c.ContentId)
            .ToList();
        var votings = await GetVotingsAsync(followedNovelIds, recommendedNovelIds, cancellationToken);

        var trending = await GetTrendingAsync(DiscoverCount, cancellationToken);
        var newest = await GetNewestAsync(cancellationToken);

        return new HomeFeedViewModel
        {
            // 私人房間的卡片不設區塊，home-feed.js 就不記錄曝光與點擊，不影響點擊率的統計（Issue #488）
            ContinueReading = continueReading.Select((c, i) => c.IsPrivate ? c : c.At(FeedSection.ContinueReading, i)).ToList(),
            HasFollowedNovels = followedNovelIds.Count > 0,
            Votings = votings,
            Recommended = recommended.Select((c, i) => c.At(FeedSection.Recommended, i)).ToList(),
            NeedsCategoryPicker = needsCategoryPicker,
            CategoryOptions = categories,
            PreferredCategoryIds = preferredCategoryIds,
            Trending = trending.Select((c, i) => c.At(FeedSection.Trending, i)).ToList(),
            Newest = newest.Select((c, i) => c.At(FeedSection.Newest, i)).ToList(),
        };
    }

    /// <inheritdoc />
    public async Task<List<ContentCardViewModel>> GetTrendingAsync(int count = DiscoverCount, CancellationToken cancellationToken = default)
    {
        count = Math.Clamp(count, 0, TrendingPageCount);
        if (cache.TryGetValue(TrendingCacheKey, out List<ContentCardViewModel> cached))
        {
            return cached.Take(count).ToList();
        }

        var now = DateTime.Now;
        var since = now.AddDays(-TrendingDays);
        var settings = (await settingsService.GetActiveAsync(cancellationToken)).Settings;
        var enrolledBefore = now.AddDays(-settings.TrustMinAccountAgeDays);

        // 不重複讀者：登入者以帳號、未登入以 Session 區分；作者本人、Banned 與註冊未滿天數的帳號不計（防灌）
        var readers = await context.Views
            .Where(v => v.NovelId != null && v.CreateTime >= since)
            .Where(v => v.UserId == null
                || (v.UserId != v.Novel!.ProfileID
                    && context.Profiles.Any(p => p.ProfileID == v.UserId && !p.Banned && p.EnrollmentDate <= enrolledBefore)))
            .GroupBy(v => v.NovelId!.Value)
            .Select(g => new { NovelId = g.Key, Readers = g.Select(v => v.UserId ?? v.SessionId).Distinct().Count() })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var rankedIds = readers.Select(r => r.NovelId).ToList();
        var readable = (await ReadableNovels()
                .Where(n => rankedIds.Contains(n.NovelID))
                .Select(n => n.NovelID)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var ranked = readers
            .Where(r => readable.Contains(r.NovelId))
            .OrderByDescending(r => r.Readers)
            .ThenBy(r => r.NovelId)
            .Select(r => r.NovelId)
            .Take(TrendingPageCount)
            .ToList();

        var cards = await LoadNovelCardsAsync(ranked, ContentViewer.Anonymous, cancellationToken);
        var result = ranked
            .Where(cards.ContainsKey)
            .Select(id => cards[id])
            .Take(TrendingPageCount)
            .ToList();

        // 近期沒有讀者時，以總觀看數補滿
        if (result.Count < TrendingPageCount)
        {
            var exclude = result.Select(c => c.ContentId).ToList();
            var fillIds = await ReadableNovels()
                .Where(n => !exclude.Contains(n.NovelID))
                .OrderByDescending(n => n.TotalViews)
                .ThenByDescending(n => n.NovelID)
                .Select(n => n.NovelID)
                .Take(TrendingPageCount - result.Count)
                .ToListAsync(cancellationToken);
            var fillCards = await LoadNovelCardsAsync(fillIds, ContentViewer.Anonymous, cancellationToken);
            result.AddRange(fillIds.Where(fillCards.ContainsKey).Select(id => fillCards[id]));
        }

        cache.Set(TrendingCacheKey, result, DiscoverCacheDuration);
        return result.Take(count).ToList();
    }

    /// <inheritdoc />
    public async Task SavePreferredCategoriesAsync(string profileId, IEnumerable<int> tagIds, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);
        var categoryIds = (await categoryService.GetCategoriesAsync(TagTarget.Novel, cancellationToken)).Select(c => c.TagId).ToHashSet();
        var selected = (tagIds ?? [])
            .Where(categoryIds.Contains)
            .Distinct()
            .Take(MaxPreferredCategories)
            .ToList();

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.ProfileCategoryPreferences
            .Where(p => p.ProfileId == profileId)
            .ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        context.ProfileCategoryPreferences.AddRange(selected.Select(tagId => new ProfileCategoryPreference
        {
            ProfileId = profileId,
            TagId = tagId,
            CreatedAt = now,
        }));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// 投票的剩餘時間或進度
    /// </summary>
    /// <param name="limit">截止依據</param>
    /// <param name="deadLine">期限</param>
    /// <param name="totalNumber">目前人數</param>
    /// <param name="numberLimit">人數上限</param>
    /// <param name="totalCoins">目前 In 幣</param>
    /// <param name="coinLimit">In 幣上限</param>
    /// <param name="now">現在時間</param>
    /// <returns>例如「剩 3 小時」、「12 / 50 人」</returns>
    public static string FormatRemaining(
        LimitType limit,
        DateTime? deadLine,
        int totalNumber,
        int? numberLimit,
        int totalCoins,
        int? coinLimit,
        DateTime now)
    {
        switch (limit)
        {
            case LimitType.Time when deadLine is { } end:
                var left = end - now;
                if (left <= TimeSpan.Zero)
                {
                    return "即將截止";
                }

                if (left.TotalHours < 1)
                {
                    return $"剩 {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} 分鐘";
                }

                return left.TotalDays < 1
                    ? $"剩 {(int)Math.Ceiling(left.TotalHours)} 小時"
                    : $"剩 {(int)Math.Ceiling(left.TotalDays)} 天";
            case LimitType.Number when numberLimit is { } maxNumber:
                return $"{totalNumber:N0} / {maxNumber:N0} 人";
            case LimitType.Value when coinLimit is { } maxCoins:
                return $"{totalCoins:N0} / {maxCoins:N0} In 幣";
            default:
                return $"{totalNumber:N0} 人參與";
        }
    }

    /// <summary>
    /// 未刪除、未封鎖、至少有一個已發布且未刪除章節的作品（排定中的章節不算，Issue #270）
    /// </summary>
    private IQueryable<Novel> ReadableNovels()
    {
        var nowUtc = DateTime.UtcNow;
        return context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .WhereHasPublishedEpisode(nowUtc)
            .AsNoTracking();
    }

    /// <summary>
    /// 追蹤中的作品，以及上次看到它的時間：作品頁、章節閱讀、開始追蹤，取最晚的
    /// </summary>
    private async Task<List<FollowedNovel>> GetFollowedNovelsAsync(string profileId, CancellationToken cancellationToken)
    {
        var rows = await context.Follows
            .Where(f => f.FollowerID == profileId && f.NovelID != null)
            .Select(f => new
            {
                NovelId = f.NovelID!.Value,
                FollowedAt = f.UpdateTime,
                LastNovelView = f.Novel!.NovelViewers!
                    .Where(v => v.ProfileID == profileId)
                    .Max(v => (DateTime?)v.ViewDate),
                LastEpisodeRead = context.EpisodeReads
                    .Where(r => r.ProfileId == profileId && r.Episode!.NovelID == f.NovelID)
                    .Max(r => (DateTime?)r.LastReadAt),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new FollowedNovel(
                r.NovelId,
                new[] { r.FollowedAt, r.LastNovelView ?? DateTime.MinValue, r.LastEpisodeRead ?? DateTime.MinValue }.Max()))
            .ToList();
    }

    /// <summary>
    /// 繼續閱讀：追蹤中的作品裡，上次看過之後更新、而且還沒讀過的章節
    /// </summary>
    private async Task<List<UnreadNovel>> GetUnreadNovelsAsync(
        string profileId,
        List<FollowedNovel> follows,
        CancellationToken cancellationToken)
    {
        if (follows.Count == 0)
        {
            return [];
        }

        var followedNovelIds = follows.Select(f => f.NovelId).ToList();
        var since = DateTime.Now.AddDays(-ContinueReadingDays);
        var nowUtc = DateTime.UtcNow;
        var episodes = await context.Episodes
            .WhereInteractable(profileId, nowUtc)
            .WherePublished(nowUtc)
            .Where(e => followedNovelIds.Contains(e.NovelID) && e.UpdateTime >= since)
            .Where(e => !context.EpisodeReads.Any(r => r.ProfileId == profileId && r.EpisodeId == e.EpisodeID))
            .Select(e => new { e.EpisodeID, e.NovelID, e.Title, e.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return follows
            .Select(f => new
            {
                f.NovelId,
                Unread = episodes
                    .Where(e => e.NovelID == f.NovelId && e.UpdateTime > f.SeenAt)
                    .OrderBy(e => e.EpisodeID)
                    .ToList(),
            })
            .Where(x => x.Unread.Count > 0)
            .Select(x => new UnreadNovel(
                x.NovelId, x.Unread.Count, x.Unread.Max(e => e.UpdateTime), x.Unread[0].EpisodeID, x.Unread[0].Title))
            .OrderByDescending(x => x.UpdatedAt)
            .ThenBy(x => x.NovelId)
            .Take(ContinueReadingCount)
            .ToList();
    }

    /// <summary>
    /// 有未讀章節的作品卡片：角標是未讀的集數，點擊後前往最早的未讀章節；不能顯示的作品略過
    /// </summary>
    private static List<ContentCardViewModel> BuildContinueReading(List<UnreadNovel> unread, Dictionary<int, ContentCardViewModel> cards) =>
        unread
            .Where(x => cards.ContainsKey(x.NovelId))
            .Select(x =>
            {
                var card = cards[x.NovelId];
                return new ContentCardViewModel
                {
                    ContentType = card.ContentType,
                    ContentId = card.ContentId,
                    Title = card.Title,
                    ImageUrl = card.ImageUrl,
                    AuthorId = card.AuthorId,
                    AuthorName = card.AuthorName,
                    Category = card.Category,
                    Tags = card.Tags,
                    UpdatedAt = x.UpdatedAt,
                    Badge = $"{x.Count} 集未讀",
                    EpisodeId = x.NextEpisodeId,
                    EpisodeTitle = x.NextEpisodeTitle,
                    Compact = true,
                    IsPrivate = card.IsPrivate,
                };
            })
            .ToList();

    /// <summary>
    /// 繼續閱讀加入「新的續作」（Issue #241）：讀過前作、還沒看過的續作，最近 <see cref="ContinueReadingDays"/> 天內發表。
    /// 小說要有章節才算發表；自己的作品不列入
    /// </summary>
    private async Task<(List<NewSequel> Novels, List<NewSequel> Articles)> GetNewSequelsAsync(string profileId, CancellationToken cancellationToken)
    {
        var since = DateTime.Now.AddDays(-ContinueReadingDays);
        var nowUtc = DateTime.UtcNow;

        var novels = await context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .Where(n => n.PrequelNovelId != null && n.CreateTime >= since && n.ProfileID != profileId)
            // 卡片會寫出前作的標題，前作不公開時不列
            .WhereNovelReadable(n => n.PrequelNovel!, ContentViewer.Anonymous)
            .WhereHasPublishedEpisode(nowUtc)
            .Where(n => context.Set<NovelViewer>().Any(v => v.ProfileID == profileId && v.NovelID == n.PrequelNovelId))
            .Where(n => !context.Set<NovelViewer>().Any(v => v.ProfileID == profileId && v.NovelID == n.NovelID))
            .Where(n => !context.EpisodeReads.Any(r => r.ProfileId == profileId && r.Episode!.NovelID == n.NovelID))
            .Where(n => !context.RecommendationFeedbacks.Any(f => f.ProfileId == profileId
                && f.ContentType == RecommendationContentType.Novel && f.ContentId == n.NovelID))
            .Select(n => new NewSequel(n.NovelID, n.CreateTime, n.PrequelNovel!.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var articles = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => a.PrequelArticleId != null && a.Type == ArticleType.General
                && a.CreateTime >= since && a.ProfileID != profileId)
            .WhereArticleReadable(a => a.PrequelArticle!, ContentViewer.Anonymous)
            .Where(a => context.Set<ArticleViewer>().Any(v => v.ProfileID == profileId && v.ArticleID == a.PrequelArticleId))
            .Where(a => !context.Set<ArticleViewer>().Any(v => v.ProfileID == profileId && v.ArticleID == a.ArticleID))
            .Where(a => !context.RecommendationFeedbacks.Any(f => f.ProfileId == profileId
                && f.ContentType == RecommendationContentType.Article && f.ContentId == a.ArticleID))
            .Select(a => new NewSequel(a.ArticleID, a.CreateTime, a.PrequelArticle!.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return (novels, articles);
    }

    /// <summary>
    /// 新續作的卡片，依發表時間由新到舊；不能顯示的作品略過
    /// </summary>
    private static List<ContentCardViewModel> BuildNewSequels(
        List<NewSequel> novels,
        Dictionary<int, ContentCardViewModel> novelCards,
        List<NewSequel> articles,
        Dictionary<int, ContentCardViewModel> articleCards) =>
        novels
            .Where(n => novelCards.ContainsKey(n.Id))
            .Select(n => (n.CreateTime, Card: AsNewSequel(novelCards[n.Id], n.PrequelTitle)))
            .Concat(articles
                .Where(a => articleCards.ContainsKey(a.Id))
                .Select(a => (a.CreateTime, Card: AsNewSequel(articleCards[a.Id], a.PrequelTitle))))
            .OrderByDescending(x => x.CreateTime)
            .Take(ContinueReadingCount)
            .Select(x => x.Card)
            .ToList();

    /// <summary>
    /// 追蹤作品的新章節在前，新的續作接在後面（已經在新章節裡的作品不重複），總數不超過 <see cref="ContinueReadingCount"/>
    /// </summary>
    private static List<ContentCardViewModel> MergeContinueReading(List<ContentCardViewModel> episodes, List<ContentCardViewModel> sequels)
    {
        var shown = episodes.Select(c => (c.ContentType, c.ContentId)).ToHashSet();
        return episodes
            .Concat(sequels.Where(c => !shown.Contains((c.ContentType, c.ContentId))))
            .Take(ContinueReadingCount)
            .ToList();
    }

    /// <summary>
    /// 新續作的卡片：角標「新續作」，理由寫出讀過的前作
    /// </summary>
    private static ContentCardViewModel AsNewSequel(ContentCardViewModel card, string prequelTitle) => new()
    {
        ContentType = card.ContentType,
        ContentId = card.ContentId,
        Title = card.Title,
        ImageUrl = card.ImageUrl,
        AuthorId = card.AuthorId,
        AuthorName = card.AuthorName,
        Category = card.Category,
        Tags = card.Tags,
        UpdatedAt = card.UpdatedAt,
        Badge = "新續作",
        Reason = $"接續你讀過的《{prequelTitle}》",
        Compact = true,
    };

    /// <summary>
    /// 續作串的位置角標，例如「第 2 部」；不在續作串裡時為 null
    /// </summary>
    private static string SequelBadge(Dictionary<int, int> positions, int id, string unit) =>
        positions.TryGetValue(id, out var position) ? $"第 {position} {unit}" : null;

    /// <summary>
    /// 排程算好的推薦裡還能列出的：排除之後才看過、追蹤、加入稍後觀看（Issue #286）或按了不感興趣的
    /// </summary>
    private async Task<List<Recommendation>> GetRecommendationsAsync(
        string profileId,
        List<int> followedNovelIds,
        CancellationToken cancellationToken)
    {
        // 先取前幾名再判斷要不要排除，和名次一起在一個查詢裡算完
        var rows = await context.UserRecommendations
            .Where(r => r.ProfileId == profileId)
            .OrderBy(r => r.Rank)
            .Take(RecommendedCount * 3)
            .Select(r => new
            {
                Item = new Recommendation(r.ContentType, r.ContentId, r.Reason, r.SettingVersion),
                IsDismissed = context.RecommendationFeedbacks
                    .Any(f => f.ProfileId == profileId && f.ContentType == r.ContentType && f.ContentId == r.ContentId),
                IsInWatchLater = context.ContentListItems
                    .Any(i => i.ContentList!.ProfileId == profileId
                        && i.ContentList.Kind == ContentListKind.WatchLater
                        && (r.ContentType == RecommendationContentType.Novel ? i.NovelId == r.ContentId : i.ArticleId == r.ContentId)),
                IsViewed = r.ContentType == RecommendationContentType.Novel
                    ? context.Set<NovelViewer>().Any(v => v.ProfileID == profileId && v.NovelID == r.ContentId)
                    : context.Set<ArticleViewer>().Any(v => v.ProfileID == profileId && v.ArticleID == r.ContentId),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => !r.IsDismissed && !r.IsInWatchLater && !r.IsViewed)
            .Select(r => r.Item)
            .Where(r => r.ContentType != RecommendationContentType.Novel || !followedNovelIds.Contains(r.ContentId))
            .ToList();
    }

    /// <summary>
    /// 為你推薦的卡片，依排程算好的名次；自己的作品與之後才刪除、封鎖的作品略過
    /// </summary>
    private static List<ContentCardViewModel> BuildRecommended(
        string profileId,
        List<Recommendation> recommendations,
        Dictionary<int, ContentCardViewModel> novelCards,
        Dictionary<int, ContentCardViewModel> articleCards) =>
        recommendations
            .Select(r => (Row: r, Card: (r.ContentType == RecommendationContentType.Novel ? novelCards : articleCards).GetValueOrDefault(r.ContentId)))
            .Where(x => x.Card != null && x.Card.AuthorId != profileId)
            .Take(RecommendedCount)
            .Select(x => WithReason(x.Card, x.Row.Reason, x.Row.SettingVersion))
            .ToList();

    /// <summary>
    /// 排程還沒算到的新會員：依自選的分類，找還沒看過、也沒有按不感興趣或加入稍後觀看的小說與文章（依更新時間）
    /// </summary>
    private async Task<List<ContentCardViewModel>> GetByPreferredCategoriesAsync(
        string profileId,
        List<int> categoryIds,
        CancellationToken cancellationToken)
    {
        var novels = await ReadableNovels()
            .Where(n => n.ProfileID != profileId && n.Tags!.Any(t => categoryIds.Contains(t.TagId)))
            .Where(n => !n.NovelViewers!.Any(v => v.ProfileID == profileId))
            .Where(n => !n.Follows!.Any(f => f.FollowerID == profileId))
            // 和排程算好的推薦一樣，按過不感興趣與加入稍後觀看的不再推薦
            .Where(n => !context.RecommendationFeedbacks.Any(f => f.ProfileId == profileId
                && f.ContentType == RecommendationContentType.Novel && f.ContentId == n.NovelID))
            .Where(n => !context.ContentListItems.Any(i => i.NovelId == n.NovelID
                && i.ContentList!.ProfileId == profileId && i.ContentList.Kind == ContentListKind.WatchLater))
            .OrderByDescending(n => n.UpdateTime)
            .ThenByDescending(n => n.NovelID)
            .Select(n => new
            {
                n.NovelID,
                n.UpdateTime,
                Category = n.Tags!.Where(t => categoryIds.Contains(t.TagId)).OrderBy(t => t.CategoryOrder).Select(t => t.Name).First(),
            })
            .Take(RecommendedCount)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var articles = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => a.Type == ArticleType.General && a.ProfileID != profileId)
            .Where(a => a.Tags!.Any(t => categoryIds.Contains(t.TagId)))
            .Where(a => !a.ArticleViewers!.Any(v => v.ProfileID == profileId))
            .Where(a => !context.RecommendationFeedbacks.Any(f => f.ProfileId == profileId
                && f.ContentType == RecommendationContentType.Article && f.ContentId == a.ArticleID))
            .Where(a => !context.ContentListItems.Any(i => i.ArticleId == a.ArticleID
                && i.ContentList!.ProfileId == profileId && i.ContentList.Kind == ContentListKind.WatchLater))
            .OrderByDescending(a => a.UpdateTime)
            .ThenByDescending(a => a.ArticleID)
            .Select(a => new
            {
                a.ArticleID,
                a.UpdateTime,
                Category = a.Tags!.Where(t => categoryIds.Contains(t.TagId)).OrderBy(t => t.CategoryOrder).Select(t => t.Name).First(),
            })
            .Take(RecommendedCount)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var novelCards = await LoadNovelCardsAsync(novels.Select(n => n.NovelID), ContentViewer.Anonymous, cancellationToken);
        var articleCards = await LoadArticleCardsAsync(articles.Select(a => a.ArticleID), cancellationToken);

        return novels
            .Where(n => novelCards.ContainsKey(n.NovelID))
            .Select(n => (n.UpdateTime, Card: WithReason(novelCards[n.NovelID], $"你喜歡{n.Category}類作品", null)))
            .Concat(articles
                .Where(a => articleCards.ContainsKey(a.ArticleID))
                .Select(a => (a.UpdateTime, Card: WithReason(articleCards[a.ArticleID], $"你喜歡{a.Category}類作品", null))))
            .OrderByDescending(x => x.UpdateTime)
            .Take(RecommendedCount)
            .Select(x => x.Card)
            .ToList();
    }

    /// <summary>
    /// 投票進行中：追蹤或推薦作品裡快截止的投票；都沒有時改列全站的
    /// </summary>
    private async Task<List<FeedVotingViewModel>> GetVotingsAsync(
        List<int> followedNovelIds,
        List<int> recommendedNovelIds,
        CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var nowUtc = DateTime.UtcNow;
        var open = context.Votings
            .WhereReadable(ContentViewer.Anonymous, nowUtc)
            .WhereOpen(now);

        var scopeIds = followedNovelIds.Concat(recommendedNovelIds).Distinct().ToList();
        var rows = await Project(open.Where(v => scopeIds.Contains(v.Episode!.NovelID)), VotingCount, cancellationToken);
        if (rows.Count == 0)
        {
            rows = await Project(open, VotingCount / 2, cancellationToken);
        }

        var followed = followedNovelIds.ToHashSet();
        return rows
            .Select(v => new FeedVotingViewModel
            {
                VotingId = v.VotingID,
                Title = v.Title,
                EpisodeId = v.EpisodeID,
                EpisodeTitle = v.EpisodeTitle,
                NovelId = v.NovelID,
                NovelTitle = v.NovelTitle,
                DeadLine = v.DeadLine,
                Remaining = FormatRemaining(v.Limit, v.DeadLine, v.TotalNumber, v.NumberLimit, v.TotalCoins, v.CoinLimit, now),
                Urgent = v.Limit == LimitType.Time && v.DeadLine is { } d && d - now < TimeSpan.FromDays(1),
                Participants = v.TotalNumber,
                FromFollowed = followed.Contains(v.NovelID),
            })
            .ToList();

        static Task<List<VotingRow>> Project(IQueryable<Voting> query, int count, CancellationToken cancellationToken) => query
            .OrderByClosingSoon()
            .Select(v => new VotingRow(
                v.VotingID,
                v.Title,
                v.EpisodeID,
                v.Episode!.Title,
                v.Episode.NovelID,
                v.Episode.Novel!.Title,
                v.Limit,
                v.DeadLine,
                v.TotalNumber,
                v.NumberLimit,
                v.TotalCoins,
                v.CoinLimit))
            .Take(count)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 新作：最近建立、已有章節的作品（快取幾分鐘）
    /// </summary>
    private async Task<List<ContentCardViewModel>> GetNewestAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(NewestCacheKey, out List<ContentCardViewModel> cached))
        {
            return cached;
        }

        var ids = await ReadableNovels()
            .OrderByDescending(n => n.CreateTime)
            .ThenByDescending(n => n.NovelID)
            .Select(n => n.NovelID)
            .Take(DiscoverCount)
            .ToListAsync(cancellationToken);

        var cards = await LoadNovelCardsAsync(ids, ContentViewer.Anonymous, cancellationToken);
        var result = ids.Where(cards.ContainsKey).Select(id => cards[id]).ToList();
        cache.Set(NewestCacheKey, result, DiscoverCacheDuration);
        return result;
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, ContentCardViewModel>> LoadNovelCardsAsync(IEnumerable<int> ids, ContentViewer viewer, CancellationToken cancellationToken = default)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var rows = await context.Novels
            .WhereReadable(viewer)
            .Where(n => idList.Contains(n.NovelID))
            .Select(n => new
            {
                n.NovelID,
                n.Title,
                n.ImageUrl,
                n.ProfileID,
                AuthorName = n.Profile!.UserName,
                n.UpdateTime,
                n.Visibility,
                n.Block,
                Category = n.Tags!
                    .Where(t => t.IsCategory && (t.CategoryScope & CategoryScope.Novel) != 0)
                    .OrderBy(t => t.CategoryOrder)
                    .Select(t => t.Name)
                    .FirstOrDefault(),
                Tags = n.Tags!
                    .Where(t => t.Status == TagStatus.Approved && !(t.IsCategory && (t.CategoryScope & CategoryScope.Novel) != 0))
                    .OrderBy(t => t.TagId)
                    .Select(t => t.Name)
                    .Take(3)
                    .ToList(),
                IsInChain = n.PrequelNovelId != null || context.Novels.Any(s => s.PrequelNovelId == n.NovelID),
            })
            .AsNoTracking()
            .AsSingleQuery() // 標籤最多 3 個，合成一個查詢只多幾列重複的欄位
            .ToListAsync(cancellationToken);

        // 大部分的作品不在續作串裡，沒有的時候不必查
        var positions = await _seriesService.GetChainPositionsAsync(
            RecommendationContentType.Novel, rows.Where(n => n.IsInChain).Select(n => n.NovelID), cancellationToken);
        return rows.ToDictionary(n => n.NovelID, n => new ContentCardViewModel
        {
            ContentType = RecommendationContentType.Novel,
            ContentId = n.NovelID,
            Title = n.Title,
            ImageUrl = n.ImageUrl,
            AuthorId = n.ProfileID,
            AuthorName = n.AuthorName,
            Category = n.Category ?? "創作",
            Tags = n.Tags,
            UpdatedAt = n.UpdateTime,
            Badge = SequelBadge(positions, n.NovelID, "部"),
            IsPrivate = n.Visibility == NovelVisibility.MembersOnly,
            Blocked = n.Block,
        });
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, ContentCardViewModel>> LoadArticleCardsAsync(IEnumerable<int> ids, CancellationToken cancellationToken = default)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return [];
        }

        var rows = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => idList.Contains(a.ArticleID) && a.Type == ArticleType.General)
            .Select(a => new
            {
                a.ArticleID,
                a.Title,
                a.ImageUrl,
                a.ProfileID,
                AuthorName = a.Profile!.UserName,
                a.UpdateTime,
                Category = a.Tags!
                    .Where(t => t.IsCategory && (t.CategoryScope & CategoryScope.Article) != 0)
                    .OrderBy(t => t.CategoryOrder)
                    .Select(t => t.Name)
                    .FirstOrDefault(),
                Tags = a.Tags!
                    .Where(t => t.Status == TagStatus.Approved && !(t.IsCategory && (t.CategoryScope & CategoryScope.Article) != 0))
                    .OrderBy(t => t.TagId)
                    .Select(t => t.Name)
                    .Take(3)
                    .ToList(),
                IsInChain = a.PrequelArticleId != null || context.Articles.Any(s => s.PrequelArticleId == a.ArticleID),
            })
            .AsNoTracking()
            .AsSingleQuery() // 標籤最多 3 個，合成一個查詢只多幾列重複的欄位
            .ToListAsync(cancellationToken);

        // 大部分的文章不在續作串裡，沒有的時候不必查
        var positions = await _seriesService.GetChainPositionsAsync(
            RecommendationContentType.Article, rows.Where(a => a.IsInChain).Select(a => a.ArticleID), cancellationToken);
        return rows.ToDictionary(a => a.ArticleID, a => new ContentCardViewModel
        {
            ContentType = RecommendationContentType.Article,
            ContentId = a.ArticleID,
            Title = a.Title,
            ImageUrl = a.ImageUrl,
            AuthorId = a.ProfileID,
            AuthorName = a.AuthorName,
            Category = a.Category ?? "文章",
            Tags = a.Tags,
            UpdatedAt = a.UpdateTime,
            Badge = SequelBadge(positions, a.ArticleID, "篇"),
        });
    }

    private static ContentCardViewModel WithReason(ContentCardViewModel card, string reason, int? settingVersion) => new()
    {
        ContentType = card.ContentType,
        ContentId = card.ContentId,
        Title = card.Title,
        ImageUrl = card.ImageUrl,
        AuthorId = card.AuthorId,
        AuthorName = card.AuthorName,
        Category = card.Category,
        Tags = card.Tags,
        UpdatedAt = card.UpdatedAt,
        Badge = card.Badge,
        Reason = reason,
        SettingVersion = settingVersion,
        Dismissible = true,
    };

    /// <summary>
    /// 追蹤中的作品
    /// </summary>
    /// <param name="NovelId">作品 ID</param>
    /// <param name="SeenAt">上次看到這部作品的時間</param>
    private sealed record FollowedNovel(int NovelId, DateTime SeenAt);

    /// <summary>
    /// 有未讀章節的作品
    /// </summary>
    /// <param name="NovelId">作品 ID</param>
    /// <param name="Count">未讀的集數</param>
    /// <param name="UpdatedAt">未讀章節裡最晚的更新時間</param>
    /// <param name="NextEpisodeId">最早的未讀章節 ID</param>
    /// <param name="NextEpisodeTitle">最早的未讀章節標題</param>
    private sealed record UnreadNovel(int NovelId, int Count, DateTime UpdatedAt, int NextEpisodeId, string NextEpisodeTitle);

    /// <summary>
    /// 讀過前作、還沒看過的續作
    /// </summary>
    /// <param name="Id">小說或文章 ID</param>
    /// <param name="CreateTime">發表時間</param>
    /// <param name="PrequelTitle">前作的標題</param>
    private sealed record NewSequel(int Id, DateTime CreateTime, string PrequelTitle);

    /// <summary>
    /// 排程算好的一筆推薦
    /// </summary>
    /// <param name="ContentType">內容類型</param>
    /// <param name="ContentId">作品或文章 ID</param>
    /// <param name="Reason">推薦理由</param>
    /// <param name="SettingVersion">計算時使用的設定版本</param>
    private sealed record Recommendation(RecommendationContentType ContentType, int ContentId, string Reason, int? SettingVersion);

    /// <summary>
    /// 投票查詢的投影
    /// </summary>
    private sealed record VotingRow(
        int VotingID,
        string Title,
        int EpisodeID,
        string EpisodeTitle,
        int NovelID,
        string NovelTitle,
        LimitType Limit,
        DateTime? DeadLine,
        int TotalNumber,
        int? NumberLimit,
        int TotalCoins,
        int? CoinLimit);
}
