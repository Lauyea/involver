using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 主線與支線（Issue #340）。
/// 支線掛載的章節只在「同一個系列、定位是主線、未刪除」的小說裡才算數；不符合時（例如主線改成支線、支線移出系列）
/// 讀者端直接不顯示，資料保留，作者改回來就會恢復
/// </summary>
/// <param name="context">資料庫內容</param>
public class SideStoryService(ApplicationDbContext context) : ISideStoryService
{
    /// <inheritdoc />
    public async Task<SeriesPlacementForm> GetPlacementFormAsync(
        string ownerId,
        int seriesId,
        int novelId,
        CancellationToken cancellationToken = default)
    {
        var novel = await context.Novels
            .Where(n => n.NovelID == novelId && n.ProfileID == ownerId && n.SeriesId == seriesId && !n.IsDeleted)
            .Where(n => !n.Series!.IsDeleted)
            .Select(n => new
            {
                n.Title,
                SeriesTitle = n.Series!.Title,
                n.SeriesRole,
                n.SideStoryStatus,
                n.End,
                n.AnchorEpisodeID,
                n.AnchorNote,
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return null;
        }

        var mainLines = await GetMainLineEpisodesAsync(seriesId, novelId, cancellationToken);
        string keptAnchorLabel = null;
        if (novel.AnchorEpisodeID is { } anchorId && !mainLines.Any(m => m.Episodes.Any(e => e.EpisodeId == anchorId)))
        {
            keptAnchorLabel = await context.Episodes
                .Where(e => e.EpisodeID == anchorId && !e.IsDeleted)
                .Select(e => "《" + e.Novel!.Title + "》的〈" + e.Title + "〉")
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
        }

        return new SeriesPlacementForm
        {
            SeriesId = seriesId,
            SeriesTitle = novel.SeriesTitle,
            NovelId = novelId,
            NovelTitle = novel.Title,
            IsEnded = novel.End,
            Current = new SeriesPlacementInput
            {
                Role = novel.SeriesRole,
                // 表單只選完結前的狀態；完結由小說的「完結」決定
                Status = novel.SideStoryStatus.WithEnd(false),
                AnchorEpisodeId = novel.AnchorEpisodeID,
                AnchorNote = novel.AnchorNote,
            },
            MainLines = mainLines,
            KeptAnchorLabel = keptAnchorLabel,
        };
    }

    /// <inheritdoc />
    public async Task<SeriesPlacementResult> UpdatePlacementAsync(
        string ownerId,
        int seriesId,
        int novelId,
        SeriesPlacementInput input,
        CancellationToken cancellationToken = default)
    {
        input ??= new SeriesPlacementInput();
        if (!Enum.IsDefined(input.Role) || !Enum.IsDefined(input.Status))
        {
            return new SeriesPlacementResult("請選擇定位與狀態");
        }

        // 主線忽略狀態；支線的完結只由小說的「完結」決定，作品定位不存已完結
        if (input.Role.IsSideStory() && input.Status == SideStoryStatus.Completed)
        {
            return new SeriesPlacementResult("完結請到編輯作品勾選「完結」，系列會跟著顯示已完結");
        }

        var novel = await context.Novels
            .Where(n => n.NovelID == novelId && n.ProfileID == ownerId && n.SeriesId == seriesId && !n.IsDeleted)
            .Where(n => !n.Series!.IsDeleted)
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return new SeriesPlacementResult("找不到這部小說，只能設定自己系列裡的小說");
        }

        var note = string.IsNullOrWhiteSpace(input.AnchorNote) ? null : input.AnchorNote.Trim();
        if (note?.Length > Parameters.AnchorNoteLength)
        {
            return new SeriesPlacementResult($"時間點說明最多 {Parameters.AnchorNoteLength} 個字");
        }

        novel.SeriesRole = input.Role;
        if (!input.Role.IsSideStory())
        {
            // 主線不掛在別的主線上；狀態回到預設，之後改成支線時再設定
            novel.SideStoryStatus = SideStoryStatus.InProgress;
            novel.AnchorEpisodeID = null;
            novel.AnchorNote = null;
        }
        else
        {
            // 維持目前存檔的章節不再檢查：那部小說暫時不是主線時，讀者端不顯示，改回主線後就會恢復
            if (input.AnchorEpisodeId is { } episodeId && episodeId != novel.AnchorEpisodeID)
            {
                var valid = await context.Episodes
                    .AnyAsync(
                        e => e.EpisodeID == episodeId
                            && !e.IsDeleted
                            && e.NovelID != novelId
                            && e.Novel!.SeriesId == seriesId
                            && !e.Novel.IsDeleted
                            && e.Novel.SeriesRole == NovelSeriesRole.MainLine,
                        cancellationToken);
                if (!valid)
                {
                    return new SeriesPlacementResult("只能選同一個系列裡主線小說的章節");
                }
            }

            novel.SideStoryStatus = input.Status;
            novel.AnchorEpisodeID = input.AnchorEpisodeId;
            novel.AnchorNote = note;
        }

        await context.SaveChangesAsync(cancellationToken);
        return new SeriesPlacementResult(null);
    }

