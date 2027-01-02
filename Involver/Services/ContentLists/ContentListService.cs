using System.Linq.Expressions;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Services;

using Involver.Common;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.ContentLists;

/// <summary>
/// 清單與喜歡（Issue #286）。每位會員的自訂清單最多 <see cref="Parameters.ContentListMaxPerMember"/> 個；清單裡的作品與喜歡的數量不設上限
/// </summary>
/// <param name="context">資料庫內容</param>
public class ContentListService(ApplicationDbContext context) : IContentListService
{
    /// <summary>
    /// 稍後觀看的名稱（系統填入，不能修改）
    /// </summary>
    public const string WatchLaterTitle = "稍後觀看";

    /// <summary>
    /// 個人頁的「清單」分頁一頁幾個清單
    /// </summary>
    public const int PublicListPageSize = Parameters.ArticlePageSize;

    /// <summary>
    /// 自訂清單到達上限時的訊息
    /// </summary>
    private static readonly string TooManyListsMessage = $"自訂清單最多 {Parameters.ContentListMaxPerMember} 個，請先刪除不需要的清單";

    /// <summary>
    /// 清單項目的作品還能閱讀：未刪除、未封鎖、不是私人房間，文章只限一般文章
    /// </summary>
    private static readonly Expression<Func<ContentListItem, bool>> IsAvailableItem = i =>
        (i.NovelId != null && !i.Novel!.IsDeleted && !i.Novel.Block && i.Novel.Visibility == NovelVisibility.Public)
        || (i.ArticleId != null && !i.Article!.IsDeleted && !i.Article.Block && i.Article.Type == ArticleType.General);

    /// <summary>
    /// 喜歡的作品還能閱讀：未刪除、未封鎖、不是私人房間，文章只限一般文章
    /// </summary>
    private static readonly Expression<Func<ContentLike, bool>> IsAvailableLike = l =>
        (l.NovelId != null && !l.Novel!.IsDeleted && !l.Novel.Block && l.Novel.Visibility == NovelVisibility.Public)
        || (l.ArticleId != null && !l.Article!.IsDeleted && !l.Article.Block && l.Article.Type == ArticleType.General);

