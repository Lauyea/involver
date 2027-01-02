using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.Sequels;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services.Recommendations
{
    /// <summary>
    /// 目前啟用的推薦設定
    /// </summary>
    /// <param name="Settings">設定</param>
    /// <param name="Version">版本；資料庫沒有啟用的設定（或內容無效）時為 null，使用程式預設值</param>
    public sealed record ActiveRecommendationSettings(RecommendationSettings Settings, int? Version);

    /// <summary>
    /// 一次推薦計算的結果
    /// </summary>
    /// <param name="Users">有寫入推薦的會員數</param>
    /// <param name="Rows">寫入的推薦筆數</param>
    /// <param name="SettingVersion">使用的設定版本</param>
    /// <param name="ComputedAt">計算時間（UTC）</param>
    /// <param name="RelatedRows">寫入的相似作品筆數（作品詳細頁的推薦創作）</param>
    public sealed record RecommendationRunResult(int Users, int Rows, int? SettingVersion, DateTime ComputedAt, int RelatedRows = 0);

    /// <summary>
    /// 推薦排程：讀取行為資料 → 建立訊號 → 為每位活躍會員評分 → 整批取代 <see cref="UserRecommendation"/>；
    /// 同一份訊號也算出每部作品的相似作品，整批取代 <see cref="RelatedContent"/>。
    /// 由 Azure Function 定時呼叫，管理員也可以在後台立即執行。
    /// </summary>
    /// <param name="context">資料庫內容</param>
    /// <param name="scorer">評分實作；預設為 <see cref="WeightedRecommendationScorer"/></param>
    public class RecommendationEngine(ApplicationDbContext context, IRecommendationScorer? scorer = null)
    {
        private readonly IRecommendationScorer _scorer = scorer ?? new WeightedRecommendationScorer();

        /// <summary>
        /// 讀取目前啟用的設定；沒有啟用的版本或 JSON 無效時使用程式預設值
        /// </summary>
        /// <param name="context">資料庫內容</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>設定與版本</returns>
        public static async Task<ActiveRecommendationSettings> LoadActiveSettingsAsync(
            ApplicationDbContext context,
            CancellationToken cancellationToken = default)
        {
            var active = await context.RecommendationSettings
                .Where(s => s.IsActive)
                .Select(s => new { s.Version, s.SettingsJson })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            var settings = RecommendationSettings.FromJson(active?.SettingsJson);
            return settings is null
                ? new ActiveRecommendationSettings(new RecommendationSettings(), null)
                : new ActiveRecommendationSettings(settings, active!.Version);
        }

        /// <summary>
        /// 計算並寫入推薦
        /// </summary>
        /// <param name="now">現在時間（與資料庫時間同一時區，通常是 <see cref="DateTime.Now"/>）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>結果</returns>
        public async Task<RecommendationRunResult> RunAsync(DateTime now, CancellationToken cancellationToken = default)
        {
            var active = await LoadActiveSettingsAsync(context, cancellationToken);
            var settings = active.Settings;
            var input = await LoadInputAsync(now, cancellationToken);
            var corpus = new RecommendationCorpus(input, settings);

            // 活躍會員：最近登入、最近看過作品，或剛選完喜歡的分類
            var activeSince = now.AddDays(-settings.ActiveUserDays);
            var activeSinceUtc = DateTime.UtcNow.AddDays(-settings.ActiveUserDays);
            var recentLogins = context.Profiles
                .Where(p => p.LastTimeLogin >= activeSince)
                .Select(p => p.ProfileID);
            var recentViewers = context.Views
                .Where(v => v.UserId != null && v.CreateTime >= activeSince)
                .Select(v => v.UserId!);
            var newPreferences = context.ProfileCategoryPreferences
                .Where(t => t.CreatedAt >= activeSinceUtc)
                .Select(t => t.ProfileId);
            var activeIds = await recentLogins
                .Union(recentViewers)
                .Union(newPreferences)
                .ToListAsync(cancellationToken);

            var banned = (await context.Profiles
                    .Where(p => p.Banned)
                    .Select(p => p.ProfileID)
                    .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);
            var targets = activeIds
                .Where(id => !banned.Contains(id))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();

            var computedAt = DateTime.UtcNow;
            var rows = new List<UserRecommendation>();
            var users = 0;
            foreach (var profileId in targets)
            {
                var results = _scorer.Recommend(corpus, profileId);
                if (results.Count == 0)
                {
                    continue;
                }

                users++;
                rows.AddRange(results.Select((r, rank) => new UserRecommendation
                {
                    ProfileId = profileId,
                    ContentType = r.Content.Type,
                    ContentId = r.Content.Id,
                    Rank = rank,
                    Score = r.Score,
                    Reason = r.Reason.Length <= 100 ? r.Reason : r.Reason[..100],
                    SettingVersion = active.Version,
                    ComputedAt = computedAt,
                }));
            }

            var relatedRows = BuildRelatedRows(corpus, active.Version, computedAt);

            // 排程的連線有重試：遇到暫時性錯誤時，刪除與寫入整段重做
            await context.Database.CreateExecutionStrategy().ExecuteAsync(
                async token =>
                {
                    context.ChangeTracker.Clear();
                    await using var transaction = await context.Database.BeginTransactionAsync(token);
                    await context.UserRecommendations.ExecuteDeleteAsync(token);
                    await context.RelatedContents.ExecuteDeleteAsync(token);
                    context.UserRecommendations.AddRange(rows);
                    context.RelatedContents.AddRange(relatedRows);
                    // 不把資料庫產生的 ID 寫回物件，重做時才能再新增一次
                    await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
                    await transaction.CommitAsync(token);
                },
                cancellationToken);
            context.ChangeTracker.Clear();

            return new RecommendationRunResult(users, rows.Count, active.Version, computedAt, relatedRows.Count);
        }

        /// <summary>
        /// 每部可以被推薦的作品（小說與文章）的相似作品
        /// </summary>
        /// <param name="corpus">整理好的訊號</param>
        /// <param name="settingVersion">使用的設定版本</param>
        /// <param name="computedAt">計算時間（UTC）</param>
        /// <returns>要寫入的資料</returns>
        private static List<RelatedContent> BuildRelatedRows(RecommendationCorpus corpus, int? settingVersion, DateTime computedAt)
        {
            var scorer = new RelatedContentScorer();
            var rows = new List<RelatedContent>();
            foreach (var key in corpus.Contents.Keys.Order())
            {
                rows.AddRange(scorer.Related(corpus, key).Select((r, rank) => new RelatedContent
                {
                    ContentType = key.Type,
                    ContentId = key.Id,
                    RelatedContentId = r.Content.Id,
                    Rank = rank,
                    Score = r.Score,
                    Reason = r.Reason.Length <= 100 ? r.Reason : r.Reason[..100],
                    SettingVersion = settingVersion,
                    ComputedAt = computedAt,
                }));
            }

            return rows;
        }

        /// <summary>
        /// 讀取計算推薦所需的資料。只讀取未刪除、未封鎖的作品；小說至少要有一個未刪除的章節
        /// </summary>
        /// <param name="now">現在時間</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>原始資料</returns>
        public async Task<RecommendationInput> LoadInputAsync(DateTime now, CancellationToken cancellationToken = default)
        {
            // 只推薦至少有一個已發布章節的小說（排定中的章節不算，Issue #270）
            var nowUtc = now.ToUniversalTime();
            var novels = await context.Novels
                .WhereReadable(ContentViewer.Anonymous)
                .WhereHasPublishedEpisode(nowUtc)
                .Select(n => new
                {
                    n.NovelID,
                    n.Title,
                    n.ProfileID,
                    AuthorName = n.Profile!.UserName,
                    n.CreateTime,
                    n.UpdateTime,
                    n.SeriesId,
                    TagIds = n.Tags!.Where(t => t.Status == TagStatus.Approved).Select(t => t.TagId).ToList(),
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var articles = await context.Articles
                .WhereReadable(ContentViewer.Anonymous)
                .Where(a => a.Type == ArticleType.General)
                .Select(a => new
                {
                    a.ArticleID,
                    a.Title,
                    a.ProfileID,
                    AuthorName = a.Profile!.UserName,
                    a.CreateTime,
                    a.UpdateTime,
                    a.SeriesId,
                    TagIds = a.Tags!.Where(t => t.Status == TagStatus.Approved).Select(t => t.TagId).ToList(),
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var contents = novels
                .Select(n => new ContentItem(ContentKey.Novel(n.NovelID), n.Title, n.ProfileID, n.AuthorName, n.TagIds, n.CreateTime, n.UpdateTime, n.SeriesId))
                .Concat(articles.Select(a => new ContentItem(ContentKey.Article(a.ArticleID), a.Title, a.ProfileID, a.AuthorName, a.TagIds, a.CreateTime, a.UpdateTime, a.SeriesId)))
                .ToList();

            var sequelChains = await LoadSequelChainsAsync(contents.Select(c => c.Key).ToHashSet(), cancellationToken);

            var tags = await context.Tags
                .Where(t => t.Status == TagStatus.Approved)
                .Select(t => new { t.TagId, t.Name, t.IsCategory })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            var tagNames = tags.ToDictionary(t => t.TagId, t => t.Name);
            var categoryTagIds = tags.Where(t => t.IsCategory).Select(t => t.TagId).ToHashSet();

            var paidIds = await context.CoinTransactions
                .Where(t => t.TransactionType == CoinTransactionType.TopUp && t.Amount > 0)
                .Select(t => t.ProfileId)
                .Distinct()
                .ToListAsync(cancellationToken);
            var paid = paidIds.ToHashSet(StringComparer.Ordinal);

            var accounts = (await context.Profiles
                    .Select(p => new { p.ProfileID, p.EnrollmentDate, p.Banned, p.Prime })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .Select(p => new ReaderAccount(p.ProfileID, p.EnrollmentDate, p.Banned, p.Prime || paid.Contains(p.ProfileID)))
                .ToList();

            var interactions = new List<Interaction>();

            var novelViewers = await context.Set<NovelViewer>()
                .Where(v => v.ProfileID != null)
                .Select(v => new { v.ProfileID, v.NovelID, v.ViewDate })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(novelViewers.Select(v => new Interaction(v.ProfileID!, ContentKey.Novel(v.NovelID), InteractionKind.View, v.ViewDate)));

            var articleViewers = await context.Set<ArticleViewer>()
                .Where(v => v.ProfileID != null)
                .Select(v => new { v.ProfileID, v.ArticleID, v.ViewDate })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(articleViewers.Select(v => new Interaction(v.ProfileID!, ContentKey.Article(v.ArticleID), InteractionKind.View, v.ViewDate)));

            // 近 30 天的觀看紀錄（含只讀章節、沒有進作品頁的讀者），每人每部只取最後一次
            var recentViews = await context.Views
                .Where(v => v.UserId != null)
                .GroupBy(v => new { v.UserId, v.NovelId, v.ArticleId })
                .Select(g => new { g.Key.UserId, g.Key.NovelId, g.Key.ArticleId, Last = g.Max(v => v.CreateTime) })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(recentViews.Select(v => new Interaction(
                v.UserId!,
                v.NovelId is { } novelId ? ContentKey.Novel(novelId) : ContentKey.Article(v.ArticleId!.Value),
                InteractionKind.View,
                v.Last)));

            var follows = await context.Follows
                .Select(f => new { f.FollowerID, f.NovelID, f.ProfileID, f.UpdateTime })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(follows
                .Where(f => f.NovelID != null)
                .Select(f => new Interaction(f.FollowerID, ContentKey.Novel(f.NovelID!.Value), InteractionKind.Follow, f.UpdateTime)));

            var involvings = await context.Involvings
                .Where(i => i.NovelID != null || i.ArticleID != null)
                .Select(i => new { i.InvolverID, i.NovelID, i.ArticleID, i.LastTime })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(involvings.Select(i => new Interaction(
                i.InvolverID,
                i.NovelID is { } novelId ? ContentKey.Novel(novelId) : ContentKey.Article(i.ArticleID!.Value),
                InteractionKind.Involve,
                i.LastTime)));

            // 喜歡（Issue #286）
            var likes = await context.ContentLikes
                .Select(l => new { l.ProfileId, l.NovelId, l.ArticleId, l.CreateTime })
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            interactions.AddRange(likes.Select(l => new Interaction(
                l.ProfileId,
                l.NovelId is { } novelId ? ContentKey.Novel(novelId) : ContentKey.Article(l.ArticleId!.Value),
                InteractionKind.Like,
                l.CreateTime)));

            // 稍後觀看（Issue #286）：不再推薦
            var watchLater = (await context.ContentListItems
                    .Where(i => i.ContentList!.Kind == ContentListKind.WatchLater)
                    .Select(i => new { i.ContentList!.ProfileId, i.NovelId, i.ArticleId })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .Select(i => (i.ProfileId, i.NovelId is { } novelId ? ContentKey.Novel(novelId) : ContentKey.Article(i.ArticleId!.Value)))
                .ToList();

            // 私人房間裡的閱讀不算（Issue #488）
            var readings = await context.EpisodeReads
                .Where(r => !r.IsPrivate && !r.Episode!.IsDeleted)
                .Select(r => new ReadingRecord(r.ProfileId, r.Episode!.NovelID, r.ReachedEnd))
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var notInterested = (await context.RecommendationFeedbacks
                    .Select(f => new { f.ProfileId, f.ContentType, f.ContentId })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .Select(f => (f.ProfileId, new ContentKey(f.ContentType, f.ContentId)))
                .ToList();

            var preferredCategories = (await context.ProfileCategoryPreferences
                    .Where(p => p.Tag!.IsCategory)
                    .Select(p => new { p.ProfileId, p.TagId })
                    .AsNoTracking()
                    .ToListAsync(cancellationToken))
                .Select(p => (p.ProfileId, p.TagId))
                .ToList();

            return new RecommendationInput
            {
                Now = now,
                Contents = contents,
                TagNames = tagNames,
                CategoryTagIds = categoryTagIds,
                Accounts = accounts,
                Interactions = interactions,
                Readings = readings,
                AuthorFollows = follows
                    .Where(f => f.ProfileID != null)
                    .Select(f => (f.FollowerID, f.ProfileID!))
                    .ToList(),
                NotInterested = notInterested,
                WatchLater = watchLater,
                PreferredCategories = preferredCategories,
                SequelChains = sequelChains,
            };
        }

        /// <summary>
        /// 續作串（Issue #241）：讀入全部作品的前作關係（包含看不到的作品，才能跨過它們接起來），
        /// 只保留可以被推薦的內容，至少兩部的串
        /// </summary>
        /// <param name="recommendable">可以被推薦的內容</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>續作串</returns>
        private async Task<List<IReadOnlyList<ContentKey>>> LoadSequelChainsAsync(
            HashSet<ContentKey> recommendable,
            CancellationToken cancellationToken)
        {
            var novelLinks = await context.Novels
                .Select(n => new SequelLink(n.NovelID, n.PrequelNovelId))
                .ToListAsync(cancellationToken);
            var articleLinks = await context.Articles
                .Where(a => a.Type == ArticleType.General)
                .Select(a => new SequelLink(a.ArticleID, a.PrequelArticleId))
                .ToListAsync(cancellationToken);

            return SequelChains.Build(novelLinks).Select(c => c.Select(ContentKey.Novel).ToList())
                .Concat(SequelChains.Build(articleLinks).Select(c => c.Select(ContentKey.Article).ToList()))
                .Select(c => (IReadOnlyList<ContentKey>)c.Where(recommendable.Contains).ToList())
                .Where(c => c.Count >= 2)
                .ToList();
        }
    }
}
