using DataAccess.Data;
using DataAccess.Models.Monitoring;

using Involver.Authorization.Admin;
using Involver.Extensions;
using Involver.Services.Monitoring;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Areas.Admin.Pages.Events;

/// <summary>
/// Issue #259：重要事件。依分類、等級、狀態、時間、關鍵字、使用者查詢，並可標記為已確認或已忽略
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="userManager">取得處理人</param>
/// <param name="configuration">Application Insights 的 Resource ID</param>
[Authorize(Policy = AdminPolicies.Administrators)]
public class IndexModel(
    ApplicationDbContext context,
    UserManager<InvolverUser> userManager,
    IConfiguration configuration) : AdminPageModel
{
    /// <summary>
    /// 每頁筆數
    /// </summary>
    public const int PageSize = 30;

    /// <summary>
    /// 分類
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public ImportantEventCategory? Category { get; set; }

    /// <summary>
    /// 等級
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public LogLevel? Level { get; set; }

    /// <summary>
    /// 狀態；預設只看未處理，選「全部」時為 null
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public ImportantEventStatus? Status { get; set; } = ImportantEventStatus.Open;

    /// <summary>
    /// 最後發生日期的開始（含）
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    /// <summary>
    /// 最後發生日期的結束（含）
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    /// <summary>
    /// 關鍵字：比對訊息、發生位置、例外類型、路徑
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string Keyword { get; set; }

    /// <summary>
    /// 使用者 Id
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public string UserId { get; set; }

    /// <summary>
    /// 頁碼
    /// </summary>
    [BindProperty(SupportsGet = true)]
    public int PageIndex { get; set; } = 1;

    /// <summary>
    /// 總頁數
    /// </summary>
    public int TotalPages { get; private set; }

    /// <summary>
    /// 符合條件的筆數
    /// </summary>
    public int TotalCount { get; private set; }

    /// <summary>
    /// 所有未處理的事件數（不受篩選影響）
    /// </summary>
    public int OpenCount { get; private set; }

    /// <summary>
    /// 本頁的事件
    /// </summary>
    public List<ImportantEvent> Events { get; private set; } = [];

    /// <summary>
    /// 篩選可選的等級
    /// </summary>
    public static IReadOnlyList<LogLevel> LevelOptions { get; } = [LogLevel.Warning, LogLevel.Error, LogLevel.Critical];

    /// <summary>
    /// 載入事件
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        var query = context.ImportantEvents.AsNoTracking();

        if (Category.HasValue)
        {
            query = query.Where(e => e.Category == Category.Value);
        }

        if (Level.HasValue)
        {
            query = query.Where(e => e.Level == Level.Value);
        }

        if (Status.HasValue)
        {
            query = query.Where(e => e.Status == Status.Value);
        }

        // 事件以 UTC 儲存，篩選的日期以伺服器時間解讀
        if (From.HasValue)
        {
            var from = From.Value.ToDateTime(TimeOnly.MinValue).ToUniversalTime();
            query = query.Where(e => e.LastOccurredAt >= from);
        }

        if (To.HasValue)
        {
            var to = To.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).ToUniversalTime();
            query = query.Where(e => e.LastOccurredAt < to);
        }

        if (!string.IsNullOrWhiteSpace(Keyword))
        {
            var keyword = Keyword.Trim();
            query = query.Where(e => e.Message.Contains(keyword)
                || e.Source.Contains(keyword)
                || (e.ExceptionType != null && e.ExceptionType.Contains(keyword))
                || (e.RequestPath != null && e.RequestPath.Contains(keyword)));
        }

        if (!string.IsNullOrWhiteSpace(UserId))
        {
            var userId = UserId.Trim();
            query = query.Where(e => e.UserId == userId);
        }

        OpenCount = await context.ImportantEvents.CountAsync(e => e.Status == ImportantEventStatus.Open, cancellationToken);
        TotalCount = await query.CountAsync(cancellationToken);
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        PageIndex = Math.Clamp(PageIndex, 1, TotalPages);

        Events = await query
            .OrderByDescending(e => e.LastOccurredAt)
            .ThenByDescending(e => e.Id)
            .Skip((PageIndex - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 變更事件的處理狀態，回到原本的篩選條件
    /// </summary>
    /// <param name="id">事件 Id</param>
    /// <param name="status">新狀態</param>
    /// <param name="returnQuery">原本的查詢字串（以 ? 開頭）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回到列表</returns>
    public async Task<IActionResult> OnPostSetStatusAsync(long id, ImportantEventStatus status, string returnQuery, CancellationToken cancellationToken)
    {
        // 狀態值無法解析時 status 會是預設的 Open，不能當成「改回未處理」
        if (!ModelState.IsValid || !Enum.IsDefined(status))
        {
            StatusMessage = "錯誤：狀態不正確。";
            return BackToList(returnQuery);
        }

        var importantEvent = await context.ImportantEvents.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (importantEvent is null)
        {
            StatusMessage = "錯誤：找不到這筆事件。";
            return BackToList(returnQuery);
        }

        importantEvent.Status = status;
        if (status == ImportantEventStatus.Open)
        {
            importantEvent.HandledByProfileId = null;
            importantEvent.HandledByUserName = null;
            importantEvent.HandledAt = null;
        }
        else
        {
            var profileId = userManager.GetUserId(User);
            importantEvent.HandledByProfileId = profileId;
            importantEvent.HandledByUserName = await context.Profiles
                .Where(p => p.ProfileID == profileId)
                .Select(p => p.UserName)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken) ?? User.Identity?.Name;
            importantEvent.HandledAt = DateTime.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken);
        StatusMessage = $"已將事件標記為「{status.GetDisplayName()}」。";
        return BackToList(returnQuery);
    }

    /// <summary>
    /// 在 Azure Portal 查詢這筆事件的連結；沒有設定 Resource ID 或沒有 TraceId 時為 null
    /// </summary>
    /// <param name="importantEvent">事件</param>
    /// <returns>連結或 null</returns>
    public string AppInsightsLink(ImportantEvent importantEvent)
    {
        return AppInsightsLinkBuilder.BuildTraceLink(
            configuration[AppInsightsLinkBuilder.ResourceIdSetting],
            importantEvent.TraceId,
            importantEvent.LastOccurredAt);
    }

    /// <summary>
    /// 回到列表，保留原本的篩選條件（只接受以 ? 開頭的本站查詢字串）
    /// </summary>
    /// <param name="returnQuery">原本的查詢字串</param>
    /// <returns>轉址</returns>
    private IActionResult BackToList(string returnQuery)
    {
        var url = Url.Page("./Index");
        if (!string.IsNullOrEmpty(returnQuery) && returnQuery.StartsWith('?') && Url.IsLocalUrl(url + returnQuery))
        {
            url += returnQuery;
        }

        return LocalRedirect(url);
    }
}
