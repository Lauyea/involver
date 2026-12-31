using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Services;

using Involver.Authorization.Comment;
using Involver.Authorization.Novel;
using Involver.Authorization.Voting;
using Involver.Common;
using Involver.Extensions;
using Involver.Helpers;
using Involver.Models.ViewModels;
using Involver.Models.ViewModels.Lists;
using Involver.Services;
using Involver.Services.Recommendations;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

using ReverseMarkdown;

namespace Involver.Pages.Episodes;

[AllowAnonymous]
public class DetailsModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
IMissionService missionService,
IEpisodeReadService episodeReadService,
ISeriesService seriesService,
ISideStoryService sideStoryService,
ICharacterRecruitmentService recruitmentService,
IResultCitationService citationService,
IAnkaService ankaService,
VotingEndService votingEndService) : DI_BasePageModel(context, authorizationService, userManager, achievementService), IHasPageMeta
{
    public Episode Episode { get; set; }

    /// <summary>
    /// 分享預覽卡與搜尋引擎用的資訊（Issue #297）
    /// </summary>
    public PageMeta PageMeta { get; private set; }

    public Episode PreviousEpisode { get; set; }

    public Episode NextEpisode { get; set; }

    /// <summary>
    /// 章節導覽（上一章、目錄、下一章）的資料；正文結尾與留言區後面共用（Issue #403）
    /// </summary>
    /// <param name="ariaLabel">導覽的無障礙名稱</param>
    /// <returns>章節導覽的資料</returns>
    public ReaderNavViewModel GetReaderNav(string ariaLabel) => new(
        Novel.NovelID,
        PreviousEpisode == null ? null : new ReaderNavViewModel.EpisodeLink(PreviousEpisode.EpisodeID, PreviousEpisode.Title),
        NextEpisode == null ? null : new ReaderNavViewModel.EpisodeLink(NextEpisode.EpisodeID, NextEpisode.Title),
        ariaLabel);

    /// <summary>
    /// 這一篇依哪次投票的結果寫成（作者標記）；沒有標記或讀者看不到那場投票時為 null
    /// </summary>
    public BasedOnVotingLink BasedOnVoting { get; private set; }

    /// <summary>
    /// 章節開頭「依哪場投票寫成」的連結
    /// </summary>
    /// <param name="VotingId">投票 ID</param>
    /// <param name="Title">投票標題</param>
    /// <param name="EpisodeId">投票所在的章節 ID</param>
    public sealed record BasedOnVotingLink(int VotingId, string Title, int EpisodeId);

    public Novel Novel { get; set; }

    /// <summary>
    /// 最後一章才有：小說的續作與同系列的其他作品（Issue #241）
    /// </summary>
    public WorkSeriesInfo SeriesInfo { get; set; }

    /// <summary>
    /// 主線章節末尾「這段時間發生的支線」（Issue #340）
    /// </summary>
    public List<SideStoryLink> SideStories { get; private set; } = [];

    /// <summary>
    /// 這一章出場的讀者原創角色（Issue #340）
    /// </summary>
    public List<EpisodeCharacterCredit> CharacterCredits { get; private set; } = [];

    /// <summary>
    /// 主線章節引用的支線結果（Issue #340 影響回流）
    /// </summary>
    public List<EpisodeCitationLink> Citations { get; private set; } = [];

    public List<Voting> Votings { get; set; }

    public string UserID { get; set; }

    public bool CanCreateVoting { get; set; } = false;

    /// <summary>
    /// 章節或小說不公開的原因；只有作者與管理者會看到
    /// </summary>
    public ContentStatusNotice StatusNotice { get; private set; }

    /// <summary>
    /// 登入者對這部作品能不能互動、能不能發言（Issue #396）
    /// </summary>
    public NovelAccess Access { get; private set; }

    /// <summary>
    /// 作品是私人房間：不輸出分享資訊、不記觀看與閱讀紀錄，也不能加入清單
    /// </summary>
    public bool IsPrivate => Novel.Visibility == NovelVisibility.MembersOnly;

    /// <summary>
    /// 章節排定中、尚未發布（Issue #270）。只有作者與可以編輯小說的管理員看得到這種章節
    /// </summary>
    public bool IsSchedulePending { get; set; }

    /// <summary>
    /// 登入者能不能評論與舉辦投票，和 <see cref="ContentVisibility"/> 的能發言一致：
    /// 不公開的章節都不行，只有成員能發言的作品只有作者與成員可以，排定中的章節只有小說的作者可以，管理員只能看
    /// </summary>
    public bool CanComment => !StatusNotice.IsHidden && Access.CanComment && (!IsSchedulePending || (UserID != null && Novel.ProfileID == UserID));

    /// <summary>
    /// 排定的發布時間（台灣時間），<see cref="IsSchedulePending"/> 時才有值
    /// </summary>
    public DateTime? ScheduledAtTaiwan { get; set; }

    /// <summary>
    /// 這一章是第幾章（以目前使用者看得到的章節計算）
    /// </summary>
    public int EpisodeNumber { get; private set; }

    /// <summary>
    /// 目前使用者看得到的章節總數
    /// </summary>
    public int EpisodeCount { get; private set; }

    /// <summary>
    /// 估計的閱讀時間（分鐘）；沒有內容時為 0
    /// </summary>
    public int ReadingMinutes { get; private set; }

    /// <summary>
    /// 標題下方的圖示按鈕列
    /// </summary>
    public ContentToolbarViewModel Toolbar { get; private set; }

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex, CancellationToken cancellationToken)
    {
        UserID = UserManager.GetUserId(User);

        if (id == null)
        {
            return NotFound();
        }

        // 已刪除、被封鎖或還沒發布的章節，看不到的人一律當作不存在
        var nowUtc = DateTime.UtcNow;
        Episode = await Context.Episodes
            .Include(e => e.Novel)
            .WhereReadable(User.ToContentViewer(UserID), nowUtc)
            .FirstOrDefaultAsync(m => m.EpisodeID == id, cancellationToken);

        // 章節不存在時要先回 404，再讀 Episode.Novel
        if (Episode == null)
        {
            return NotFound();
        }

        Novel = Episode.Novel;
        StatusNotice = new ContentStatusNotice(Episode.IsDeleted || Novel.IsDeleted, Novel.Block);
        Access = await Context.Novels.GetAccessAsync(Novel, UserID, cancellationToken);

        // 排定中的章節只有作者與可以編輯小說的管理員看得到
        var canSeeScheduled = (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Update)).Succeeded;
        IsSchedulePending = !Episode.IsPublished(nowUtc);

        if (IsSchedulePending)
        {
            ScheduledAtTaiwan = EpisodePublishing.UtcToTaiwan(Episode.PublishAt!.Value);
        }

        PreviousEpisode = await Context.Episodes
            .WhereVisible(nowUtc, canSeeScheduled)
            .Where(e => e.NovelID == Novel.NovelID)
            .Where(e => e.EpisodeID < id)
            .Where(e => !e.IsDeleted)
            .OrderByDescending(e => e.EpisodeID)
            .FirstOrDefaultAsync(cancellationToken);

        NextEpisode = await Context.Episodes
            .WhereVisible(nowUtc, canSeeScheduled)
            .Where(e => e.NovelID == Novel.NovelID)
            .Where(e => e.EpisodeID > id)
            .Where(e => !e.IsDeleted)
            .OrderBy(e => e.EpisodeID)
            .FirstOrDefaultAsync(cancellationToken);

        // 作者標記了這一篇依哪次投票寫成時，在章節開頭連回那場投票；投票所在的章節被刪除、還沒發布，或所在的評論被封鎖時不顯示
        if (Episode.BasedOnVotingID is { } basedOnVotingId)
        {
            BasedOnVoting = await Context.Votings
                .Where(v => v.VotingID == basedOnVotingId && v.Episode!.NovelID == Novel.NovelID && !v.Episode.IsDeleted)
                .Where(v => v.Episode!.PublishAt == null || v.Episode.PublishAt <= nowUtc || canSeeScheduled)
                .WhereCommentNotBlocked()
                .Select(v => new BasedOnVotingLink(v.VotingID, v.Title, v.EpisodeID))
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);
        }

        var visibleEpisodes = Context.Episodes
            .WhereVisible(nowUtc, canSeeScheduled)
            .Where(e => e.NovelID == Novel.NovelID && !e.IsDeleted);
        EpisodeCount = await visibleEpisodes.CountAsync(cancellationToken);
        EpisodeNumber = await visibleEpisodes.CountAsync(e => e.EpisodeID <= id, cancellationToken);
        ReadingMinutes = ReadingTimeHelper.GetMinutes(Episode.Content);
        await BuildToolbarAsync(canSeeScheduled, cancellationToken);

        SideStories = await sideStoryService.GetEpisodeSideStoriesAsync(Episode.EpisodeID, cancellationToken);
        CharacterCredits = await recruitmentService.GetEpisodeCreditsAsync(Episode.EpisodeID, cancellationToken);
        Citations = await citationService.GetEpisodeCitationsAsync(Episode.EpisodeID, cancellationToken);

        var isLastEpisode = NextEpisode == null;
        if (isLastEpisode)
        {
            SeriesInfo = await seriesService.GetWorkInfoAsync(RecommendationContentType.Novel, Novel.NovelID, cancellationToken);
        }

        // 只用來顯示，不追蹤：結束投票由 VotingEndService 以條件式更新寫入，頁面的 SaveChanges 不會再寫一次
        // 所在評論被封鎖的投票不列出，分享預覽也不會用到它（Issue #426）
        Votings = await Context.Votings
            .Where(v => v.EpisodeID == id)
            .WhereCommentNotBlocked()
            .Include(v => v.NormalOptions)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 排程每 10 分鐘結束一次過期的投票；打開頁面時先補上，讀者不會看到已過期卻還開著的投票（Issue #295）
        foreach (var voting in Votings.Where(v => !v.End))
        {
            if (await votingEndService.EndIfDueAsync(voting.VotingID, nowUtc, cancellationToken))
            {
                voting.End = true;
            }
        }

        PageMeta = BuildPageMeta();

        // 作者預覽排定中的章節不算觀看、閱讀紀錄與任務
        if (IsSchedulePending)
        {
            CanCreateVoting = UserID != null && Episode.OwnerID == UserID && CanComment;
            return Page();
        }

        // 觀看數由頁面上的 view-tracker.js 回報（/api/v1/views），爬蟲不會算進來
        await CheckMissionWatchArticleAsync(cancellationToken);

        try
        {
            await Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!EpisodeExists(Episode.EpisodeID))
            {
                return NotFound();
            }
            else
            {
                throw;
            }
        }

        // 章節閱讀紀錄（讀完率）：進入章節記為開始閱讀，讀到結尾由前端另外回報
        if (UserID != null && !StatusNotice.IsHidden && !IsPrivate)
        {
            await episodeReadService.RecordOpenAsync(UserID, Episode.EpisodeID, cancellationToken);
        }

        // 第一次打開章節也算打開了一部創作
        var toasts = await AchievementService.EvaluateAsync(UserID, [AchievementMetric.NovelsOpened], cancellationToken);

        if (toasts.Count > 0)
        {
            TempData["Toasts"] = JsonSerializer.Serialize(toasts, JsonConfig.CamelCase);
        }

        CanCreateVoting = UserID != null && Episode.OwnerID == UserID && CanComment;

        return Page();
    }

    /// <summary>
    /// 建立分享預覽卡的資訊：章節標題、作品封面；有進行中的投票時，描述以投票標題開頭。
    /// 排定中（只有作者預覽）、已刪除、作品被封鎖或是私人房間時不輸出內容，並加上 noindex
    /// </summary>
    /// <returns>章節頁的分享資訊</returns>
    private PageMeta BuildPageMeta()
    {
        if (IsSchedulePending || StatusNotice.IsHidden || IsPrivate)
        {
            return new PageMeta { Robots = PageMetaBuilder.PrivateRobots };
        }

        // 有多場進行中的投票時，用最接近截止的一場；沒有截止時間的排在後面
        var openVoting = Votings
            .Where(v => !v.End && v.NormalOptions.Count > 0)
            .OrderBy(v => v.DeadLine ?? DateTime.MaxValue)
            .FirstOrDefault();
        var prefix = openVoting == null ? string.Empty : $"投票進行中：{openVoting.Title}｜";

        return new PageMeta
        {
            Title = $"{Episode.Title}｜{Novel.Title}",
            Description = PageMetaBuilder.Describe(prefix, Episode.Content),
            ImageUrl = Novel.ImageUrl,
            Type = "article",
            CanonicalPath = Url.Page("/Episodes/Details", new { id = Episode.EpisodeID }),
        };
    }

    /// <summary>
    /// 建立標題下方的按鈕列：評論數、分享、章節目錄，以及依權限出現的複製 Markdown（只有作者本人）、編輯、刪除
    /// </summary>
    /// <param name="canUpdate">目前使用者是否可以編輯這部小說</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task BuildToolbarAsync(bool canUpdate, CancellationToken cancellationToken)
    {
        var menu = new List<ContentMenuItem>
        {
            new() { Label = "章節目錄", Icon = "fa-list-ol", Url = Url.Page("/Novels/Details", null, new { id = Novel.NovelID }, null, null, "EpisodesHead") },
        };

        // OnGetMarkdownAsync 只允許章節作者本人，管理者看不到這個項目
        if (UserID != null && Episode.OwnerID == UserID && !StatusNotice.IsDeleted)
        {
            menu.Add(new ContentMenuItem { Label = "複製 Markdown", Icon = "fa-clipboard", ButtonId = "copyMarkdownBtn" });
        }

        // 已刪除的內容只能看，不能再編輯或刪除一次
        if (canUpdate && !StatusNotice.IsDeleted)
        {
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Episode.EpisodeID })));
        }

        // 系列主線的作者可以標記這一章引用了哪些正典支線的結果（Issue #340 影響回流）
        if (UserID != null && Episode.OwnerID == UserID && !StatusNotice.IsHidden
            && Novel.SeriesId != null && Novel.SeriesRole == NovelSeriesRole.MainLine && Episode.IsPublished(DateTime.UtcNow))
        {
            menu.Add(new ContentMenuItem { Label = "引用支線結果", Icon = "fa-quote-left", Url = Url.Page("/Creator/Citations", new { episodeId = Episode.EpisodeID }) });
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Episode.EpisodeID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            CommentCount = await Context.Comments.CountAsync(c => c.EpisodeID == Episode.EpisodeID, cancellationToken),
            // 私人房間的連結別人打不開，要邀請成員用成員頁的邀請連結
            ShareType = IsPrivate ? null : "Episode",
            ShareId = Episode.EpisodeID,
            ShareUrl = Url.Page("./Details", new { id = Episode.EpisodeID }),
            MenuItems = menu,
        };
    }

    /// <summary>
    /// 登入的會員看章節時，完成每週任務「看文章」
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task CheckMissionWatchArticleAsync(CancellationToken cancellationToken)
    {
        //Check mission:WatchArticle（私人房間不算，Issue #396）
        string userId = UserManager.GetUserId(User);
        if (userId != null && !IsPrivate)
        {
            // 任務旗標與獎勵由任務服務原子更新，完成所有任務時會自動加獎勵幣
            if (await missionService.CompleteAsync(userId, MissionType.WatchArticle, cancellationToken))
            {
                StatusMessage = MissionMessages.Completed(MissionType.WatchArticle);
            }
        }
    }

    private bool EpisodeExists(int id)
    {
        return Context.Episodes.Any(e => e.EpisodeID == id);
    }

    /// <summary>
    /// 章節作者複製章節與自己的評論、投票與安價結果、底下的回覆成 Markdown
    /// </summary>
    /// <param name="id">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>Markdown 純文字；不是作者本人時為 403</returns>
    public async Task<IActionResult> OnGetMarkdownAsync(int id, CancellationToken cancellationToken)
    {
        var currentUser = await UserManager.GetUserAsync(User);
        var episode = await Context.Episodes
            .WhereReadable(User.ToContentViewer(currentUser?.Id), DateTime.UtcNow)
            .FirstOrDefaultAsync(e => e.EpisodeID == id, cancellationToken);
        if (episode == null)
        {
            return NotFound();
        }

        // Authorization check
        if (currentUser == null || episode.OwnerID != currentUser.Id)
        {
            return Forbid();
        }

        // Fetch related data
        var fullEpisode = await Context.Episodes
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.EpisodeID == id, cancellationToken);

        var comments = await Context.Comments
            .AsNoTracking()
            .Include(c => c.Profile)
            .Where(c => c.EpisodeID == id && c.ProfileID == episode.OwnerID)
            .OrderBy(c => c.CommentID)
            .ToListAsync(cancellationToken);

        var commentIds = comments.Select(c => c.CommentID).ToList();

        var messages = await Context.Messages
            .AsNoTracking()
            .Include(m => m.Profile)
            .Where(m => commentIds.Contains(m.CommentID))
            .OrderBy(m => m.UpdateTime)
            .ToListAsync(cancellationToken);

        var ankaSummaries = await ankaService.GetSummariesAsync(comments, currentUser.Id, cancellationToken);

        // 剛到期、排程還沒結束的投票先結束，匯出的才是結果而不是「投票中」
        await votingEndService.EndDueInNovelAsync(episode.NovelID, DateTime.UtcNow, cancellationToken);
        var votings = await Context.Votings
            .Where(v => v.EpisodeID == id)
            .OrderBy(v => v.VotingID)
            .Select(v => new
            {
                Voting = v,
                // 被撤銷的票不算票數
                Options = v.NormalOptions
                    .OrderBy(o => o.NormalOptionID)
                    .Select(o => new OptionTally(o.NormalOptionID, o.Content, o.Votes.Count(x => x.RevokedAt == null), o.TotalCoins))
                    .ToList()
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Markdown builder
        var converter = new Converter();
        var sb = new StringBuilder();

        sb.AppendLine($"# {fullEpisode.Title}");
        sb.AppendLine();
        sb.AppendLine(MarkdownExportHelper.FromStoredContent(converter, fullEpisode.Content));
        sb.AppendLine();
        // 章節投票在正文後面，評論投票跟著所在的評論（Issue #426），和頁面的順序一致
        var episodeVotings = votings.Where(v => v.Voting.CommentID == null).ToList();
        if (episodeVotings.Count != 0)
        {
            sb.AppendLine("## 投票");
            sb.AppendLine();
            foreach (var item in episodeVotings)
            {
                sb.AppendLine(MarkdownExportHelper.FormatVoting(converter, item.Voting, item.Options));
                sb.AppendLine();
            }
        }

        sb.AppendLine("---");
        sb.AppendLine();

        sb.AppendLine("## 評論與留言");
        sb.AppendLine();

        // 巢狀輸出
        foreach (var comment in comments)
        {
            sb.AppendLine("### 評論");
            sb.AppendLine();
            sb.AppendLine(MarkdownExportHelper.FromStoredContent(converter, comment.Content));
            sb.AppendLine();

            // 一則評論最多一場投票
            if (votings.FirstOrDefault(v => v.Voting.CommentID == comment.CommentID) is { } commentVoting)
            {
                sb.AppendLine("#### 投票");
                sb.AppendLine();
                sb.AppendLine(MarkdownExportHelper.FormatVoting(converter, commentVoting.Voting, commentVoting.Options));
                sb.AppendLine();
            }

            // 安價另外列出（Issue #403），不和一般回覆混在一起
            var hasAnka = ankaSummaries.TryGetValue(comment.CommentID, out var ankaSummary);
            if (hasAnka)
            {
                var ankas = messages.Where(m => m.CommentID == comment.CommentID && m.IsAnka);
                sb.AppendLine("#### 安價");
                sb.AppendLine();
                sb.AppendLine(MarkdownExportHelper.FormatAnka(converter, ankaSummary, ankas));
                sb.AppendLine();
            }

            // 找出屬於此 comment 的 messages
            var relatedMessages = messages
                .Where(m => m.CommentID == comment.CommentID && !(hasAnka && m.IsAnka))
                .OrderBy(m => m.UpdateTime)
                .ToList();

            if (relatedMessages.Count != 0)
            {
                sb.AppendLine("#### 回覆");
                sb.AppendLine();
                foreach (var message in relatedMessages)
                {
                    sb.AppendLine($"- {MarkdownExportHelper.FormatReply(converter, message)}");
                }

                sb.AppendLine();
            }

            sb.AppendLine("---");
            sb.AppendLine();
        }

        return Content(sb.ToString());
    }

}