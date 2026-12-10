using System;
using System.Collections.Generic;
using System.Linq;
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
ICharacterRecruitmentService recruitmentService) : DI_BasePageModel(context, authorizationService, userManager, achievementService), IHasPageMeta
{
    public Novel Novel { get; set; }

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

        Novel = await Context.Novels
            .Include(n => n.Profile)
            .Include(n => n.Tags)
            .FirstOrDefaultAsync(m => m.NovelID == id, cancellationToken);

        if (Novel == null)
        {
            return NotFound();
        }

        //Check authorization
        var isAuthorized = User.IsInRole(Authorization.Novel.Novels.NovelManagersRole)
            || User.IsInRole(Authorization.Novel.Novels.NovelAdministratorsRole);

        UserId = UserManager.GetUserId(User);

        if (!isAuthorized
            && UserId != Novel.ProfileID
            && Novel.Block)
        {
            return Forbid();
        }

        Writer = Novel.Profile;

        // 被封鎖或已刪除的作品只有作者與管理者看得到：不輸出作品內容，也不讓搜尋引擎收錄
        PageMeta = Novel.Block || Novel.IsDeleted
            ? new PageMeta { Robots = PageMetaBuilder.PrivateRobots }
            : new PageMeta
            {
                Title = Novel.Title,
                Description = PageMetaBuilder.Describe(Novel.Introduction),
                ImageUrl = Novel.ImageUrl,
                Type = "book",
                CanonicalPath = Url.Page("/Novels/Details", new { id = Novel.NovelID }),
            };

        // 只需要總頁數，不必載入章節全文。與章節列表的條件一致：不算已刪除的，排定中的章節只算給作者與管理者（Issue #270）
        var visibleEpisodes = Context.Episodes
            .WhereVisible(DateTime.UtcNow, isAuthorized || UserId == Novel.ProfileID)
            .Where(e => e.NovelID == id && !e.IsDeleted);
        EpisodeCount = await visibleEpisodes.CountAsync(cancellationToken);

        EpisodeTotalPages = (int)Math.Ceiling(EpisodeCount / (double)Parameters.EpisodePageSize);

        await SetReadButtonAsync(visibleEpisodes, cancellationToken);
        await SetOpenVotingAsync(cancellationToken);
        await SetTopInvolversAsync(Novel.NovelID, cancellationToken);

        var tagIds = Novel.Tags.Select(t => t.TagId).ToList();

        var recommendNovels = Context.Novels
            .Where(n => n.Block == false)
            .Where(n => n.IsDeleted == false);

        // 有任一個相同標籤（含分類）的作品
        if (tagIds.Count > 0)
        {
            recommendNovels = recommendNovels
                .Where(n => n.Tags.Any(t => tagIds.Contains(t.TagId)));
        }


        recommendNovels = recommendNovels.OrderByDescending(n => n.MonthlyCoins)
            .Take(5)
            .OrderByDescending(n => n.UpdateTime)
            .AsNoTracking();

        RecommendNovels = await recommendNovels.ToListAsync(cancellationToken);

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
            await AddViewer();
        }

        try
        {
            await Context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (!NovelExists(Novel.NovelID))
            {
                return NotFound();
            }
            else
            {
                throw;
            }
        }

        SeriesInfo = await seriesService.GetWorkInfoAsync(RecommendationContentType.Novel, Novel.NovelID, cancellationToken);
        SideStory = await sideStoryService.GetNoticeAsync(Novel.NovelID, cancellationToken);
        RecruitmentOpen = SideStory == null ? null : await recruitmentService.GetRecruitmentStateAsync(Novel.NovelID, cancellationToken);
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
            var lastRead = await Context.EpisodeReads
                .Where(r => r.ProfileId == UserId && visibleIds.Contains(r.EpisodeId))
                .OrderByDescending(r => r.LastReadAt)
                .Select(r => new { r.EpisodeId, r.ReachedEnd, r.Episode.Title })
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
    /// 累計支持最多的 Involvers；沒有設定頭像的人和評論區一樣用 Gravatar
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

        var missingImageIds = involvers
            .Where(i => string.IsNullOrEmpty(i.ImageUrl))
            .Select(i => i.InvolverID)
            .ToList();
        var emails = await Context.Users
            .Where(u => missingImageIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

        TopInvolvers = involvers
            .Select(i => new TopInvolver(
                i.InvolverID,
                i.UserName,
                !string.IsNullOrEmpty(i.ImageUrl)
                    ? i.ImageUrl
                    : $"https://www.gravatar.com/avatar/{(emails.GetValueOrDefault(i.InvolverID) ?? string.Empty).ToMd5()}?d=retro",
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
        CanUpdate = (await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Update)).Succeeded;

        var menu = new List<ContentMenuItem>();
        if (CanUpdate)
        {
            menu.Add(new ContentMenuItem { Label = "新增章節", Icon = "fa-plus", Url = Url.Page("/Episodes/Create", new { id = Novel.NovelID }) });
            menu.Add(ContentMenuItem.Edit(Url.Page("./Edit", new { id = Novel.NovelID })));
        }

        if ((await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Block)).Succeeded)
        {
            menu.Add(ContentMenuItem.Block(Url.Page("./Details", new { id = Novel.NovelID }), Novel.NovelID, Novel.Block));
        }

        if ((await AuthorizationService.AuthorizeAsync(User, Novel, NovelOperations.Delete)).Succeeded)
        {
            menu.Add(ContentMenuItem.Delete(Url.Page("./Delete", new { id = Novel.NovelID })));
        }

        Toolbar = new ContentToolbarViewModel
        {
            CommentCount = await Context.Comments.CountAsync(c => c.NovelID == Novel.NovelID, cancellationToken),
            ShareType = "Novel",
            ShareId = Novel.NovelID,
            ShareUrl = Url.Page("./Details", new { id = Novel.NovelID }),
            MenuItems = menu,
        };
    }

    /// <summary>
    /// 記錄目前使用者看過這部小說：已有紀錄就更新觀看時間，沒有就新增一筆（尚未存檔）。
    /// 直接以 (ProfileID, NovelID) 查 NovelViewers 那一筆，不載入所有看過的人。
    /// </summary>
    /// TODO: 之後可能要與 AddView 合併
    private async Task AddViewer()
    {
        var novelViewer = await Context.Set<NovelViewer>()
            .FirstOrDefaultAsync(v => v.ProfileID == UserId && v.NovelID == Novel.NovelID);

        if (novelViewer != null)
        {
            novelViewer.ViewDate = DateTime.Now;
        }
        else
        {
            Context.Set<NovelViewer>().Add(new NovelViewer
            {
                ProfileID = UserId,
                NovelID = Novel.NovelID,
                ViewDate = DateTime.Now
            });
        }
    }

    private bool NovelExists(int id)
    {
        return Context.Novels.Any(e => e.NovelID == id);
    }

    public async Task<IActionResult> OnPostAsync(int id, bool block)
    {
        var novel = await Context.Novels.FirstOrDefaultAsync(
                                                  m => m.NovelID == id);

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
        await Context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }

    public IActionResult OnGetEpisodes(int novelId, int pageIndex)
    {
        int pageSize = Parameters.EpisodePageSize;
        return ViewComponent("EpisodeList", new { novelId, pageIndex, pageSize });
    }
}