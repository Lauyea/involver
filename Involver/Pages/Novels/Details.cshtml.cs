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

using Involver.Authorization.Novel;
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

namespace Involver.Pages.Novels;

[AllowAnonymous]
public class DetailsModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IAchievementService achievementService,
ISeriesService seriesService,
ISideStoryService sideStoryService,
ICharacterRecruitmentService recruitmentService,
IRelatedContentService relatedContentService,
INovelMemberService memberService,
INovelExportService exportService) : DI_BasePageModel(context, authorizationService, userManager, achievementService), IHasPageMeta
{
    public Novel Novel { get; set; }

    /// <summary>
    /// 小說不公開的原因；只有作者與管理者會看到
    /// </summary>
    public ContentStatusNotice StatusNotice { get; private set; }

    /// <summary>
    /// 登入者對這部作品能不能互動、能不能發言（Issue #396）
    /// </summary>
    public NovelAccess Access { get; private set; }

    /// <summary>
    /// 作者的「更多」選單裡「邀請成員」按鈕的 id，由 novel-members-dialog.js 打開成員名單
    /// </summary>
    private const string InviteMenuButtonId = "novel-members-menu-button";

    /// <summary>
    /// 登入者看得到成員名單（Issue #396）：作者或成員
    /// </summary>
    public bool CanViewMembers { get; private set; }

    /// <summary>
    /// 作品是私人房間：不輸出分享資訊、不記觀看，也不能加入清單
    /// </summary>
    public bool IsPrivate => Novel.Visibility == NovelVisibility.MembersOnly;

    /// <summary>
    /// 分享預覽卡與搜尋引擎用的資訊（Issue #297）
    /// </summary>
    public PageMeta PageMeta { get; private set; }
    public Profile Writer { get; set; }

    /// <summary>
    /// 系列與前作、續作（Issue #241）
    /// </summary>
    public WorkSeriesInfo SeriesInfo { get; set; }

    /// <summary>
    /// 支線的劇透提醒與建議先讀到的主線章節（Issue #340）；不是系列裡的支線時為 null
    /// </summary>
    public SideStoryNotice SideStory { get; private set; }

    /// <summary>
    /// 支線的角色募集（Issue #340）：開放投稿為 true、已截止為 false，沒有募集時為 null
    /// </summary>
    public bool? RecruitmentOpen { get; private set; }

    /// <summary>
    /// 章節總頁數，供前端分頁使用（章節列表本身由 EpisodeList View Component 載入）
    /// </summary>
    public int EpisodeTotalPages { get; set; }

    /// <summary>
    /// 側欄的推薦創作：推薦排程算好的相似作品
    /// </summary>
    public List<Novel> RecommendNovels { get; set; }
    public bool Followed { get; set; } = false;

    /// <summary>
    /// 追蹤這部小說的人數
    /// </summary>
    public int FollowCount { get; set; }

    public string UserId { get; set; }

    /// <summary>
    /// 看得到的章節數（排定中的章節只算給作者與管理者）
    /// </summary>
    public int EpisodeCount { get; private set; }

    /// <summary>
    /// 主要按鈕要前往的章節：讀過的讀者是下一個要讀的章節，沒讀過是第一章；沒有章節時為 null
    /// </summary>
    public int? ReadEpisodeId { get; private set; }

    /// <summary>
    /// 主要按鈕的文字，例如「開始閱讀」「繼續閱讀」
    /// </summary>
    public string ReadLabel { get; private set; }

    /// <summary>
    /// 主要按鈕要前往的章節標題
    /// </summary>
    public string ReadEpisodeTitle { get; private set; }

    /// <summary>
    /// 目前使用者是否可以編輯這部小說（新增章節、編輯）
    /// </summary>
    public bool CanUpdate { get; private set; }

    /// <summary>
    /// 標題下方的圖示按鈕列
    /// </summary>
    public ContentToolbarViewModel Toolbar { get; private set; }

    /// <summary>
    /// 最接近截止的進行中投票（Issue #296）；沒有進行中的投票時為 null
    /// </summary>
    public NovelOpenVotingViewModel OpenVoting { get; private set; }

    /// <summary>
    /// 作品頁顯示的 Involvers 人數（Issue #299）
    /// </summary>
    public const int TopInvolverCount = 5;

    /// <summary>
    /// 作品頁上的一位 Involver
    /// </summary>
    /// <param name="ProfileId">支持者</param>
    /// <param name="UserName">用戶名</param>
    /// <param name="ImageUrl">頭像</param>
    /// <param name="TotalValue">累計支持的 In 幣</param>
    public sealed record TopInvolver(string ProfileId, string UserName, string ImageUrl, decimal TotalValue);

    /// <summary>
    /// 累計支持最多的 Involvers（Issue #299：從下拉選單移到作品頁上看得到的位置）
    /// </summary>
    public List<TopInvolver> TopInvolvers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int? id, int? pageIndex, int? pageIndexEpisode, CancellationToken cancellationToken)
    {
        if (id == null)
        {
            return NotFound();
        }

        UserId = UserManager.GetUserId(User);

        // 已刪除或被封鎖的小說，看不到的人一律當作不存在
        var viewer = User.ToContentViewer(UserId);
        Novel = await Context.Novels
            .Include(n => n.Profile)
            .Include(n => n.Tags)
            .WhereReadable(viewer)
            .FirstOrDefaultAsync(m => m.NovelID == id, cancellationToken);

        if (Novel == null)
        {
            return NotFound();
        }

        Writer = Novel.Profile;
        StatusNotice = new ContentStatusNotice(Novel.IsDeleted, Novel.Block);
        Access = await Context.Novels.GetAccessAsync(Novel, UserId, cancellationToken);

        // 不公開的作品與私人房間：不輸出作品內容，也不讓搜尋引擎收錄
        PageMeta = StatusNotice.IsHidden || IsPrivate
            ? new PageMeta { Robots = PageMetaBuilder.PrivateRobots }
            : new PageMeta
            {
                Title = Novel.Title,
                Description = PageMetaBuilder.Describe(Novel.Introduction),
                ImageUrl = Novel.ImageUrl,
                Type = "book",
                CanonicalPath = Url.Page("/Novels/Details", new { id = Novel.NovelID }),
            };

        // 只需要總頁數，不必載入章節全文。與章節列表的條件一致：不算已刪除的，排定中的章節只算給作者與可以編輯小說的管理員（Issue #270）
        var visibleEpisodes = Context.Episodes
            .WhereReadable(viewer, DateTime.UtcNow)
            .Where(e => e.NovelID == id && !e.IsDeleted);
        EpisodeCount = await visibleEpisodes.CountAsync(cancellationToken);

        EpisodeTotalPages = (int)Math.Ceiling(EpisodeCount / (double)Parameters.EpisodePageSize);

        await SetReadButtonAsync(visibleEpisodes, cancellationToken);
        if (!StatusNotice.IsHidden)
        {
            await SetOpenVotingAsync(cancellationToken);
        }

        await SetTopInvolversAsync(Novel.NovelID, cancellationToken);

        // 推薦排程預先算好的相似作品（共同觀看＋標籤相似度），排程還沒算到時用相同標籤的作品補滿
        RecommendNovels = await relatedContentService.GetRelatedNovelsAsync(Novel.NovelID, cancellationToken: cancellationToken);

        FollowCount = await Context.Follows
            .Where(f => f.NovelID == id)
            .CountAsync(cancellationToken);

        if (UserId != null)
        {
            Followed = await Context.Follows
                .AnyAsync(f => f.NovelID == id && f.FollowerID == UserId, cancellationToken);
        }

        // 觀看數與觀看紀錄由頁面上的 view-tracker.js 回報（/api/v1/views），爬蟲不會算進來
        if (UserId != null)
        {
            await RecordViewerAsync(cancellationToken);
        }

        SeriesInfo = await seriesService.GetWorkInfoAsync(RecommendationContentType.Novel, Novel.NovelID, cancellationToken);
        SideStory = await sideStoryService.GetNoticeAsync(Novel.NovelID, cancellationToken);
        // 募集頁只開放給公開的作品，不公開時不放連結
        RecruitmentOpen = SideStory == null || StatusNotice.IsHidden || IsPrivate ? null : await recruitmentService.GetRecruitmentStateAsync(Novel.NovelID, cancellationToken);
        await BuildToolbarAsync(cancellationToken);

        // 「打開過的創作」成就依觀看紀錄計算，改由回報觀看的 API 檢查
        return Page();
    }

    /// <summary>
    /// 決定主要按鈕：沒讀過是「開始閱讀」第一章；讀過的話，最近讀的章節還沒讀完就回到那一章，
    /// 讀完了就前往它的下一章；已經讀到最新一章時回到最後讀的那一章
    /// </summary>
    /// <param name="visibleEpisodes">目前使用者看得到的章節</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task SetReadButtonAsync(IQueryable<Episode> visibleEpisodes, CancellationToken cancellationToken)
    {
        if (EpisodeCount == 0)
        {
            return;
        }

        if (UserId != null)
        {
            // 只看目前還看得到的章節：讀過的章節之後被改成排定發布時，不要把讀者帶到 404
            var visibleIds = visibleEpisodes.Select(e => e.EpisodeID);
            // 同一章可能有公開與私人房間的兩筆紀錄，任一筆讀完就算讀完（Issue #488）
            var myReads = Context.EpisodeReads.Where(r => r.ProfileId == UserId);
            var lastRead = await myReads
                .Where(r => visibleIds.Contains(r.EpisodeId))
                .OrderByDescending(r => r.LastReadAt)
                .Select(r => new { r.EpisodeId, ReachedEnd = myReads.Any(o => o.EpisodeId == r.EpisodeId && o.ReachedEnd), r.Episode.Title })
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            if (lastRead != null)
            {
                var next = lastRead.ReachedEnd
                    ? await visibleEpisodes
                        .Where(e => e.EpisodeID > lastRead.EpisodeId)
                        .OrderBy(e => e.EpisodeID)
                        .Select(e => new { e.EpisodeID, e.Title })
                        .FirstOrDefaultAsync(cancellationToken)
                    : null;

                ReadEpisodeId = next?.EpisodeID ?? lastRead.EpisodeId;
                ReadEpisodeTitle = next?.Title ?? lastRead.Title;
                ReadLabel = lastRead.ReachedEnd && next == null ? "回到最後讀的章節" : "繼續閱讀";
                return;
            }
        }

        var first = await visibleEpisodes
            .OrderBy(e => e.EpisodeID)
            .Select(e => new { e.EpisodeID, e.Title })
            .FirstAsync(cancellationToken);
        ReadEpisodeId = first.EpisodeID;
        ReadEpisodeTitle = first.Title;
        ReadLabel = "開始閱讀";
    }

    /// <summary>
    /// 累計支持最多的 Involvers；沒有設定頭像的人和評論區一樣用依 ID 產生的預設頭像
    /// </summary>
    /// <param name="novelId">作品 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task SetTopInvolversAsync(int novelId, CancellationToken cancellationToken)
    {
        var involvers = await Context.Involvings
            .Where(i => i.NovelID == novelId && i.TotalValue > 0)
            .OrderByDescending(i => i.TotalValue)
            .Take(TopInvolverCount)
            .Select(i => new { i.InvolverID, i.Involver!.UserName, i.Involver.ImageUrl, i.TotalValue })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (involvers.Count == 0)
        {
            return;
        }

        TopInvolvers = involvers
            .Select(i => new TopInvolver(
                i.InvolverID,
                i.UserName,
                ImagePlaceholder.AvatarOrDefault(i.ImageUrl, i.InvolverID),
                i.TotalValue))
            .ToList();
    }

    /// <summary>
    /// 找出這部作品最接近截止的進行中投票，給標題區的投票卡使用。
    /// 只看已發布的章節：排定中的章節連作者本人看作品頁時也不列出它的投票，因為讀者還點不進去（Issue #270）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task SetOpenVotingAsync(CancellationToken cancellationToken)
    {
        var openVotings = Context.Episodes
            .Where(e => e.NovelID == Novel.NovelID && !e.IsDeleted)
            .WherePublished(DateTime.UtcNow)
            .SelectMany(e => e.Votings)
            .WhereOpen(DateTime.Now);

        var openCount = await openVotings.CountAsync(cancellationToken);
        if (openCount == 0)
        {
            return;
        }

        var voting = await openVotings
            .OrderByClosingSoon()
            .Select(v => new
            {
                v.VotingID,
                v.Title,
                v.EpisodeID,
                EpisodeTitle = v.Episode.Title,
                v.Limit,
                v.DeadLine,
                v.TotalNumber,
                v.NumberLimit,
                v.TotalCoins,
                v.CoinLimit,
            })
            .AsNoTracking()
            .FirstAsync(cancellationToken);

        OpenVoting = NovelOpenVotingViewModel.Create(
            voting.VotingID,
            voting.Title,
            voting.EpisodeID,
            voting.EpisodeTitle,
            voting.Limit,
            voting.DeadLine,
            voting.TotalNumber,
            voting.NumberLimit,
            voting.TotalCoins,
            voting.CoinLimit,
            openCount,
            DateTime.Now);
    }

    /// <summary>
    /// 建立標題下方的按鈕列：評論數、分享，以及依權限出現的新增章節、編輯、封鎖、刪除（贊助者和追蹤、Involve 一起放在主要動作）
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task BuildToolbarAsync(CancellationToken cancellationToken)
    {
        // 已刪除的作品只能看，不能再編輯、封鎖或刪除一次
        CanUpdate = !StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Update)).Succeeded;

        var menu = new List<ContentMenuItem>();
        if (CanUpdate)
        {
            menu.Add(new ContentMenuItem { Label = "新增章節", Icon = "fa-plus", Url = Url.Page("/Episodes/Create", new { id = Novel.NovelID }) });
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Novel.NovelID })));
        }

        // OnGetMarkdownAsync 只允許作者本人，管理者看不到這個項目
        if (UserId != null && Novel.ProfileID == UserId && !StatusNotice.IsDeleted)
        {
            menu.Add(new ContentMenuItem { Label = "匯出 Markdown", Icon = "fa-file-arrow-down", Url = Url.Page("./Details", "Markdown", new { id = Novel.NovelID }) });
        }

        // 沒有用到成員的公開作品不顯示成員按鈕，作者從選單邀請第一位成員
        var memberCount = await memberService.GetMemberCountAsync(Novel.NovelID, UserId, cancellationToken);
        CanViewMembers = memberCount != null;
        var showMembersButton = memberCount > 0 || (CanViewMembers && (IsPrivate || Novel.CommentPolicy == NovelCommentPolicy.MembersOnly));
        if (CanViewMembers && !showMembersButton)
        {
            menu.Add(new ContentMenuItem { Label = "邀請成員", Icon = "fa-user-plus", ButtonId = InviteMenuButtonId });
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Block)).Succeeded)
        {
            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Novel.NovelID }), Novel.NovelID, Novel.Block));
        }

        if (!StatusNotice.IsDeleted && (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Novel.NovelID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            MemberCount = showMembersButton ? memberCount : null,
            CommentCount = await Context.Comments.CountAsync(c => c.NovelID == Novel.NovelID, cancellationToken),
            // 私人房間的連結別人打不開，要邀請成員用成員頁的邀請連結
            ShareType = IsPrivate ? null : "Novel",
            ShareId = Novel.NovelID,
            ShareUrl = Url.Page("./Details", new { id = Novel.NovelID }),
            MenuItems = menu,
        };
    }

    /// <summary>
    /// 記錄目前使用者看過這部小說：已有紀錄就更新觀看時間，沒有就新增一筆。
    /// 第一次打開時可能同時有兩個請求（例如開了兩個分頁），都查不到紀錄而一起新增，後到的會被主鍵擋下；
    /// 那一筆已經由先到的請求記下，直接忽略
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// TODO: 之後可能要與 AddView 合併
    private async Task RecordViewerAsync(CancellationToken cancellationToken)
    {
        var viewerRecord = Context.Set<NovelViewer>().Where(v => v.ProfileID == UserId && v.NovelID == Novel.NovelID);

        var now = DateTime.Now;
        var updated = await viewerRecord.ExecuteUpdateAsync(s => s.SetProperty(v => v.ViewDate, now), cancellationToken);
        if (updated > 0)
        {
            return;
        }

        var novelViewer = new NovelViewer { ProfileID = UserId, NovelID = Novel.NovelID, ViewDate = now };
        Context.Set<NovelViewer>().Add(novelViewer);
        try
        {
            await Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            Context.Entry(novelViewer).State = EntityState.Detached;
            if (!await viewerRecord.AnyAsync(cancellationToken))
            {
                throw;
            }
        }
    }

    public async Task<IActionResult> OnPostAsync(int id, bool block, CancellationToken cancellationToken = default)
    {
        var novel = await Context.Novels.FirstOrDefaultAsync(
                                                  m => m.NovelID == id && !m.IsDeleted, cancellationToken);

        if (novel == null)
        {
            return NotFound();
        }

        var isAuthorized = await AuthorizationService.AuthorizeAsync(User, novel,
                                    NovelOperations.Block);
        if (!isAuthorized.Succeeded)
        {
            return Forbid();
        }
        // novel 已被追蹤，SaveChanges 只會寫入 Block；呼叫 Update 會整列寫回，蓋掉期間累積的 In 幣
        novel.Block = block;
        await Context.SaveChangesAsync(cancellationToken);

        return RedirectToPage("./Index");
    }

    /// <summary>
    /// 作者把整部作品匯出成一個 Markdown 檔，包含所有人的評論（Issue #396）
    /// </summary>
    /// <param name="id">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>檔案；看不到作品時 404，不是作者本人時 403</returns>
    public async Task<IActionResult> OnGetMarkdownAsync(int id, CancellationToken cancellationToken)
    {
        var userId = UserManager.GetUserId(User);
        var novel = await Context.Novels
            .WhereReadable(User.ToContentViewer(userId))
            .Where(n => n.NovelID == id)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return NotFound();
        }

        if (userId == null || novel.ProfileID != userId)
        {
            return Forbid();
        }

        var markdown = await exportService.ExportAsync(novel, cancellationToken);
        return File(
            Encoding.UTF8.GetBytes(markdown),
            "text/markdown; charset=utf-8",
            CharacterCardFormat.FileName($"{novel.Title}-匯出", "md"));
    }

    public IActionResult OnGetEpisodes(int novelId, int pageIndex)
    {
        int pageSize = Parameters.EpisodePageSize;
        return ViewComponent("EpisodeList", new { novelId, pageIndex, pageSize });
    }
}