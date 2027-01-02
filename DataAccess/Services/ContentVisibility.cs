using System.Linq.Expressions;

using DataAccess.Common;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace DataAccess.Services
{
    /// <summary>
    /// 觀看者：判斷內容看不看得到時需要的身分
    /// </summary>
    /// <param name="ProfileId">會員 ID；未登入時為 null</param>
    /// <param name="CanModerateNovels">可以管理小說（NovelManagers、NovelAdministrators）：看得到被封鎖與已刪除的小說與章節</param>
    /// <param name="CanEditNovels">可以編輯別人的小說（NovelAdministrators）：也看得到還沒發布的章節</param>
    /// <param name="CanModerateArticles">可以管理文章、公告與意見回饋：看得到被封鎖與已刪除的</param>
    public sealed record ContentViewer(
        string? ProfileId,
        bool CanModerateNovels = false,
        bool CanEditNovels = false,
        bool CanModerateArticles = false)
    {
        /// <summary>
        /// 未登入的訪客；用這個身分篩選，留下的就是所有人都看得到的內容（公開列表、推薦、sitemap 都用它）
        /// </summary>
        public static readonly ContentViewer Anonymous = new((string?)null);
    }

    /// <summary>
    /// 會員對一部小說能做的事（Issue #396）
    /// </summary>
    /// <param name="CanInteract">能互動：投票、贊同、追蹤、Involve</param>
    /// <param name="CanComment">能發言：評論、回覆、安價</param>
    public sealed record NovelAccess(bool CanInteract, bool CanComment);

    /// <summary>
    /// 「誰看得到、誰能互動、誰能發言」的唯一規則。頁面、API 與列表都從這裡取得條件，不要自己組合 <c>IsDeleted</c>、<c>Block</c>、<c>Visibility</c> 與 <c>PublishAt</c>。
    /// <list type="bullet">
    /// <item>看得到（Readable）：已刪除的只有管理者看得到；被封鎖的只有作者與管理者看得到；私人房間（只有成員能看，Issue #396）只有作者、成員與管理者看得到；還沒發布的章節只有作者與可以編輯小說的管理員看得到</item>
    /// <item>能互動（Interactable，投票、贊同、追蹤、Involve 等）：已刪除或被封鎖的，所有人都不能，包含作者；私人房間只有作者與成員可以；還沒發布的章節只有作者可以</item>
    /// <item>能發言（Commentable，評論、回覆、安價）：能互動，而且作品沒有限制只有成員能發言，或是作者、成員</item>
    /// </list>
    /// 章節的狀態包含所屬的小說；留言、回覆與投票看它所在的作品，本身有沒有被封鎖由呼叫端另外處理
    /// </summary>
    public static class ContentVisibility
    {
        /// <summary>
        /// 看得到的小說
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>觀看者看得到的小說</returns>
        public static IQueryable<Novel> WhereReadable(this IQueryable<Novel> query, ContentViewer viewer)
            => query.Where(NovelReadable(viewer));

        /// <summary>
        /// 看得到的文章（包含公告與意見回饋，不篩選類型）
        /// </summary>
        /// <param name="query">文章查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>觀看者看得到的文章</returns>
        public static IQueryable<Article> WhereReadable(this IQueryable<Article> query, ContentViewer viewer)
            => query.Where(ArticleReadable(viewer));

        /// <summary>
        /// 看得到的章節
        /// </summary>
        /// <param name="query">章節查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>觀看者看得到的章節</returns>
        public static IQueryable<Episode> WhereReadable(this IQueryable<Episode> query, ContentViewer viewer, DateTime nowUtc)
            => query.Where(EpisodeReadable(viewer, nowUtc));

        /// <summary>
        /// 所在的章節看得到的投票
        /// </summary>
        /// <param name="query">投票查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>觀看者看得到的投票；所在的評論被封鎖的另外用 <see cref="OpenVotings.WhereCommentNotBlocked"/> 排除</returns>
        public static IQueryable<Voting> WhereReadable(this IQueryable<Voting> query, ContentViewer viewer, DateTime nowUtc)
            => query.Where(On<Voting, Episode>(v => v.Episode!, EpisodeReadable(viewer, nowUtc)));

        /// <summary>
        /// 所在的作品看得到的評論
        /// </summary>
        /// <param name="query">評論查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>觀看者看得到的評論；包含本身被封鎖的評論</returns>
        public static IQueryable<Comment> WhereReadable(this IQueryable<Comment> query, ContentViewer viewer, DateTime nowUtc)
            => query.Where(CommentReadable(viewer, nowUtc));

        /// <summary>
        /// 所在的作品看得到的回覆
        /// </summary>
        /// <param name="query">回覆查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>觀看者看得到的回覆；包含本身或上層評論被封鎖的回覆</returns>
        public static IQueryable<Message> WhereReadable(this IQueryable<Message> query, ContentViewer viewer, DateTime nowUtc)
            => query.Where(On<Message, Comment>(m => m.Comment!, CommentReadable(viewer, nowUtc)));

        /// <summary>
        /// 所在的作品看得到的贊同（評論或回覆）
        /// </summary>
        /// <param name="query">贊同查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>觀看者看得到的贊同</returns>
        public static IQueryable<Agree> WhereReadable(this IQueryable<Agree> query, ContentViewer viewer, DateTime nowUtc)
        {
            var comment = CommentReadable(viewer, nowUtc);
            return query.Where(Or(
                And(a => a.CommentID != null, On<Agree, Comment>(a => a.Comment!, comment)),
                And(a => a.MessageID != null, On<Agree, Comment>(a => a.Message!.Comment!, comment))));
        }

        /// <summary>
        /// 對象看得到的 Involve 紀錄；直接 Involve 創作者的一律列出
        /// </summary>
        /// <param name="query">Involve 紀錄查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>觀看者看得到對象的紀錄</returns>
        public static IQueryable<Involving> WhereReadable(this IQueryable<Involving> query, ContentViewer viewer)
            => query.Where(Or(
                Or(
                    i => i.NovelID == null && i.ArticleID == null,
                    And(i => i.NovelID != null, On<Involving, Novel>(i => i.Novel!, NovelReadable(viewer)))),
                And(i => i.ArticleID != null, On<Involving, Article>(i => i.Article!, ArticleReadable(viewer)))));

        /// <summary>
        /// 指向的小說看得到的資料，例如追蹤與觀看紀錄
        /// </summary>
        /// <typeparam name="T">資料的型別</typeparam>
        /// <param name="query">查詢</param>
        /// <param name="novel">指向小說的導覽屬性；一定要有值（可為 null 的外鍵要先篩掉 null）</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>小說看得到的資料</returns>
        public static IQueryable<T> WhereNovelReadable<T>(this IQueryable<T> query, Expression<Func<T, Novel>> novel, ContentViewer viewer)
            => query.Where(On(novel, NovelReadable(viewer)));

        /// <summary>
        /// 指向的文章看得到的資料，例如觀看紀錄
        /// </summary>
        /// <typeparam name="T">資料的型別</typeparam>
        /// <param name="query">查詢</param>
        /// <param name="article">指向文章的導覽屬性；一定要有值（可為 null 的外鍵要先篩掉 null）</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>文章看得到的資料</returns>
        public static IQueryable<T> WhereArticleReadable<T>(this IQueryable<T> query, Expression<Func<T, Article>> article, ContentViewer viewer)
            => query.Where(On(article, ArticleReadable(viewer)));

        /// <summary>
        /// 指向的章節看得到的資料，例如投票的票與章節引用
        /// </summary>
        /// <typeparam name="T">資料的型別</typeparam>
        /// <param name="query">查詢</param>
        /// <param name="episode">指向章節的導覽屬性；一定要有值（可為 null 的外鍵要先篩掉 null）</param>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>章節看得到的資料</returns>
        public static IQueryable<T> WhereEpisodeReadable<T>(this IQueryable<T> query, Expression<Func<T, Episode>> episode, ContentViewer viewer, DateTime nowUtc)
            => query.Where(On(episode, EpisodeReadable(viewer, nowUtc)));

        /// <summary>
        /// 至少有一個已發布、沒有刪除的章節的小說：推薦與動態不列出還沒有內容的小說（排定中的章節不算，Issue #270）
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>有章節可以讀的小說；小說本身看不看得到要另外用 <c>WhereReadable</c> 篩選</returns>
        public static IQueryable<Novel> WhereHasPublishedEpisode(this IQueryable<Novel> query, DateTime nowUtc)
            => query.Where(n => n.Episodes!.Any(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc)));

        /// <summary>
        /// 能互動的小說（追蹤、Involve）
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="profileId">要互動的會員；私人房間只有作者與成員可以</param>
        /// <returns>這位會員能互動的小說</returns>
        public static IQueryable<Novel> WhereInteractable(this IQueryable<Novel> query, string? profileId)
            => query.Where(NovelInteractable(profileId));

        /// <summary>
        /// 指向的小說能互動的資料，例如追蹤
        /// </summary>
        /// <typeparam name="T">資料的型別</typeparam>
        /// <param name="query">查詢</param>
        /// <param name="novel">指向小說的導覽屬性；一定要有值（可為 null 的外鍵要先篩掉 null）</param>
        /// <param name="profileId">要互動的會員；私人房間只有作者與成員可以</param>
        /// <returns>這位會員能互動的小說的資料</returns>
        public static IQueryable<T> WhereNovelInteractable<T>(this IQueryable<T> query, Expression<Func<T, Novel>> novel, string? profileId)
            => query.Where(On(novel, NovelInteractable(profileId)));

        /// <summary>
        /// 能發言的小說（評論）
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="profileId">要發言的會員</param>
        /// <returns>這位會員能發言的小說</returns>
        public static IQueryable<Novel> WhereCommentable(this IQueryable<Novel> query, string? profileId)
            => query.Where(NovelCommentable(profileId));

        /// <summary>
        /// 私人房間以外的小說；小說本身看不看得到要另外用 <c>WhereReadable</c> 篩選
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <returns>所有人都能看的小說</returns>
        public static IQueryable<Novel> WhereNotPrivate(this IQueryable<Novel> query)
            => query.Where(NovelNotPrivate);

        /// <summary>
        /// 能列在作品列表與搜尋結果的小說：公開的，以及觀看者自己是作者或成員的私人房間。
        /// 管理者沒有加入的私人房間不列，要管理時從作者的「創作」頁找（<see cref="WhereListedInCreations"/>，Issue #488）
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>能列出的小說；包含作者自己被封鎖的，以及管理者看得到的已刪除與被封鎖的</returns>
        public static IQueryable<Novel> WhereListed(this IQueryable<Novel> query, ContentViewer viewer)
        {
            query = query.WhereReadable(viewer);
            var profileId = viewer.ProfileId;
            return profileId == null
                ? query.WhereNotPrivate()
                : query.Where(n => n.Visibility == NovelVisibility.Public
                    || n.ProfileID == profileId
                    || n.Members!.Any(m => m.ProfileId == profileId));
        }

        /// <summary>
        /// 列在作者「創作」頁的小說：所有人都看得到的；作者本人與管理者另外看得到這位作者的私人房間，包含被封鎖的，
        /// 管理者才找得到它來解除封鎖。這一頁是作者的公開門面，私人房間的成員在這裡看不到（Issue #488）
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="authorId">作者</param>
        /// <param name="viewer">觀看者</param>
        /// <returns>這位作者要列出的小說</returns>
        public static IQueryable<Novel> WhereListedInCreations(this IQueryable<Novel> query, string authorId, ContentViewer viewer)
        {
            query = query.Where(n => n.ProfileID == authorId);
            return viewer.ProfileId == authorId || viewer.CanModerateNovels
                ? query.Where(Or(NovelOpen, n => !n.IsDeleted && n.Visibility == NovelVisibility.MembersOnly))
                : query.Where(NovelOpen);
        }

        /// <summary>
        /// 會員對一部小說能不能互動、能不能發言，給詳情頁決定要不要顯示按鈕。公開又沒有限制發言的小說不必查成員名單
        /// </summary>
        /// <param name="query">小說查詢</param>
        /// <param name="novel">小說</param>
        /// <param name="profileId">會員；未登入時為 null</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>能不能互動與發言；未登入的訪客看公開的小說時，回傳的是登入後可以做的事</returns>
        public static async Task<NovelAccess> GetAccessAsync(this IQueryable<Novel> query, Novel novel, string? profileId, CancellationToken cancellationToken = default)
        {
            if (novel.IsDeleted || novel.Block)
            {
                return new NovelAccess(CanInteract: false, CanComment: false);
            }

            if (novel.Visibility == NovelVisibility.Public && novel.CommentPolicy == NovelCommentPolicy.Everyone)
            {
                return new NovelAccess(CanInteract: true, CanComment: true);
            }

            return new NovelAccess(
                CanInteract: await query.WhereInteractable(profileId).AnyAsync(n => n.NovelID == novel.NovelID, cancellationToken),
                CanComment: await query.WhereCommentable(profileId).AnyAsync(n => n.NovelID == novel.NovelID, cancellationToken));
        }

        /// <summary>
        /// 私人房間以外的小說。閱讀、留言、投票等活動在私人房間裡不計入成就，也不發虛擬 In 幣（Issue #396）
        /// </summary>
        /// <typeparam name="T">資料的型別</typeparam>
        /// <param name="query">查詢</param>
        /// <param name="novel">指向小說的導覽屬性；一定要有值（可為 null 的外鍵要先篩掉 null）</param>
        /// <returns>指向的小說不是私人房間的資料</returns>
        public static IQueryable<T> WhereNovelNotPrivate<T>(this IQueryable<T> query, Expression<Func<T, Novel>> novel)
            => query.Where(On(novel, NovelNotPrivate));

        /// <summary>
        /// 不在私人房間裡的評論（Issue #396）
        /// </summary>
        /// <param name="query">評論查詢</param>
        /// <returns>文章的評論，以及所在的小說不是私人房間的評論</returns>
        public static IQueryable<Comment> WhereNotPrivate(this IQueryable<Comment> query)
            => query.Where(c => (c.NovelID == null || c.Novel!.Visibility == NovelVisibility.Public)
                && (c.EpisodeID == null || c.Episode!.Novel!.Visibility == NovelVisibility.Public));

        /// <summary>
        /// 能互動的文章（包含公告與意見回饋，不篩選類型）
        /// </summary>
        /// <param name="query">文章查詢</param>
        /// <returns>沒有刪除也沒有被封鎖的文章</returns>
        public static IQueryable<Article> WhereInteractable(this IQueryable<Article> query)
            => query.Where(ArticleInteractable);

        /// <summary>
        /// 能互動的章節（投票、舉辦投票）
        /// </summary>
        /// <param name="query">章節查詢</param>
        /// <param name="profileId">要互動的會員；還沒發布的章節只有作者可以</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>這位會員能互動的章節</returns>
        public static IQueryable<Episode> WhereInteractable(this IQueryable<Episode> query, string? profileId, DateTime nowUtc)
            => query.Where(EpisodeInteractable(profileId, nowUtc));

        /// <summary>
        /// 能發言的章節（評論、安價）
        /// </summary>
        /// <param name="query">章節查詢</param>
        /// <param name="profileId">要發言的會員；還沒發布的章節只有作者可以</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>這位會員能發言的章節</returns>
        public static IQueryable<Episode> WhereCommentable(this IQueryable<Episode> query, string? profileId, DateTime nowUtc)
            => query.Where(EpisodeCommentable(profileId, nowUtc));

        /// <summary>
        /// 能互動的評論（贊同）：評論沒有被封鎖，所在的作品也能互動
        /// </summary>
        /// <param name="query">評論查詢</param>
        /// <param name="profileId">要互動的會員</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>這位會員能互動的評論</returns>
        public static IQueryable<Comment> WhereInteractable(this IQueryable<Comment> query, string? profileId, DateTime nowUtc)
            => query
                .Where(c => !c.Block)
                .Where(OnContent(NovelInteractable(profileId), EpisodeInteractable(profileId, nowUtc), ArticleInteractable));

        /// <summary>
        /// 能發言的評論（回覆、安價）：評論沒有被封鎖，所在的作品也能發言
        /// </summary>
        /// <param name="query">評論查詢</param>
        /// <param name="profileId">要發言的會員</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>這位會員能發言的評論</returns>
        public static IQueryable<Comment> WhereCommentable(this IQueryable<Comment> query, string? profileId, DateTime nowUtc)
            => query
                .Where(c => !c.Block)
                .Where(OnContent(NovelCommentable(profileId), EpisodeCommentable(profileId, nowUtc), ArticleInteractable));

        /// <summary>
        /// 小說看不看得到
        /// </summary>
        /// <param name="viewer">觀看者</param>
        /// <returns>條件</returns>
        private static Expression<Func<Novel, bool>> NovelReadable(ContentViewer viewer)
        {
            // 訪客只看得到公開的；直接用它，SQL 不會多出一定不成立的條件
            if (viewer == ContentViewer.Anonymous)
            {
                return NovelOpen;
            }

            var profileId = viewer.ProfileId;
            var canModerate = viewer.CanModerateNovels;
            return n => canModerate
                || (!n.IsDeleted
                    && (n.ProfileID == profileId
                        || (!n.Block && (n.Visibility == NovelVisibility.Public || n.Members!.Any(m => m.ProfileId == profileId)))));
        }

        /// <summary>
        /// 文章看不看得到
        /// </summary>
        /// <param name="viewer">觀看者</param>
        /// <returns>條件</returns>
        private static Expression<Func<Article, bool>> ArticleReadable(ContentViewer viewer)
        {
            if (viewer == ContentViewer.Anonymous)
            {
                return ArticleInteractable;
            }

            var profileId = viewer.ProfileId;
            var canModerate = viewer.CanModerateArticles;
            return a => canModerate || (!a.IsDeleted && (!a.Block || a.ProfileID == profileId));
        }

        /// <summary>
        /// 章節看不看得到：小說看得到、章節沒有刪除（管理者例外），而且已經發布（作者與可以編輯小說的管理員例外）
        /// </summary>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>條件</returns>
        private static Expression<Func<Episode, bool>> EpisodeReadable(ContentViewer viewer, DateTime nowUtc)
        {
            if (viewer == ContentViewer.Anonymous)
            {
                return And(
                    e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc),
                    On<Episode, Novel>(e => e.Novel!, NovelOpen));
            }

            var profileId = viewer.ProfileId;
            var canModerate = viewer.CanModerateNovels;
            var canEdit = viewer.CanEditNovels;
            return And(
                e => (canModerate || !e.IsDeleted)
                    && (e.PublishAt == null || e.PublishAt <= nowUtc || canEdit || e.Novel!.ProfileID == profileId),
                On<Episode, Novel>(e => e.Novel!, NovelReadable(viewer)));
        }

        /// <summary>
        /// 評論所在的作品看不看得到
        /// </summary>
        /// <param name="viewer">觀看者</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>條件</returns>
        private static Expression<Func<Comment, bool>> CommentReadable(ContentViewer viewer, DateTime nowUtc)
            => OnContent(NovelReadable(viewer), EpisodeReadable(viewer, nowUtc), ArticleReadable(viewer));

        /// <summary>
        /// 小說是不是所有人都看得到
        /// </summary>
        private static readonly Expression<Func<Novel, bool>> NovelOpen = n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public;

        /// <summary>
        /// 小說是不是私人房間以外的
        /// </summary>
        private static readonly Expression<Func<Novel, bool>> NovelNotPrivate = n => n.Visibility == NovelVisibility.Public;

        /// <summary>
        /// 小說能不能互動
        /// </summary>
        /// <param name="profileId">要互動的會員；未登入時為 null</param>
        /// <returns>條件</returns>
        private static Expression<Func<Novel, bool>> NovelInteractable(string? profileId)
            => profileId == null
                ? NovelOpen
                : n => !n.IsDeleted
                    && !n.Block
                    && (n.Visibility == NovelVisibility.Public || n.ProfileID == profileId || n.Members!.Any(m => m.ProfileId == profileId));

        /// <summary>
        /// 小說能不能發言。只有成員能看的作品一律只有成員能發言，不看 <see cref="Novel.CommentPolicy"/>
        /// </summary>
        /// <param name="profileId">要發言的會員；未登入時為 null</param>
        /// <returns>條件</returns>
        private static Expression<Func<Novel, bool>> NovelCommentable(string? profileId)
            => n => !n.IsDeleted
                && !n.Block
                && ((n.Visibility == NovelVisibility.Public && n.CommentPolicy == NovelCommentPolicy.Everyone)
                    || n.ProfileID == profileId
                    || n.Members!.Any(m => m.ProfileId == profileId));

        /// <summary>
        /// 文章能不能互動
        /// </summary>
        private static readonly Expression<Func<Article, bool>> ArticleInteractable = a => !a.IsDeleted && !a.Block;

        /// <summary>
        /// 章節能不能互動
        /// </summary>
        /// <param name="profileId">要互動的會員</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>條件</returns>
        private static Expression<Func<Episode, bool>> EpisodeInteractable(string? profileId, DateTime nowUtc)
            => And(EpisodeActive(profileId, nowUtc), On<Episode, Novel>(e => e.Novel!, NovelInteractable(profileId)));

        /// <summary>
        /// 章節能不能發言
        /// </summary>
        /// <param name="profileId">要發言的會員</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>條件</returns>
        private static Expression<Func<Episode, bool>> EpisodeCommentable(string? profileId, DateTime nowUtc)
            => And(EpisodeActive(profileId, nowUtc), On<Episode, Novel>(e => e.Novel!, NovelCommentable(profileId)));

        /// <summary>
        /// 章節本身沒有刪除，而且已經發布（作者例外）；不看所屬的小說
        /// </summary>
        /// <param name="profileId">會員</param>
        /// <param name="nowUtc">現在時間（UTC）</param>
        /// <returns>條件</returns>
        private static Expression<Func<Episode, bool>> EpisodeActive(string? profileId, DateTime nowUtc)
            => e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= nowUtc || e.Novel!.ProfileID == profileId);

        /// <summary>
        /// 依評論掛在哪一種作品套用對應的條件
        /// </summary>
        /// <param name="novel">小說的條件</param>
        /// <param name="episode">章節的條件</param>
        /// <param name="article">文章的條件</param>
        /// <returns>評論的條件；作品已不存在的評論不符合</returns>
        private static Expression<Func<Comment, bool>> OnContent(
            Expression<Func<Novel, bool>> novel,
            Expression<Func<Episode, bool>> episode,
            Expression<Func<Article, bool>> article)
            => Or(
                Or(
                    And(c => c.NovelID != null, On<Comment, Novel>(c => c.Novel!, novel)),
                    And(c => c.EpisodeID != null, On<Comment, Episode>(c => c.Episode!, episode))),
                And(c => c.ArticleID != null, On<Comment, Article>(c => c.Article!, article)));

        /// <summary>
        /// 把相關資料的條件套用到導覽屬性，例如把小說的條件變成章節的條件。
        /// EF 不能在運算式裡呼叫自訂方法，所以直接把條件的參數換成導覽屬性
        /// </summary>
        /// <typeparam name="T">查詢的型別</typeparam>
        /// <typeparam name="TRelated">相關資料的型別</typeparam>
        /// <param name="navigation">指向相關資料的導覽屬性</param>
        /// <param name="predicate">相關資料的條件</param>
        /// <returns>查詢型別的條件</returns>
        private static Expression<Func<T, bool>> On<T, TRelated>(Expression<Func<T, TRelated>> navigation, Expression<Func<TRelated, bool>> predicate)
            => Expression.Lambda<Func<T, bool>>(
                ReplacingExpressionVisitor.Replace(predicate.Parameters[0], navigation.Body, predicate.Body),
                navigation.Parameters);

        /// <summary>
        /// 兩個條件都符合
        /// </summary>
        /// <typeparam name="T">查詢的型別</typeparam>
        /// <param name="left">條件</param>
        /// <param name="right">條件</param>
        /// <returns>合併的條件</returns>
        private static Expression<Func<T, bool>> And<T>(Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
            => Combine(left, right, Expression.AndAlso);

        /// <summary>
        /// 符合任一個條件
        /// </summary>
        /// <typeparam name="T">查詢的型別</typeparam>
        /// <param name="left">條件</param>
        /// <param name="right">條件</param>
        /// <returns>合併的條件</returns>
        private static Expression<Func<T, bool>> Or<T>(Expression<Func<T, bool>> left, Expression<Func<T, bool>> right)
            => Combine(left, right, Expression.OrElse);

        /// <summary>
        /// 合併兩個條件，共用同一個參數
        /// </summary>
        /// <typeparam name="T">查詢的型別</typeparam>
        /// <param name="left">條件</param>
        /// <param name="right">條件</param>
        /// <param name="merge">合併的方式</param>
        /// <returns>合併的條件</returns>
        private static Expression<Func<T, bool>> Combine<T>(
            Expression<Func<T, bool>> left,
            Expression<Func<T, bool>> right,
            Func<Expression, Expression, BinaryExpression> merge)
            => Expression.Lambda<Func<T, bool>>(
                merge(left.Body, ReplacingExpressionVisitor.Replace(right.Parameters[0], left.Parameters[0], right.Body)),
                left.Parameters);
    }
}
