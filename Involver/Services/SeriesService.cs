using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Recommendation;
using DataAccess.Services;
using DataAccess.Services.Sequels;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 系列與續作（Issue #241）。
/// 續作串只在同一位作者的同類型作品之間，所以計算時一次讀入作者的全部作品（只讀 ID、前作與狀態），在記憶體裡串起來。
/// </summary>
/// <param name="context">資料庫內容</param>
public class SeriesService(ApplicationDbContext context) : ISeriesService
{
    /// <summary>
    /// 作品頁「同系列的其他作品」最多幾部
    /// </summary>
    public const int OtherWorksCount = 4;

    /// <summary>
    /// 系列名稱最短的字數
    /// </summary>
    public const int TitleMinLength = 2;

    /// <inheritdoc />
    public async Task<SeriesFieldsViewModel> GetFieldsAsync(
        RecommendationContentType type,
        string ownerId,
        int? workId,
        SeriesFieldsInput input,
        CancellationToken cancellationToken = default)
    {
        var series = await context.Series
            .Where(s => s.ProfileId == ownerId && !s.IsDeleted)
            .OrderBy(s => s.Title)
            .Select(s => new SeriesOption(s.SeriesId, s.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var nodes = await LoadNodesAsync(type, [ownerId], cancellationToken);
        var links = nodes.Select(n => n.Link).ToList();
        var byId = nodes.ToDictionary(n => n.Id);
        // 先整理好再逐部檢查，作品很多時計算量才不會是件數的平方
        var sequels = SequelChains.SequelsByPrequel(links);
        var selfAndSequels = workId is { } editingId ? SequelChains.SelfAndSequels(links, editingId) : [];
        // 目前的前作即使已刪除也要列出，否則編輯其他欄位時會把續作串切斷
        var currentPrequelId = workId is { } id && byId.TryGetValue(id, out var self) ? self.PrequelId : null;
        var prequels = nodes
            .Where(n => (!n.IsDeleted || n.Id == currentPrequelId) && !selfAndSequels.Contains(n.Id))
            .Where(n => IsSequelSlotFree(sequels, byId, n.Id, workId))
            .OrderByDescending(n => n.CreateTime)
            .ThenByDescending(n => n.Id)
            .Select(n => new PrequelOption(n.Id, n.IsDeleted ? $"{n.Title}（已刪除）" : n.Title, n.SeriesId))
            .ToList();

        return new SeriesFieldsViewModel
        {
            Type = type,
            Input = input ?? new SeriesFieldsInput(),
            Series = series,
            Prequels = prequels,
            CurrentPrequelId = currentPrequelId,
        };
    }

    /// <inheritdoc />
    public async Task<SeriesAssignmentResult> ResolveAsync(
        RecommendationContentType type,
        string ownerId,
        int? workId,
        SeriesFieldsInput input,
        CancellationToken cancellationToken = default)
    {
        input ??= new SeriesFieldsInput();

        int? seriesId = null;
        Series newSeries = null;
        if (input.SeriesId == SeriesFieldsInput.NewSeriesValue)
        {
            var title = input.NewSeriesTitle?.Trim() ?? string.Empty;
            if (!IsValidTitle(title))
            {
                return Fail($"系列名稱要有 {TitleMinLength} 到 {Parameters.ArticleTitleLength} 個字");
            }

            // 同名的系列直接沿用，避免重複送出時建立兩個
            seriesId = await context.Series
                .Where(s => s.ProfileId == ownerId && !s.IsDeleted && s.Title == title)
                .Select(s => (int?)s.SeriesId)
                .FirstOrDefaultAsync(cancellationToken);
            if (seriesId == null)
            {
                var now = DateTime.Now;
                newSeries = new Series { ProfileId = ownerId, Title = title, CreateTime = now, UpdateTime = now };
                context.Series.Add(newSeries);
            }
        }
        else if (input.SeriesId is { } selected)
        {
            var exists = await context.Series
                .AnyAsync(s => s.SeriesId == selected && s.ProfileId == ownerId && !s.IsDeleted, cancellationToken);
            if (!exists)
            {
                return Fail("找不到這個系列");
            }

            seriesId = selected;
        }

        if (input.PrequelId is { } prequelId)
        {
            var nodes = await LoadNodesAsync(type, [ownerId], cancellationToken);
            var links = nodes.Select(n => n.Link).ToList();
            var byId = nodes.ToDictionary(n => n.Id);
            var prequel = byId.GetValueOrDefault(prequelId);
            // 已刪除的作品只能維持為目前的前作，不能新選
            var currentPrequelId = workId is { } id && byId.TryGetValue(id, out var self) ? self.PrequelId : null;
            if (prequel == null || (prequel.IsDeleted && prequelId != currentPrequelId))
            {
                return Fail("找不到這部前作，前作只能是自己的同類型作品");
            }

            if (prequelId == workId)
            {
                return Fail("不能把自己設成前作");
            }

            var sequels = SequelChains.SequelsByPrequel(links);
            if (!IsSequelSlotFree(sequels, byId, prequelId, workId))
            {
                return Fail($"《{prequel.Title}》已經有續作了");
            }

            if (SequelChains.WouldCreateCycle(links, workId, prequelId))
            {
                return Fail("不能把自己的續作設成前作");
            }

            // 前作目前的續作已刪除：讓出位置給新的續作（已刪除的作品不再接在前作後面）
            if (sequels.TryGetValue(prequelId, out var deletedSequel) && deletedSequel != workId)
            {
                await DetachAsync(type, deletedSequel, cancellationToken);
            }
        }

        return new SeriesAssignmentResult
        {
            SeriesId = seriesId,
            NewSeries = newSeries,
            PrequelId = input.PrequelId,
        };

        static SeriesAssignmentResult Fail(string message) => new() { ErrorMessage = message };
    }

    /// <inheritdoc />
    public async Task<WorkSeriesInfo> GetWorkInfoAsync(RecommendationContentType type, int workId, CancellationToken cancellationToken = default)
    {
        var work = type == RecommendationContentType.Novel
            ? await context.Novels
                .Where(n => n.NovelID == workId)
                .Select(n => new { n.ProfileID, n.SeriesId, n.SeriesRole, SideStoryStatus = n.SideStoryStatus.WithEnd(n.End) })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken)
            : await context.Articles
                .Where(a => a.ArticleID == workId && a.Type == ArticleType.General)
                .Select(a => new { a.ProfileID, a.SeriesId, SeriesRole = NovelSeriesRole.MainLine, SideStoryStatus = SideStoryStatus.InProgress })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
        if (work == null)
        {
            return new WorkSeriesInfo { Type = type };
        }

        var nodes = await LoadNodesAsync(type, [work.ProfileID], cancellationToken);
        var byId = nodes.ToDictionary(n => n.Id);
        // 作者看自己被封鎖的作品時，作品本身仍然留在串裡
        var chain = SequelChains.ChainOf(
            nodes.Select(n => n.Link),
            workId,
            id => id == workId || byId[id].IsVisible);
        var index = chain.IndexOf(workId);
        var inChain = chain.Count >= 2 && index >= 0;

        SeriesOption series = null;
        IReadOnlyList<WorkLink> others = [];
        if (work.SeriesId is { } seriesId)
        {
            series = await context.Series
                .Where(s => s.SeriesId == seriesId && !s.IsDeleted)
                .Select(s => new SeriesOption(s.SeriesId, s.Title))
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (series != null)
            {
                var exclude = chain.Append(workId).ToHashSet();
                others = await GetOtherWorksAsync(seriesId, type, exclude, cancellationToken);
            }
        }

        return new WorkSeriesInfo
        {
            Type = type,
            Series = series,
            Role = work.SeriesRole,
            Status = work.SideStoryStatus,
            Position = inChain ? index + 1 : 0,
            ChainLength = inChain ? chain.Count : 0,
            Prequel = inChain && index > 0 ? Link(byId[chain[index - 1]]) : null,
            Sequel = inChain && index < chain.Count - 1 ? Link(byId[chain[index + 1]]) : null,
            OtherWorks = others,
        };

        WorkLink Link(WorkNode node) => new(type, node.Id, node.Title);
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, int>> GetChainPositionsAsync(
        RecommendationContentType type,
        IEnumerable<int> ids,
        CancellationToken cancellationToken = default)
    {
        var idSet = ids.ToHashSet();
        if (idSet.Count == 0)
        {
            return [];
        }

        // 只有設了前作、或被設成前作的作品才可能在續作串裡
        List<string> owners;
        if (type == RecommendationContentType.Novel)
        {
            owners = await context.Novels
                .Where(n => idSet.Contains(n.NovelID))
                .Where(n => n.PrequelNovelId != null || context.Novels.Any(s => s.PrequelNovelId == n.NovelID))
                .Select(n => n.ProfileID)
                .Distinct()
                .ToListAsync(cancellationToken);
        }
        else
        {
            owners = await context.Articles
                .Where(a => idSet.Contains(a.ArticleID))
                .Where(a => a.PrequelArticleId != null || context.Articles.Any(s => s.PrequelArticleId == a.ArticleID))
                .Select(a => a.ProfileID)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        if (owners.Count == 0)
        {
            return [];
        }

        var nodes = await LoadNodesAsync(type, owners, cancellationToken);
        return ChainPositions(nodes, n => n.IsVisible)
            .Where(p => idSet.Contains(p.Key))
            .ToDictionary(p => p.Key, p => p.Value.Position);
    }

    /// <inheritdoc />
    public async Task<SeriesPageData> GetSeriesPageAsync(int seriesId, bool includeBlocked = false, CancellationToken cancellationToken = default)
    {
        var series = await context.Series
            .Where(s => s.SeriesId == seriesId && !s.IsDeleted)
            .Select(s => new { s.SeriesId, s.Title, s.Description, s.ProfileId, AuthorName = s.Profile!.UserName })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (series == null)
        {
            return null;
        }

        bool Shown(WorkNode node) => includeBlocked ? !node.IsDeleted : node.IsVisible;

        var novels = await LoadNodesAsync(RecommendationContentType.Novel, [series.ProfileId], cancellationToken);
        var articles = await LoadNodesAsync(RecommendationContentType.Article, [series.ProfileId], cancellationToken);

        return new SeriesPageData
        {
            SeriesId = series.SeriesId,
            Title = series.Title,
            Description = series.Description,
            AuthorId = series.ProfileId,
            AuthorName = series.AuthorName,
            Novels = OrderForSeries(RecommendationContentType.Novel, novels, seriesId, Shown),
            Articles = OrderForSeries(RecommendationContentType.Article, articles, seriesId, Shown),
        };
    }

    /// <inheritdoc />
    public async Task<List<SeriesSummary>> GetAuthorSeriesAsync(string ownerId, bool onlyWithWorks = false, CancellationToken cancellationToken = default)
    {
        var rows = await context.Series
            .Where(s => s.ProfileId == ownerId && !s.IsDeleted)
            .Select(s => new
            {
                s.SeriesId,
                s.Title,
                s.Description,
                s.UpdateTime,
                NovelCount = s.Novels!.Count(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public),
                ArticleCount = s.Articles!.Count(a => !a.IsDeleted && !a.Block && a.Type == ArticleType.General),
                NovelViews = s.Novels!.Where(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public).Sum(n => (int?)n.TotalViews) ?? 0,
                ArticleViews = s.Articles!.Where(a => !a.IsDeleted && !a.Block && a.Type == ArticleType.General).Sum(a => (int?)a.TotalViews) ?? 0,
                LastNovel = s.Novels!.Where(n => !n.IsDeleted).Max(n => (DateTime?)n.UpdateTime),
                LastArticle = s.Articles!.Where(a => !a.IsDeleted).Max(a => (DateTime?)a.UpdateTime),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => !onlyWithWorks || r.NovelCount + r.ArticleCount > 0)
            .Select(r => new SeriesSummary
            {
                SeriesId = r.SeriesId,
                Title = r.Title,
                Description = r.Description,
                NovelCount = r.NovelCount,
                ArticleCount = r.ArticleCount,
                TotalViews = r.NovelViews + r.ArticleViews,
                UpdateTime = new[] { r.UpdateTime, r.LastNovel ?? DateTime.MinValue, r.LastArticle ?? DateTime.MinValue }.Max(),
            })
            .OrderByDescending(r => r.UpdateTime)
            .ThenBy(r => r.SeriesId)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<List<WorkLink>> GetUnassignedWorksAsync(string ownerId, CancellationToken cancellationToken = default)
    {
        var novels = await context.Novels
            .Where(n => n.ProfileID == ownerId && !n.IsDeleted && n.SeriesId == null)
            .OrderByDescending(n => n.CreateTime)
            .Select(n => new WorkLink(RecommendationContentType.Novel, n.NovelID, n.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var articles = await context.Articles
            .Where(a => a.ProfileID == ownerId && !a.IsDeleted && a.Type == ArticleType.General && a.SeriesId == null)
            .OrderByDescending(a => a.CreateTime)
            .Select(a => new WorkLink(RecommendationContentType.Article, a.ArticleID, a.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return [.. novels, .. articles];
    }

    /// <inheritdoc />
    public async Task<SeriesCommandResult> CreateAsync(string ownerId, string title, string description, CancellationToken cancellationToken = default)
    {
        var error = ValidateTitleAndDescription(ref title, ref description);
        if (error != null)
        {
            return new SeriesCommandResult(error);
        }

        if (await context.Series.AnyAsync(s => s.ProfileId == ownerId && !s.IsDeleted && s.Title == title, cancellationToken))
        {
            return new SeriesCommandResult("你已經有同名的系列");
        }

        var now = DateTime.Now;
        var series = new Series { ProfileId = ownerId, Title = title, Description = description, CreateTime = now, UpdateTime = now };
        context.Series.Add(series);
        await context.SaveChangesAsync(cancellationToken);
        return new SeriesCommandResult(null, series.SeriesId);
    }

    /// <inheritdoc />
    public async Task<SeriesCommandResult> UpdateAsync(
        string ownerId,
        int seriesId,
        string title,
        string description,
        CancellationToken cancellationToken = default)
    {
        var error = ValidateTitleAndDescription(ref title, ref description);
        if (error != null)
        {
            return new SeriesCommandResult(error, seriesId);
        }

        var series = await FindOwnSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return new SeriesCommandResult("找不到這個系列", seriesId);
        }

        if (await context.Series.AnyAsync(
                s => s.ProfileId == ownerId && !s.IsDeleted && s.Title == title && s.SeriesId != seriesId,
                cancellationToken))
        {
            return new SeriesCommandResult("你已經有同名的系列", seriesId);
        }

        series.Title = title;
        series.Description = description;
        series.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return new SeriesCommandResult(null, seriesId);
    }

    /// <inheritdoc />
    public async Task<SeriesCommandResult> DeleteAsync(string ownerId, int seriesId, CancellationToken cancellationToken = default)
    {
        var series = await FindOwnSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return new SeriesCommandResult("找不到這個系列", seriesId);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Novels
            .Where(n => n.SeriesId == seriesId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.SeriesId, (int?)null), cancellationToken);
        await context.Articles
            .Where(a => a.SeriesId == seriesId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SeriesId, (int?)null), cancellationToken);
        series.IsDeleted = true;
        series.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new SeriesCommandResult(null, seriesId);
    }

    /// <inheritdoc />
    public async Task<SeriesCommandResult> AddWorksAsync(
        string ownerId,
        int seriesId,
        IEnumerable<int> novelIds,
        IEnumerable<int> articleIds,
        CancellationToken cancellationToken = default)
    {
        var series = await FindOwnSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return new SeriesCommandResult("找不到這個系列", seriesId);
        }

        var novels = (novelIds ?? []).Distinct().ToList();
        var articles = (articleIds ?? []).Distinct().ToList();
        if (novels.Count + articles.Count == 0)
        {
            return new SeriesCommandResult("請勾選要加入的作品", seriesId);
        }

        // 只更新作者自己、未刪除的作品；公告與意見回饋不能加入
        await context.Novels
            .Where(n => novels.Contains(n.NovelID) && n.ProfileID == ownerId && !n.IsDeleted)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.SeriesId, seriesId), cancellationToken);
        await context.Articles
            .Where(a => articles.Contains(a.ArticleID) && a.ProfileID == ownerId && !a.IsDeleted && a.Type == ArticleType.General)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SeriesId, seriesId), cancellationToken);
        series.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return new SeriesCommandResult(null, seriesId);
    }

    /// <inheritdoc />
    public async Task<SeriesCommandResult> RemoveWorkAsync(
        string ownerId,
        int seriesId,
        RecommendationContentType type,
        int workId,
        CancellationToken cancellationToken = default)
    {
        var series = await FindOwnSeriesAsync(ownerId, seriesId, cancellationToken);
        if (series == null)
        {
            return new SeriesCommandResult("找不到這個系列", seriesId);
        }

        var updated = type == RecommendationContentType.Novel
            ? await context.Novels
                .Where(n => n.NovelID == workId && n.SeriesId == seriesId && n.ProfileID == ownerId)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.SeriesId, (int?)null), cancellationToken)
            : await context.Articles
                .Where(a => a.ArticleID == workId && a.SeriesId == seriesId && a.ProfileID == ownerId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.SeriesId, (int?)null), cancellationToken);
        if (updated == 0)
        {
            return new SeriesCommandResult("這部作品不在系列裡", seriesId);
        }

        series.UpdateTime = DateTime.Now;
        await context.SaveChangesAsync(cancellationToken);
        return new SeriesCommandResult(null, seriesId);
    }

    /// <summary>
    /// 作品與前作關係、狀態（不含內容）
    /// </summary>
    private sealed record WorkNode(
        int Id,
        int? PrequelId,
        string Title,
        int? SeriesId,
        bool IsDeleted,
        bool Blocked,
        DateTime CreateTime,
        int TotalViews,
        NovelSeriesRole Role = NovelSeriesRole.MainLine,
        SideStoryStatus Status = SideStoryStatus.InProgress,
        bool IsPrivate = false)
    {
        /// <summary>
        /// 前作關係
        /// </summary>
        public SequelLink Link => new(Id, PrequelId);

        /// <summary>
        /// 讀者看得到（未刪除、未封鎖、不是私人房間）
        /// </summary>
        public bool IsVisible => !IsDeleted && !Blocked && !IsPrivate;
    }

    /// <summary>
    /// 讀入作者們的全部同類型作品（包含已刪除與封鎖的作品，才能跨過它們把續作串接起來）。
    /// 文章只讀一般文章：公告與意見回饋不能當前作或續作
    /// </summary>
    private async Task<List<WorkNode>> LoadNodesAsync(
        RecommendationContentType type,
        IReadOnlyCollection<string> ownerIds,
        CancellationToken cancellationToken)
    {
        if (type == RecommendationContentType.Novel)
        {
            return await context.Novels
                .Where(n => ownerIds.Contains(n.ProfileID))
                .Select(n => new WorkNode(
                    n.NovelID,
                    n.PrequelNovelId,
                    n.Title,
                    n.SeriesId,
                    n.IsDeleted,
                    n.Block,
                    n.CreateTime,
                    n.TotalViews,
                    n.SeriesRole,
                    n.SideStoryStatus.WithEnd(n.End),
                    n.Visibility == NovelVisibility.MembersOnly))
                .AsNoTracking()
                .ToListAsync(cancellationToken);
        }

        return await context.Articles
            .Where(a => ownerIds.Contains(a.ProfileID) && a.Type == ArticleType.General)
            .Select(a => new WorkNode(a.ArticleID, a.PrequelArticleId, a.Title, a.SeriesId, a.IsDeleted, a.Block, a.CreateTime, a.TotalViews))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 每部作品在續作串中的位置；只算看得到的作品，串裡至少要有兩部
    /// </summary>
    /// <returns>作品 ID → (串的第一部, 位置)</returns>
    private static Dictionary<int, (int Root, int Position)> ChainPositions(List<WorkNode> nodes, Func<WorkNode, bool> isShown)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var result = new Dictionary<int, (int Root, int Position)>();
        foreach (var chain in SequelChains.Build(nodes.Select(n => n.Link)))
        {
            var shown = chain.Where(id => isShown(byId[id])).ToList();
            if (shown.Count < 2)
            {
                continue;
            }

            for (var i = 0; i < shown.Count; i++)
            {
                result[shown[i]] = (shown[0], i + 1);
            }
        }

        return result;
    }

    /// <summary>
    /// 系列頁的排序：依發布時間排序，同一串續作排在一起（依該串在系列中最早的發布時間），串內依位置
    /// </summary>
    private static List<SeriesWorkItem> OrderForSeries(
        RecommendationContentType type,
        List<WorkNode> nodes,
        int seriesId,
        Func<WorkNode, bool> isShown)
    {
        var positions = ChainPositions(nodes, isShown);
        return nodes
            .Where(n => n.SeriesId == seriesId && isShown(n))
            .GroupBy(n => positions.TryGetValue(n.Id, out var p) ? p.Root : n.Id)
            .OrderBy(g => g.Min(n => n.CreateTime))
            .ThenBy(g => g.Key)
            .SelectMany(g => g.OrderBy(n => positions.TryGetValue(n.Id, out var p) ? p.Position : 0).ThenBy(n => n.Id))
            .Select(n => new SeriesWorkItem
            {
                Type = type,
                Id = n.Id,
                Title = n.Title,
                CreateTime = n.CreateTime,
                TotalViews = n.TotalViews,
                ChainPosition = positions.TryGetValue(n.Id, out var p) ? p.Position : 0,
                Blocked = n.Blocked,
                IsPrivate = n.IsPrivate,
                Role = n.Role,
                Status = n.Status,
            })
            .ToList();
    }

    /// <summary>
    /// 同系列的其他作品：看得到的小說與文章，最近更新的在前
    /// </summary>
    private async Task<List<WorkLink>> GetOtherWorksAsync(
        int seriesId,
        RecommendationContentType type,
        HashSet<int> excludeSameType,
        CancellationToken cancellationToken)
    {
        var novelExclude = type == RecommendationContentType.Novel ? excludeSameType.ToList() : [];
        var articleExclude = type == RecommendationContentType.Article ? excludeSameType.ToList() : [];

        var novels = await context.Novels
            .WhereReadable(ContentViewer.Anonymous)
            .Where(n => n.SeriesId == seriesId && !novelExclude.Contains(n.NovelID))
            .OrderByDescending(n => n.UpdateTime)
            .Take(OtherWorksCount)
            .Select(n => new { Link = new WorkLink(RecommendationContentType.Novel, n.NovelID, n.Title), n.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var articles = await context.Articles
            .WhereReadable(ContentViewer.Anonymous)
            .Where(a => a.SeriesId == seriesId && a.Type == ArticleType.General && !articleExclude.Contains(a.ArticleID))
            .OrderByDescending(a => a.UpdateTime)
            .Take(OtherWorksCount)
            .Select(a => new { Link = new WorkLink(RecommendationContentType.Article, a.ArticleID, a.Title), a.UpdateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return novels.Concat(articles)
            .OrderByDescending(w => w.UpdateTime)
            .Take(OtherWorksCount)
            .Select(w => w.Link)
            .ToList();
    }

    /// <summary>
    /// 作品還能不能接續作：沒有續作、續作就是正在編輯的作品，或續作已經刪除而且後面沒有再接作品
    /// （已刪除的作品後面還有續作時，它負責把前後接起來，不能讓出位置）
    /// </summary>
    /// <param name="sequels">作品 ID → 續作 ID</param>
    /// <param name="byId">作者的作品</param>
    /// <param name="prequelId">要當前作的作品</param>
    /// <param name="workId">正在編輯的作品；新作品為 null</param>
    /// <returns>可以接時為 true</returns>
    private static bool IsSequelSlotFree(Dictionary<int, int> sequels, Dictionary<int, WorkNode> byId, int prequelId, int? workId) =>
        !sequels.TryGetValue(prequelId, out var sequel)
        || sequel == workId
        || (byId.TryGetValue(sequel, out var node) && node.IsDeleted && !sequels.ContainsKey(sequel));

    /// <summary>
    /// 解除已刪除作品的前作關係，讓前作可以接新的續作（唯一索引不允許兩部續作）
    /// </summary>
    private Task<int> DetachAsync(RecommendationContentType type, int workId, CancellationToken cancellationToken) =>
        type == RecommendationContentType.Novel
            ? context.Novels
                .Where(n => n.NovelID == workId && n.IsDeleted)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.PrequelNovelId, (int?)null), cancellationToken)
            : context.Articles
                .Where(a => a.ArticleID == workId && a.IsDeleted)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.PrequelArticleId, (int?)null), cancellationToken);

    /// <summary>
    /// 找出自己的、未刪除的系列（追蹤中，可以直接修改）
    /// </summary>
    private Task<Series> FindOwnSeriesAsync(string ownerId, int seriesId, CancellationToken cancellationToken) =>
        context.Series.FirstOrDefaultAsync(s => s.SeriesId == seriesId && s.ProfileId == ownerId && !s.IsDeleted, cancellationToken);

    /// <summary>
    /// 系列名稱的長度是否符合
    /// </summary>
    private static bool IsValidTitle(string title) =>
        title.Length >= TitleMinLength && title.Length <= Parameters.ArticleTitleLength;

    /// <summary>
    /// 整理並檢查名稱與說明
    /// </summary>
    /// <returns>錯誤訊息；通過時為 null</returns>
    private static string ValidateTitleAndDescription(ref string title, ref string description)
    {
        title = title?.Trim() ?? string.Empty;
        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();

        if (!IsValidTitle(title))
        {
            return $"系列名稱要有 {TitleMinLength} 到 {Parameters.ArticleTitleLength} 個字";
        }

        if (description?.Length > Parameters.SeriesDescriptionLength)
        {
            return $"說明最多 {Parameters.SeriesDescriptionLength} 個字";
        }

        return null;
    }
}