    /// <inheritdoc />
    public async Task<List<SideStoryLink>> GetEpisodeSideStoriesAsync(int episodeId, CancellationToken cancellationToken = default)
    {
        var episode = await context.Episodes
            .Where(e => e.EpisodeID == episodeId && !e.IsDeleted)
            .Where(e => e.Novel!.SeriesId != null && e.Novel.SeriesRole == NovelSeriesRole.MainLine && !e.Novel.Series!.IsDeleted)
            .Select(e => new { e.Novel!.SeriesId })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return [];
        }

        return await context.Novels
            .Where(n => n.AnchorEpisodeID == episodeId && n.SeriesId == episode.SeriesId)
            .Where(n => n.SeriesRole != NovelSeriesRole.MainLine && !n.IsDeleted && !n.Block)
            .OrderBy(n => n.CreateTime)
            .ThenBy(n => n.NovelID)
            .Select(n => new SideStoryLink(n.NovelID, n.Title, n.SeriesRole, n.SideStoryStatus.WithEnd(n.End), n.AnchorNote))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SideStoryNotice> GetNoticeAsync(int novelId, CancellationToken cancellationToken = default)
    {
        var novel = await context.Novels
            .Where(n => n.NovelID == novelId && n.SeriesId != null && !n.Series!.IsDeleted)
            .Where(n => n.SeriesRole != NovelSeriesRole.MainLine)
            .Select(n => new { n.SeriesId, n.SeriesRole, n.SideStoryStatus, n.End, n.AnchorEpisodeID, n.AnchorNote })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return null;
        }

        AnchorEpisodeLink anchor = null;
        if (novel.AnchorEpisodeID is { } episodeId)
        {
            var nowUtc = DateTime.UtcNow;
            var episode = await context.Episodes
                .WherePublished(nowUtc)
                .Where(e => e.EpisodeID == episodeId && !e.IsDeleted)
                .Where(e => e.Novel!.SeriesId == novel.SeriesId && e.Novel.SeriesRole == NovelSeriesRole.MainLine)
                .Where(e => !e.Novel.IsDeleted && !e.Novel.Block)
                .Select(e => new { e.EpisodeID, e.Title, e.NovelID, NovelTitle = e.Novel!.Title })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
            if (episode != null)
            {
                var number = await context.Episodes
                    .WherePublished(nowUtc)
                    .CountAsync(e => e.NovelID == episode.NovelID && !e.IsDeleted && e.EpisodeID <= episode.EpisodeID, cancellationToken);
                anchor = new AnchorEpisodeLink(episode.EpisodeID, number, episode.Title, episode.NovelID, episode.NovelTitle);
            }
        }

        return new SideStoryNotice
        {
            Role = novel.SeriesRole,
            Status = novel.SideStoryStatus.WithEnd(novel.End),
            Anchor = anchor,
            AnchorNote = novel.AnchorNote,
        };
    }

    /// <inheritdoc />
    public Task<int> ClearAnchorsForEpisodeAsync(int episodeId, CancellationToken cancellationToken = default) =>
        context.Novels
            .Where(n => n.AnchorEpisodeID == episodeId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.AnchorEpisodeID, (int?)null), cancellationToken);

    /// <inheritdoc />
    public Task<int> ClearAnchorsForNovelAsync(int novelId, CancellationToken cancellationToken = default) =>
        context.Novels
            .Where(n => n.AnchorEpisode != null && n.AnchorEpisode.NovelID == novelId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.AnchorEpisodeID, (int?)null), cancellationToken);

    /// <summary>
    /// 同系列的主線小說（不含指定的小說）與它們未刪除的章節，章節依 ID 排序並編號
    /// </summary>
    private async Task<List<MainLineNovelEpisodes>> GetMainLineEpisodesAsync(int seriesId, int excludeNovelId, CancellationToken cancellationToken)
    {
        var rows = await context.Episodes
            .Where(e => !e.IsDeleted && e.NovelID != excludeNovelId)
            .Where(e => e.Novel!.SeriesId == seriesId && !e.Novel.IsDeleted && e.Novel.SeriesRole == NovelSeriesRole.MainLine)
            .Select(e => new { e.EpisodeID, e.Title, e.PublishAt, e.NovelID, NovelTitle = e.Novel!.Title, NovelCreateTime = e.Novel.CreateTime })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var nowUtc = DateTime.UtcNow;

        return rows
            .GroupBy(r => new { r.NovelID, r.NovelTitle, r.NovelCreateTime })
            .OrderBy(g => g.Key.NovelCreateTime)
            .ThenBy(g => g.Key.NovelID)
            .Select(g => new MainLineNovelEpisodes(
                g.Key.NovelID,
                g.Key.NovelTitle,
                g.OrderBy(r => r.EpisodeID)
                    .Select((r, i) => new MainLineEpisodeOption(r.EpisodeID, i + 1, r.Title, r.PublishAt > nowUtc))
                    .ToList()))
            .ToList();
    }
}