    /// <inheritdoc />
    public Task<int?> GetWatchLaterIdAsync(string profileId, CancellationToken cancellationToken = default) =>
        context.ContentLists
            .Where(l => l.ProfileId == profileId && l.Kind == ContentListKind.WatchLater)
            .Select(l => (int?)l.ContentListId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<int> GetOrCreateWatchLaterIdAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        if (await GetWatchLaterIdAsync(profileId, cancellationToken) is { } id)
        {
            return id;
        }

        var now = DateTime.Now;
        var list = new ContentList
        {
            ProfileId = profileId,
            Kind = ContentListKind.WatchLater,
            Visibility = ContentListVisibility.Private,
            Title = WatchLaterTitle,
            CreateTime = now,
            UpdateTime = now,
        };
        context.ContentLists.Add(list);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return list.ContentListId;
        }
        catch (DbUpdateException)
        {
            // 同時有兩個請求第一次使用稍後觀看：唯一索引擋下後建立的那個，改用先建立的
            context.Entry(list).State = EntityState.Detached;
            return await GetWatchLaterIdAsync(profileId, cancellationToken)
                ?? throw new InvalidOperationException($"無法建立會員 '{profileId}' 的稍後觀看");
        }
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> AddWatchLaterItemAsync(
        string profileId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        // 先確認作品能加入，避免為不能加入的作品建立空的稍後觀看
        if (!await IsWorkAvailableAsync(type, workId, cancellationToken))
        {
            return ContentListCommandResult.NotFound();
        }

        var listId = await GetOrCreateWatchLaterIdAsync(profileId, cancellationToken);
        var result = await AddItemAsync(profileId, listId, type, workId, cancellationToken);
        return result with { ListId = listId };
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> CreateAsync(string ownerId, ContentListInput input, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(ownerId);

        if (Validate(input, out var title, out var description) is { } error)
        {
            return ContentListCommandResult.Invalid(error);
        }

        var now = DateTime.Now;
        if (await CheckLimitAsync(ownerId, now, cancellationToken) is { } limitError)
        {
            return ContentListCommandResult.LimitReached(limitError);
        }

        var list = new ContentList
        {
            ProfileId = ownerId,
            Kind = ContentListKind.Custom,
            Visibility = input.Visibility,
            Title = title,
            Description = description,
            CreateTime = now,
            UpdateTime = now,
        };
        context.ContentLists.Add(list);
        await context.SaveChangesAsync(cancellationToken);
        return ContentListCommandResult.Ok(list.ContentListId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> UpdateAsync(string ownerId, int listId, ContentListInput input, CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        if (list.Kind == ContentListKind.WatchLater)
        {
            return ContentListCommandResult.Invalid("稍後觀看不能修改名稱或公開設定");
        }

        if (Validate(input, out var title, out var description) is { } error)
        {
            return ContentListCommandResult.Invalid(error);
        }

        list.Title = title;
        list.Description = description;
        list.Visibility = input.Visibility;
        list.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return ContentListCommandResult.Ok(list.ContentListId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> DeleteAsync(string ownerId, int listId, CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        if (list.Kind == ContentListKind.WatchLater)
        {
            return ContentListCommandResult.Invalid("稍後觀看不能刪除");
        }

        // 保留清單裡的作品，期限內可以復原。已刪除的清單不能再修改，所以 UpdateTime 就是刪除時間
        var now = DateTime.Now;
        list.IsDeleted = true;
        list.UpdateTime = now;
        await context.SaveChangesAsync(cancellationToken);

        // 順便清掉這位會員已經超過復原期限的清單裡的作品
        var cutoff = RestoreCutoff(now);
        await context.ContentListItems
            .Where(i => i.ContentList!.ProfileId == ownerId
                && i.ContentList.IsDeleted
                && i.ContentList.UpdateTime < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        return ContentListCommandResult.Ok(list.ContentListId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> RestoreAsync(string ownerId, int listId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return ContentListCommandResult.NotFound();
        }

        // 只有擁有者能復原自己在期限內刪除的自訂清單；其他情況一律視為找不到，不透露清單存在
        var cutoff = RestoreCutoff(DateTime.Now);
        var list = await context.ContentLists
            .FirstOrDefaultAsync(l => l.ContentListId == listId && l.ProfileId == ownerId, cancellationToken);
        if (list == null || list.Kind != ContentListKind.Custom)
        {
            return ContentListCommandResult.NotFound();
        }

        // 已經復原過（例如連點）視為成功
        if (!list.IsDeleted)
        {
            return ContentListCommandResult.Ok(list.ContentListId);
        }

        if (list.UpdateTime < cutoff)
        {
            return ContentListCommandResult.NotFound();
        }

        // 復原不會增加清單與已刪除清單的總數，只檢查使用中的數量
        if (await CountCustomAsync(ownerId, cancellationToken) >= Parameters.ContentListMaxPerMember)
        {
            return ContentListCommandResult.LimitReached(TooManyListsMessage);
        }

        list.IsDeleted = false;
        list.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return ContentListCommandResult.Ok(list.ContentListId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> AddItemAsync(
        string ownerId,
        int listId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        if (!await IsWorkAvailableAsync(type, workId, cancellationToken))
        {
            return ContentListCommandResult.NotFound();
        }

        if (await FindItemIdAsync(listId, type, workId, cancellationToken) is { } existingId)
        {
            return ContentListCommandResult.Ok(existingId);
        }

        var lastOrder = await context.ContentListItems
            .Where(i => i.ContentListId == listId)
            .MaxAsync(i => (int?)i.SortOrder, cancellationToken);
        var now = DateTime.Now;
        var item = new ContentListItem
        {
            ContentListId = listId,
            NovelId = type == RecommendationContentType.Novel ? workId : null,
            ArticleId = type == RecommendationContentType.Article ? workId : null,
            SortOrder = (lastOrder ?? -1) + 1,
            AddedTime = now,
        };
        context.ContentListItems.Add(item);
        list.UpdateTime = now;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 連點時另一個請求已經先加入，唯一索引擋下重複的那筆，結果仍是「已加入」
            context.ChangeTracker.Clear();
            if (await FindItemIdAsync(listId, type, workId, cancellationToken) is { } addedId)
            {
                return ContentListCommandResult.Ok(addedId);
            }

            throw;
        }

        return ContentListCommandResult.Ok(item.ContentListItemId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> RemoveItemAsync(string ownerId, int listId, int itemId, CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        var item = await context.ContentListItems
            .FirstOrDefaultAsync(i => i.ContentListItemId == itemId && i.ContentListId == listId, cancellationToken);
        if (item == null)
        {
            return ContentListCommandResult.Ok();
        }

        context.ContentListItems.Remove(item);
        list.UpdateTime = DateTime.Now;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // 連點時另一個請求已經先移出，結果相同
        }

        return ContentListCommandResult.Ok();
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> ReorderAsync(
        string ownerId,
        int listId,
        IReadOnlyList<int> itemIds,
        CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        var items = await context.ContentListItems
            .Where(i => i.ContentListId == listId)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.ContentListItemId)
            .ToListAsync(cancellationToken);
        var byId = items.ToDictionary(i => i.ContentListItemId);

        // 送來的順序在前（忽略不屬於這個清單或重複的 ID），其餘維持原本的相對順序
        var ordered = (itemIds ?? [])
            .Distinct()
            .Where(byId.ContainsKey)
            .Select(id => byId[id])
            .ToList();
        var placed = ordered.Select(i => i.ContentListItemId).ToHashSet();
        ordered.AddRange(items.Where(i => !placed.Contains(i.ContentListItemId)));

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].SortOrder = i;
        }

        list.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return ContentListCommandResult.Ok(list.ContentListId);
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> RemoveWatchedAsync(string ownerId, int listId, CancellationToken cancellationToken = default)
    {
        var (list, failure) = await FindOwnedAsync(ownerId, listId, cancellationToken);
        if (failure != null)
        {
            return failure;
        }

        if (list.Kind != ContentListKind.WatchLater)
        {
            return ContentListCommandResult.Invalid("只有稍後觀看可以移除已觀看的作品");
        }

        // 只算加入之後才看的：加入前就看過、想再看一次的作品不會被移除。
        // 私人房間不能加入清單；加入之後才改成私人的，在裡面讀的不算（Issue #488）
        var watched = await context.ContentListItems
            .Where(i => i.ContentListId == listId)
            .Where(i =>
                (i.ArticleId != null && context.Set<ArticleViewer>()
                    .Any(v => v.ProfileID == ownerId && v.ArticleID == i.ArticleId && v.ViewDate >= i.AddedTime))
                || (i.NovelId != null && context.Set<NovelViewer>()
                    .Any(v => v.ProfileID == ownerId && v.NovelID == i.NovelId && v.ViewDate >= i.AddedTime))
                || (i.NovelId != null && context.EpisodeReads
                    .Any(r => !r.IsPrivate && r.ProfileId == ownerId && r.Episode!.NovelID == i.NovelId && r.LastReadAt >= i.AddedTime)))
            .ToListAsync(cancellationToken);

        if (watched.Count > 0)
        {
            context.ContentListItems.RemoveRange(watched);
            list.UpdateTime = DateTime.Now;
            await context.SaveChangesAsync(cancellationToken);
        }

        return ContentListCommandResult.Ok(list.ContentListId, watched.Count) with
        {
            ItemIds = watched.Select(i => i.ContentListItemId).ToList(),
        };
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> LikeAsync(
        string profileId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        if (!await IsWorkAvailableAsync(type, workId, cancellationToken))
        {
            return ContentListCommandResult.NotFound();
        }

        if (await IsLikedAsync(profileId, type, workId, cancellationToken))
        {
            return ContentListCommandResult.Ok();
        }

        var like = new ContentLike
        {
            ProfileId = profileId,
            NovelId = type == RecommendationContentType.Novel ? workId : null,
            ArticleId = type == RecommendationContentType.Article ? workId : null,
            CreateTime = DateTime.Now,
        };
        context.ContentLikes.Add(like);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 連點時另一個請求已經先按了喜歡，唯一索引擋下重複的那筆，結果仍是「已喜歡」
            context.Entry(like).State = EntityState.Detached;
            if (!await IsLikedAsync(profileId, type, workId, cancellationToken))
            {
                throw;
            }
        }

        return ContentListCommandResult.Ok();
    }

    /// <inheritdoc />
    public async Task<ContentListCommandResult> UnlikeAsync(
        string profileId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        await LikesOf(profileId, type, workId).ExecuteDeleteAsync(cancellationToken);
        return ContentListCommandResult.Ok();
    }

    /// <inheritdoc />
    public async Task<bool> IsLikedAsync(
        string profileId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(profileId))
        {
            return false;
        }

        return await LikesOf(profileId, type, workId).AnyAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<List<ContentListMembership>> GetMembershipsAsync(
        string ownerId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        int? novelId = type == RecommendationContentType.Novel ? workId : null;
        int? articleId = type == RecommendationContentType.Article ? workId : null;

        var lists = await context.ContentLists
            .Where(l => l.ProfileId == ownerId && !l.IsDeleted)
            .OrderBy(l => l.Kind)
            .ThenByDescending(l => l.UpdateTime)
            .ThenByDescending(l => l.ContentListId)
            .Select(l => new ContentListMembership(
                l.ContentListId,
                l.Kind,
                l.Title,
                l.Visibility,
                l.Items!
                    .Where(i => (novelId != null && i.NovelId == novelId) || (articleId != null && i.ArticleId == articleId))
                    .Select(i => (int?)i.ContentListItemId)
                    .FirstOrDefault()))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (!lists.Any(l => l.Kind == ContentListKind.WatchLater))
        {
            lists.Insert(0, new ContentListMembership(null, ContentListKind.WatchLater, WatchLaterTitle, ContentListVisibility.Private, null));
        }

        return lists;
    }

    /// <inheritdoc />
    public async Task<MyListsOverview> GetOverviewAsync(string ownerId, CancellationToken cancellationToken = default)
    {
        var lists = await Summaries(context.ContentLists
                .Where(l => l.ProfileId == ownerId && !l.IsDeleted))
            .ToListAsync(cancellationToken);
        var watchLater = lists.FirstOrDefault(l => l.Kind == ContentListKind.WatchLater);

        var likedCount = await context.ContentLikes
            .Where(l => l.ProfileId == ownerId)
            .CountAsync(IsAvailableLike, cancellationToken);

        var cutoff = RestoreCutoff(DateTime.Now);
        var deleted = await context.ContentLists
            .Where(l => l.ProfileId == ownerId
                && l.IsDeleted
                && l.Kind == ContentListKind.Custom
                && l.UpdateTime >= cutoff)
            .OrderByDescending(l => l.UpdateTime)
            .ThenByDescending(l => l.ContentListId)
            .Select(l => new DeletedContentListSummary
            {
                Id = l.ContentListId,
                Title = l.Title,
                Visibility = l.Visibility,
                WorkCount = l.Items!.AsQueryable().Count(IsAvailableItem),
                DeletedTime = l.UpdateTime,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new MyListsOverview
        {
            WatchLaterId = watchLater?.Id,
            WatchLaterCount = watchLater?.WorkCount ?? 0,
            LikedCount = likedCount,
            Lists = lists.Where(l => l.Kind == ContentListKind.Custom).ToList(),
            RecentlyDeleted = deleted,
        };
    }

    /// <inheritdoc />
    public async Task<ContentListPage> GetListPageAsync(int listId, string viewerId, CancellationToken cancellationToken = default)
    {
        var list = await context.ContentLists
            .Where(l => l.ContentListId == listId && !l.IsDeleted)
            .Select(l => new
            {
                l.ContentListId,
                l.Kind,
                l.Title,
                l.Description,
                l.Visibility,
                l.ProfileId,
                OwnerName = l.Profile!.UserName,
                l.UpdateTime,
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        var isOwner = list != null && !string.IsNullOrEmpty(viewerId) && list.ProfileId == viewerId;
        if (list == null || (list.Visibility == ContentListVisibility.Private && !isOwner))
        {
            return null;
        }

        var rows = await context.ContentListItems
            .Where(i => i.ContentListId == listId)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.ContentListItemId)
            .Select(i => new WorkRow(
                i.ContentListItemId,
                i.NovelId,
                i.ArticleId,
                i.AddedTime,
                i.NovelId != null ? i.Novel!.Title : i.Article!.Title,
                i.NovelId != null ? i.Novel!.ProfileID : i.Article!.ProfileID,
                i.NovelId != null ? i.Novel!.Profile!.UserName : i.Article!.Profile!.UserName,
                i.NovelId != null ? i.Novel!.TotalViews : i.Article!.TotalViews,
                (i.NovelId != null && !i.Novel!.IsDeleted && !i.Novel.Block && i.Novel.Visibility == NovelVisibility.Public)
                    || (i.ArticleId != null && !i.Article!.IsDeleted && !i.Article.Block && i.Article.Type == ArticleType.General)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new ContentListPage
        {
            Id = list.ContentListId,
            Kind = list.Kind,
            Title = list.Title,
            Description = list.Description,
            Visibility = list.Visibility,
            OwnerId = list.ProfileId,
            OwnerName = list.OwnerName,
            IsOwner = isOwner,
            UpdateTime = list.UpdateTime,
            Works = rows.Where(r => r.Available).Select(r => r.ToWork()).ToList(),
            UnavailableCount = rows.Count(r => !r.Available),
        };
    }

    /// <inheritdoc />
    public async Task<LikedWorksPage> GetLikedAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var rows = await context.ContentLikes
            .Where(l => l.ProfileId == profileId)
            .OrderByDescending(l => l.CreateTime)
            .ThenByDescending(l => l.ContentLikeId)
            .Select(l => new WorkRow(
                null,
                l.NovelId,
                l.ArticleId,
                l.CreateTime,
                l.NovelId != null ? l.Novel!.Title : l.Article!.Title,
                l.NovelId != null ? l.Novel!.ProfileID : l.Article!.ProfileID,
                l.NovelId != null ? l.Novel!.Profile!.UserName : l.Article!.Profile!.UserName,
                l.NovelId != null ? l.Novel!.TotalViews : l.Article!.TotalViews,
                (l.NovelId != null && !l.Novel!.IsDeleted && !l.Novel.Block && l.Novel.Visibility == NovelVisibility.Public)
                    || (l.ArticleId != null && !l.Article!.IsDeleted && !l.Article.Block && l.Article.Type == ArticleType.General)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new LikedWorksPage
        {
            Works = rows.Where(r => r.Available).Select(r => r.ToWork()).ToList(),
            UnavailableCount = rows.Count(r => !r.Available),
        };
    }

    /// <inheritdoc />
    public Task<PaginatedList<ContentListSummary>> GetPublicListsAsync(string profileId, int pageIndex, CancellationToken cancellationToken = default) =>
        PaginatedList<ContentListSummary>.CreateAsync(
            Summaries(context.ContentLists
                .Where(l => l.ProfileId == profileId
                    && !l.IsDeleted
                    && l.Kind == ContentListKind.Custom
                    && l.Visibility == ContentListVisibility.Public)),
            pageIndex,
            PublicListPageSize,
            cancellationToken);

    /// <summary>
    /// 會員使用中的自訂清單數
    /// </summary>
    /// <param name="ownerId">會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>數量</returns>
    private Task<int> CountCustomAsync(string ownerId, CancellationToken cancellationToken) =>
        context.ContentLists
            .CountAsync(l => l.ProfileId == ownerId && l.Kind == ContentListKind.Custom && !l.IsDeleted, cancellationToken);

    /// <summary>
    /// 還能不能新增自訂清單
    /// </summary>
    /// <param name="ownerId">會員</param>
    /// <param name="now">現在時間</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>給使用者看的錯誤訊息；可以新增時為 null</returns>
    private async Task<string> CheckLimitAsync(string ownerId, DateTime now, CancellationToken cancellationToken)
    {
        var active = await CountCustomAsync(ownerId, cancellationToken);
        if (active >= Parameters.ContentListMaxPerMember)
        {
            return TooManyListsMessage;
        }

        var cutoff = RestoreCutoff(now);
        var deleted = await context.ContentLists
            .CountAsync(l => l.ProfileId == ownerId && l.Kind == ContentListKind.Custom && l.IsDeleted && l.UpdateTime >= cutoff, cancellationToken);
        return active + deleted >= Parameters.ContentListMaxWithDeleted
            ? $"最近 {Parameters.ContentListRestoreDays} 天刪除的清單太多，請過幾天再新增"
            : null;
    }

    /// <summary>
    /// 復原期限的起點：在這個時間之後刪除的清單還能復原
    /// </summary>
    /// <param name="now">現在時間</param>
    /// <returns>起點</returns>
    private static DateTime RestoreCutoff(DateTime now) => now.AddDays(-Parameters.ContentListRestoreDays);

    /// <summary>
    /// 檢查並整理清單名稱與說明
    /// </summary>
    /// <param name="input">輸入</param>
    /// <param name="title">去掉前後空白的名稱</param>
    /// <param name="description">去掉前後空白的說明；空白時為 null</param>
    /// <returns>錯誤訊息；正確時為 null</returns>
    private static string Validate(ContentListInput input, out string title, out string description)
    {
        title = input?.Title?.Trim() ?? string.Empty;
        description = string.IsNullOrWhiteSpace(input?.Description) ? null : input.Description.Trim();

        if (input == null || title.Length == 0)
        {
            return "請輸入清單名稱";
        }

        if (title.Length > Parameters.ArticleTitleLength)
        {
            return $"清單名稱最多 {Parameters.ArticleTitleLength} 個字";
        }

        if (description?.Length > Parameters.ContentListDescriptionLength)
        {
            return $"說明最多 {Parameters.ContentListDescriptionLength} 個字";
        }

        if (!Enum.IsDefined(input.Visibility))
        {
            return "公開設定不正確";
        }

        return null;
    }

    /// <summary>
    /// 找出目前使用者能修改的清單
    /// </summary>
    /// <param name="ownerId">目前的使用者</param>
    /// <param name="listId">清單 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>清單（追蹤中）；不能修改時為失敗的結果。別人的私人清單回傳 NotFound，不透露它存在</returns>
    private async Task<(ContentList List, ContentListCommandResult Failure)> FindOwnedAsync(
        string ownerId,
        int listId,
        CancellationToken cancellationToken)
    {
        var list = await context.ContentLists
            .FirstOrDefaultAsync(l => l.ContentListId == listId && !l.IsDeleted, cancellationToken);

        if (list == null || string.IsNullOrEmpty(ownerId)
            || (list.ProfileId != ownerId && list.Visibility == ContentListVisibility.Private))
        {
            return (null, ContentListCommandResult.NotFound());
        }

        return list.ProfileId == ownerId ? (list, null) : (null, ContentListCommandResult.Forbidden());
    }

    /// <summary>
    /// 作品能不能加入清單或按喜歡：所有人都看得到的作品；私人房間、公告與意見回饋不行
    /// </summary>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>是否可以</returns>
    private Task<bool> IsWorkAvailableAsync(RecommendationContentType type, int workId, CancellationToken cancellationToken) => type switch
    {
        RecommendationContentType.Novel => context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .AnyAsync(n => n.NovelID == workId, cancellationToken),
        RecommendationContentType.Article => context.Articles
            .WhereInteractable()
            .AnyAsync(a => a.ArticleID == workId && a.Type == ArticleType.General, cancellationToken),
        _ => Task.FromResult(false),
    };

    /// <summary>
    /// 作品在清單裡的項目 ID
    /// </summary>
    /// <param name="listId">清單 ID</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>項目 ID；不在清單裡時為 null</returns>
    private Task<int?> FindItemIdAsync(int listId, RecommendationContentType type, int workId, CancellationToken cancellationToken)
    {
        var items = context.ContentListItems.Where(i => i.ContentListId == listId);
        items = type == RecommendationContentType.Novel
            ? items.Where(i => i.NovelId == workId)
            : items.Where(i => i.ArticleId == workId);
        return items
            .Select(i => (int?)i.ContentListItemId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// 會員對某部作品的喜歡紀錄
    /// </summary>
    /// <param name="profileId">會員</param>
    /// <param name="type">作品類型</param>
    /// <param name="workId">作品 ID</param>
    /// <returns>查詢</returns>
    private IQueryable<ContentLike> LikesOf(string profileId, RecommendationContentType type, int workId)
    {
        var likes = context.ContentLikes.Where(l => l.ProfileId == profileId);
        return type == RecommendationContentType.Novel
            ? likes.Where(l => l.NovelId == workId)
            : likes.Where(l => l.ArticleId == workId);
    }

    /// <summary>
    /// 清單摘要：還能閱讀的作品數，最近更新的在前
    /// </summary>
    /// <param name="lists">清單</param>
    /// <returns>查詢</returns>
    private static IQueryable<ContentListSummary> Summaries(IQueryable<ContentList> lists) => lists
        .OrderByDescending(l => l.UpdateTime)
        .ThenByDescending(l => l.ContentListId)
        .Select(l => new ContentListSummary
        {
            Id = l.ContentListId,
            Kind = l.Kind,
            Title = l.Title,
            Description = l.Description,
            Visibility = l.Visibility,
            WorkCount = l.Items!.AsQueryable().Count(IsAvailableItem),
            UpdateTime = l.UpdateTime,
        })
        .AsNoTracking();

    /// <summary>
    /// 清單項目或喜歡的一列，含作品是否還能閱讀
    /// </summary>
    /// <param name="ItemId">清單項目 ID；喜歡為 null</param>
    /// <param name="NovelId">小說 ID</param>
    /// <param name="ArticleId">文章 ID</param>
    /// <param name="AddedTime">加入或按喜歡的時間</param>
    /// <param name="Title">標題</param>
    /// <param name="AuthorId">作者</param>
    /// <param name="AuthorName">作者用戶名</param>
    /// <param name="TotalViews">觀看數</param>
    /// <param name="Available">是否還能閱讀</param>
    private sealed record WorkRow(
        int? ItemId,
        int? NovelId,
        int? ArticleId,
        DateTime AddedTime,
        string Title,
        string AuthorId,
        string AuthorName,
        int TotalViews,
        bool Available)
    {
        /// <summary>
        /// 轉成頁面顯示用的作品
        /// </summary>
        /// <returns>作品</returns>
        public ContentListWork ToWork() => new()
        {
            ItemId = ItemId,
            Type = NovelId != null ? RecommendationContentType.Novel : RecommendationContentType.Article,
            Id = NovelId ?? ArticleId ?? 0,
            Title = Title,
            AuthorId = AuthorId,
            AuthorName = AuthorName,
            TotalViews = TotalViews,
            AddedTime = AddedTime,
        };
    }
}
