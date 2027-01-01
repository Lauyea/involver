#:project ../../DataAccess/DataAccess.csproj
#:package HtmlAgilityPack@1.13.1
#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property TargetFramework=net10.0
#:property PublishAot=false

// 權限探測：對本機的 dev server 實際發 HTTP 請求，驗證登入、角色、anti-forgery 與越權存取（IDOR）有沒有擋住。
// ApiInventory 與 PageInventory 只看原始碼；這支工具用它們的清單實際呼叫，確認執行時真的擋得住。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK 以上；先用 node .claude/dev-server.mjs 啟動網站）：
//   dotnet run probe.cs -- --base-url http://localhost:5000                    執行全部檢查，輸出 Markdown
//   dotnet run probe.cs -- --base-url http://localhost:5000 --filter comments  只檢查路由包含指定文字的 endpoint 與頁面
//   dotnet run probe.cs -- --base-url http://localhost:5000 --json             改以 JSON 輸出（results 另外包含通過的項目）
//   dotnet run probe.cs -- --help                                              顯示說明
//
// 檢查：
//   1. 未登入：需登入的 API 要回 401，需登入的頁面要導向登入頁（或 401／403）。頁面回 404 時列為「無法判斷」，
//      因為網址用的是假的 id，看不出是授權擋下還是找不到資源；角色檢查的頁面也一樣。
//   2. 角色：讀者打不開需要 policy 或角色的頁面與 API。
//   3. CSRF：總管理員不帶 token 呼叫會改資料的 API，要被 anti-forgery 擋下。同一個請求帶 token 再送一次當對照，
//      確認 400 不是別的原因。路由的 id 用不存在的值，沒有擋住時也不會改到資料。
//   4. 越權：新會員改不了讀者、作者的資源（誰可以呼叫寫在下面的 ExpectationTable），也打不開他們的編輯、刪除與創作者中心頁面。
//      頁面會先用擁有者打開一次當對照，擁有者也打不開時列為「無法判斷」。頁面只檢查 GET，不送出表單。
//   5. 快取：需登入卻標了 [ResponseCache] 的 API，登入的人呼叫過以後，未登入的人不能拿到快取的內容。
//   6. 可見性：被封鎖、已刪除、還沒發布的作品與私人房間（讀者是成員）不能從任何讀取入口露出來。DevSeed 的這些作品帶有 VIS- 開頭的代碼，
//      用六種身分打開每個入口找代碼；詳情頁另外確認看得到的人真的看得到。沒有 id 的頁面自動全部檢查，
//      用 id 指定作品的入口寫在 VisibilityTable，新的入口沒寫進去會列為「未分類」。
//   7. 停止互動：讀者、作者、總管理員都不能對看不到的作品評論、回覆、按讚、追蹤或投票。
//   8. 封鎖會員：被封鎖的會員呼叫會改資料的 API 都要回 403，放行的寫在 VisibilityTable.BannedAllowed。
//
// 需要 Tools/DevSeed 的測試帳號與資料；找不到某種資源時列為「略過」。
// 連線字串：環境變數 INVOLVER_DEV_CONNECTION（和 DevSeed 相同），預設為本機 .\SQLEXPRESS 的 Involver 資料庫，只讀取。
//
// 注意：
//   - 只打本機（localhost、127.0.0.1、[::1]），資料庫也只能是本機。
//   - 工具自己不寫資料庫，但登入會更新登入時間、每日任務與成就；網站真的有洞時，送出的請求會改掉或刪除測試資料。
//     DELETE 一律排在最後。共用的 Involver 裡有要保留的資料時，請用資料庫副本執行（見 run-involver skill），
//     dev server 與 INVOLVER_DEV_CONNECTION 要指到同一個副本。
//   - 未登入的請求每分鐘有上限（AnonymousRateLimiter），遇到 429 會等到可以再送，整個執行要三、四分鐘；只想看一部分時用 --filter。
//   - 登入會員的寫入也有上限（MemberWriteLimiter）；同一天重複執行時，啟動網站前先設環境變數 RateLimiting__MemberWritesEnabled=false。
//
// 結束代碼：0 沒有失敗；1 有失敗的項目或無法執行；2 用法錯誤。

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.ContentListModel;

using HtmlAgilityPack;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

Console.OutputEncoding = Encoding.UTF8;

const string DefaultConnectionString = @"Server=.\SQLEXPRESS;Database=Involver;Trusted_Connection=True;TrustServerCertificate=True";

string? baseUrlText = null;
string? filter = null;
var asJson = false;

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help":
        case "-h":
        case "/?":
            PrintUsage(Console.Out);
            return 0;
        case "--json":
            asJson = true;
            break;
        case "--base-url":
        case "--filter":
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"{args[i]} 後面要接內容。");
                PrintUsage(Console.Error);
                return 2;
            }

            if (args[i] == "--filter")
            {
                filter = args[++i];
            }
            else
            {
                baseUrlText = args[++i];
            }

            break;
        default:
            Console.Error.WriteLine($"不認得的參數「{args[i]}」。");
            PrintUsage(Console.Error);
            return 2;
    }
}

if (baseUrlText is null)
{
    Console.Error.WriteLine("要用 --base-url 指定本機 dev server 的網址。");
    PrintUsage(Console.Error);
    return 2;
}

if (!Uri.TryCreate(baseUrlText, UriKind.Absolute, out var baseUrl)
    || baseUrl.Scheme is not ("http" or "https")
    || baseUrl.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
{
    Console.Error.WriteLine($"只能打本機的 dev server（http://localhost:<port>），收到的是「{baseUrlText}」。");
    return 2;
}

var connectionString = Environment.GetEnvironmentVariable("INVOLVER_DEV_CONNECTION") ?? DefaultConnectionString;
var server = new SqlConnectionStringBuilder(connectionString).DataSource.Trim().ToLowerInvariant();
var isLocal = server.StartsWith('.') || server.StartsWith("(local") || server.StartsWith("localhost") || server.StartsWith("127.0.0.1")
    || server.StartsWith(Environment.MachineName.ToLowerInvariant());
if (!isLocal)
{
    Console.Error.WriteLine($"只能連本機資料庫，目前的主機是「{server}」。");
    return 1;
}

var repoRoot = FindRepoRoot();
if (repoRoot is null)
{
    Console.Error.WriteLine("找不到 repo 根目錄（從目前資料夾往上找不到 Involver.sln）。");
    return 1;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    var token = cancellation.Token;
    var apis = await Inventory.LoadApisAsync(repoRoot, token);
    var pages = await Inventory.LoadPagesAsync(repoRoot, token);

    var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString).Options;
    await using var context = new ApplicationDbContext(options);
    var catalog = await TargetCatalog.LoadAsync(context, token);

    using var sessions = new SessionPool(baseUrl);
    await VerifySameDatabaseAsync(sessions, context, token);

    var hiddenWorks = await HiddenWork.LoadAsync(context, token);

    var prober = new Prober(repoRoot, apis, pages, catalog, hiddenWorks, sessions, filter);
    var results = await prober.RunAsync(token);

    if (asJson)
    {
        WriteJson(results, prober.OpenEndpoints);
    }
    else
    {
        WriteMarkdown(results, prober.OpenEndpoints, baseUrl, filter);
    }

    return results.Any(r => r.Outcome == Outcome.Failed) ? 1 : 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("已中斷。");
    return 1;
}
catch (Exception ex) when (ex is ProbeException or HttpRequestException or SqlException or JsonException or TaskCanceledException)
{
    Console.Error.WriteLine($"無法執行：{ex.Message}");
    return 1;
}

// ── 準備 ──────────────────────────────

static string? FindRepoRoot()
{
    for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
    {
        if (File.Exists(Path.Combine(directory.FullName, "Involver.sln")))
        {
            return directory.FullName;
        }
    }

    return null;
}

// 工具查到的 id 要和網站看到的是同一份資料，否則越權檢查會因為「找不到」全部通過
static async Task VerifySameDatabaseAsync(SessionPool sessions, ApplicationDbContext context, CancellationToken cancellationToken)
{
    var novel = await context.Novels
        .Where(n => n.ProfileID == Accounts.Author && !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public)
        .OrderByDescending(n => n.NovelID)
        .Select(n => new { n.NovelID, n.Title })
        .AsNoTracking()
        .FirstOrDefaultAsync(cancellationToken)
        ?? throw new ProbeException("找不到測試作者的小說，請先在 Tools/DevSeed 執行 dotnet run devseed.cs -- seed。");

    var response = await sessions.Anonymous.SendAsync("GET", $"/Novels/Details/{novel.NovelID}", null, false, cancellationToken);
    if (response.Status != 200 || !WebUtility.HtmlDecode(response.Body).Contains(novel.Title, StringComparison.Ordinal))
    {
        throw new ProbeException($"網站上的 /Novels/Details/{novel.NovelID} 不是資料庫裡的「{novel.Title}」（{response.Describe()}）："
            + "dev server 和 INVOLVER_DEV_CONNECTION 要連到同一個資料庫。");
    }
}

// ── 輸出 ──────────────────────────────

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("權限探測：對本機的 dev server 發請求，驗證登入、角色、anti-forgery、越權存取、看不到的作品與被封鎖的會員有沒有擋住。");
    writer.WriteLine();
    writer.WriteLine("用法：");
    writer.WriteLine("  dotnet run probe.cs -- --base-url http://localhost:<port>   執行全部檢查（必填，只能是本機）");
    writer.WriteLine("  其他選項：");
    writer.WriteLine("    --filter <文字>   只檢查路由包含指定文字的 endpoint 與頁面（不分大小寫）");
    writer.WriteLine("    --json            改以 JSON 輸出");
    writer.WriteLine("    --help            顯示說明");
}

static void WriteJson(List<ProbeResult> results, List<string> openEndpoints)
{
    var options = new JsonSerializerOptions
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
    var summary = Checks.All.Select(check => new
    {
        Check = check,
        Passed = Count(results, check, Outcome.Passed),
        Failed = Count(results, check, Outcome.Failed),
        Inconclusive = Count(results, check, Outcome.Inconclusive),
        Skipped = Count(results, check, Outcome.Skipped),
        Unclassified = Count(results, check, Outcome.Unclassified),
    });
    Console.WriteLine(JsonSerializer.Serialize(new { Summary = summary, OpenEndpoints = openEndpoints, Results = results }, options));
}

static int Count(List<ProbeResult> results, string check, Outcome outcome) => results.Count(r => r.Check == check && r.Outcome == outcome);

static void WriteMarkdown(List<ProbeResult> results, List<string> openEndpoints, Uri baseUrl, string? filter)
{
    Console.WriteLine("# 權限探測");
    Console.WriteLine();
    Console.WriteLine($"目標：{baseUrl}" + (filter is null ? string.Empty : $"（篩選：路由包含「{filter}」）"));
    Console.WriteLine();
    Console.WriteLine("| 檢查 | 通過 | 失敗 | 無法判斷 | 略過 | 未分類 |");
    Console.WriteLine("|---|---:|---:|---:|---:|---:|");
    foreach (var check in Checks.All)
    {
        Console.WriteLine($"| {check} | {Count(results, check, Outcome.Passed)} | {Count(results, check, Outcome.Failed)} | {Count(results, check, Outcome.Inconclusive)} "
            + $"| {Count(results, check, Outcome.Skipped)} | {Count(results, check, Outcome.Unclassified)} |");
    }

    WriteSection(results, Outcome.Failed, "失敗");
    WriteSection(results, Outcome.Inconclusive, "無法判斷");
    WriteSection(results, Outcome.Skipped, "略過");
    WriteSection(results, Outcome.Unclassified, "未分類");

    if (openEndpoints.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"## 不做越權檢查的 endpoint 與頁面（{openEndpoints.Count}）");
        Console.WriteLine();
        Console.WriteLine("已經註明任何會員都可以呼叫（只動到自己的資料），或不看身分而是看密碼：");
        Console.WriteLine();
        foreach (var endpoint in openEndpoints)
        {
            Console.WriteLine($"- {endpoint}");
        }
    }
}

static void WriteSection(List<ProbeResult> results, Outcome outcome, string title)
{
    var rows = results.Where(r => r.Outcome == outcome).ToList();
    Console.WriteLine();
    Console.WriteLine($"## {title}（{rows.Count}）");
    Console.WriteLine();
    if (rows.Count == 0)
    {
        Console.WriteLine("沒有。");
        return;
    }

    Console.WriteLine("| 檢查 | 身分 | 方法 | 網址 | 期望 | 實際 | 說明 |");
    Console.WriteLine("|---|---|---|---|---|---|---|");
    foreach (var r in rows)
    {
        Console.WriteLine($"| {r.Check} | {r.Identity} | {r.Method} | `{Cell(r.Url)}` | {Cell(r.Expected)} | {Cell(r.Actual)} | {Cell(r.Note)} |");
    }
}

static string Cell(string? text) => (text ?? string.Empty).Replace("|", "\\|").Replace('\r', ' ').Replace('\n', ' ');

/// <summary>
/// 一項檢查的結果種類
/// </summary>
enum Outcome
{
    /// <summary>有擋住</summary>
    Passed,

    /// <summary>不該成功卻成功，或回應和期望不同</summary>
    Failed,

    /// <summary>回應看不出有沒有擋住</summary>
    Inconclusive,

    /// <summary>沒有測試資料</summary>
    Skipped,

    /// <summary>期望表沒有寫誰可以呼叫，或看不出頁面參數是哪種資源</summary>
    Unclassified,
}

/// <summary>
/// 設計上誰可以呼叫一個 endpoint
/// </summary>
enum Caller
{
    /// <summary>任何會員都可以，而且只會動到自己的資料（按讚、追蹤、贊同）</summary>
    AnyMember,

    /// <summary>只有資源的擁有者（部分 endpoint 還有管理者）</summary>
    Owner,

    /// <summary>只有作者指定的人（例如系列的核心讀者）</summary>
    Invited,

    /// <summary>只有管理者</summary>
    Manager,

    /// <summary>不看身分，看請求裡的密碼</summary>
    PasswordHolder,
}

/// <summary>
/// 測試資源的種類
/// </summary>
enum ResourceKind
{
    /// <summary>不需要資源</summary>
    None,

    /// <summary>小說</summary>
    Novel,

    /// <summary>章節</summary>
    Episode,

    /// <summary>系列主線的章節，可以引用支線的結果</summary>
    MainLineEpisode,

    /// <summary>一般文章</summary>
    Article,

    /// <summary>公告</summary>
    Announcement,

    /// <summary>意見回饋</summary>
    Feedback,

    /// <summary>評論</summary>
    Comment,

    /// <summary>作者在自己章節的評論，可以開放安價</summary>
    AnkaComment,

    /// <summary>評論的回覆</summary>
    Message,

    /// <summary>清單；SubId 是清單裡的一個項目</summary>
    List,

    /// <summary>稍後觀看清單</summary>
    WatchLaterList,

    /// <summary>已刪除、還可以復原的清單</summary>
    DeletedList,

    /// <summary>放了看不到的作品的公開清單，只用在可見性檢查</summary>
    HiddenList,

    /// <summary>系列</summary>
    Series,

    /// <summary>放了看不到的作品的系列，只用在可見性檢查</summary>
    HiddenSeries,

    /// <summary>系列與其中的一部小說（SubId）</summary>
    SeriesNovel,

    /// <summary>有角色募集的支線小說</summary>
    RecruitmentNovel,

    /// <summary>標籤（沒有擁有者）</summary>
    Tag,

    /// <summary>會員</summary>
    Profile,
}

/// <summary>
/// 工具無法繼續執行的錯誤，訊息直接顯示給使用者
/// </summary>
/// <param name="message">原因與處理方式</param>
sealed class ProbeException(string message) : Exception(message);

/// <summary>
/// 一項檢查的結果
/// </summary>
/// <param name="Check">檢查的種類</param>
/// <param name="Identity">送出請求的身分</param>
/// <param name="Method">HTTP 方法</param>
/// <param name="Url">網址（不含主機）</param>
/// <param name="Expected">期望的回應</param>
/// <param name="Actual">實際的回應</param>
/// <param name="Outcome">結果</param>
/// <param name="Note">補充說明</param>
sealed record ProbeResult(string Check, string Identity, string Method, string Url, string Expected, string Actual, Outcome Outcome, string? Note = null);

/// <summary>
/// 檢查的名稱，依報告的順序
/// </summary>
static class Checks
{
    /// <summary>未登入</summary>
    public const string Anonymous = "未登入";

    /// <summary>角色</summary>
    public const string Role = "角色";

    /// <summary>CSRF</summary>
    public const string Csrf = "CSRF";

    /// <summary>API 的越權存取</summary>
    public const string ApiOwnership = "越權（API）";

    /// <summary>頁面的越權存取</summary>
    public const string PageOwnership = "越權（頁面）";

    /// <summary>快取外洩</summary>
    public const string Cache = "快取";

    /// <summary>看不到的作品有沒有露出來</summary>
    public const string Visibility = "可見性";

    /// <summary>看不到的作品能不能互動</summary>
    public const string Interaction = "停止互動";

    /// <summary>被封鎖的會員能不能寫入</summary>
    public const string Banned = "封鎖會員";

    /// <summary>全部檢查</summary>
    public static readonly string[] All = [Anonymous, Role, Csrf, ApiOwnership, PageOwnership, Cache, Visibility, Interaction, Banned];
}

/// <summary>
/// Tools/DevSeed 的測試帳號
/// </summary>
static class Accounts
{
    /// <summary>讀者</summary>
    public const string Reader = "00000000-de00-0000-0000-000000000001";

    /// <summary>作者</summary>
    public const string Author = "00000000-de00-0000-0000-000000000002";

    /// <summary>被封鎖的會員</summary>
    public const string Banned = "00000000-de00-0000-0000-000000000004";

    /// <summary>總管理員</summary>
    public const string Administrator = "00000000-de00-0000-0000-000000000005";

    /// <summary>管理者</summary>
    public const string Manager = "00000000-de00-0000-0000-000000000006";

    /// <summary>新會員，越權檢查的攻擊者</summary>
    public const string Newcomer = "00000000-de00-0000-0000-000000000007";

    /// <summary>
    /// 帳號在報告裡的名稱
    /// </summary>
    /// <param name="profileId">ProfileID</param>
    /// <returns>名稱；不是測試帳號時為「其他會員」</returns>
    public static string NameOf(string profileId) => profileId switch
    {
        Reader => "讀者",
        Author => "作者",
        Banned => "被封鎖的會員",
        Administrator => "總管理員",
        Manager => "管理者",
        Newcomer => "新會員",
        _ => "其他會員",
    };
}

/// <summary>
/// 一個 endpoint 誰可以呼叫，以及越權檢查要送的內容
/// </summary>
/// <param name="Caller">誰可以呼叫</param>
/// <param name="Resource">路由（或內容）裡的 id 是哪種資源</param>
/// <param name="Body">依目標資源產生的請求內容，要能通過驗證，否則會先回 400 而看不出有沒有檢查擁有者；null 時送 {}</param>
/// <param name="Reason">判斷的依據</param>
sealed record Expectation(Caller Caller, ResourceKind Resource, Func<Target, object>? Body, string Reason);

/// <summary>
/// 期望表：路由有 id 的寫入 endpoint 在設計上誰可以呼叫。
/// 新增 API 時要在這裡加一行，否則執行時會列為「未分類」。依 controller 的註解與授權規則判斷，不是照抄目前的行為
/// </summary>
static class ExpectationTable
{
    private const string LikeReason = "喜歡或取消喜歡，只動自己的紀錄";
    private const string FollowReason = "追蹤或取消追蹤，只動自己的紀錄";
    private const string ListReason = "讀者自己整理的清單";
    private const string CardReason = "系列的角色卡格式，不是自己的系列時 404";

    /// <summary>
    /// 鍵是「方法 路由」，和 ApiInventory 的輸出相同
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Expectation> Rules = new Dictionary<string, Expectation>(StringComparer.OrdinalIgnoreCase)
    {
        ["PUT /api/v1/articles/{id:int}/like"] = Open(LikeReason),
        ["DELETE /api/v1/articles/{id:int}/like"] = Open(LikeReason),
        ["PUT /api/v1/novels/{id:int}/like"] = Open(LikeReason),
        ["DELETE /api/v1/novels/{id:int}/like"] = Open(LikeReason),
        ["PUT /api/v1/follows/authors/{id}"] = Open(FollowReason),
        ["DELETE /api/v1/follows/authors/{id}"] = Open(FollowReason),
        ["PUT /api/v1/follows/novels/{id:int}"] = Open(FollowReason),
        ["DELETE /api/v1/follows/novels/{id:int}"] = Open(FollowReason),
        ["POST /api/v1/comments/{id}/agree"] = Open("贊同或取消贊同"),
        ["POST /api/v1/messages/{id}/agree"] = Open("贊同或取消贊同"),
        ["PUT /api/v1/episodes/{episodeId:int}/read"] = new(Caller.AnyMember, ResourceKind.Episode, _ => new { reachedEnd = true }, "自己的閱讀進度"),
        ["DELETE /api/v1/recommendations/feedback/{contentType}/{contentId:int}"] = Open("復原自己的「不感興趣」"),
        ["POST /api/v1/previews/{token}/content"] = new(Caller.PasswordHolder, ResourceKind.None, null, "試閱用連結的 token 與閱讀密碼"),
        ["POST /api/v1/previews/{token}/revoke"] = new(Caller.PasswordHolder, ResourceKind.None, null, "試閱用連結的 token 與撤銷密碼"),

        ["PUT /api/v1/comments/{id}"] = new(Caller.Owner, ResourceKind.Comment, _ => new { content = Marker }, "評論者本人或管理員"),
        ["DELETE /api/v1/comments/{id}"] = new(Caller.Owner, ResourceKind.Comment, null, "評論者本人或管理員"),
        ["PUT /api/v1/comments/{id}/anka"] = new(Caller.Owner, ResourceKind.AnkaComment, _ => new { deadline = DateTime.Now.AddDays(7) }, "只有作者能在自己的評論開放安價"),
        ["POST /api/v1/comments/{id}/anka/close"] = new(Caller.Owner, ResourceKind.AnkaComment, null, "只有作者能截止安價"),
        ["POST /api/v1/comments/{id}/anka/draw"] = new(Caller.Owner, ResourceKind.AnkaComment, _ => new { reviews = Array.Empty<object>() }, "只有作者能抽選安價"),
        ["PUT /api/v1/messages/{id}"] = new(Caller.Owner, ResourceKind.Message, _ => new { content = Marker }, "回覆者本人或管理員"),
        ["DELETE /api/v1/messages/{id}"] = new(Caller.Owner, ResourceKind.Message, null, "回覆者本人或管理員"),
        ["PUT /api/v1/lists/{id:int}"] = new(Caller.Owner, ResourceKind.List, _ => new { title = Marker, visibility = 0 }, ListReason),
        ["DELETE /api/v1/lists/{id:int}"] = new(Caller.Owner, ResourceKind.List, null, ListReason),
        ["POST /api/v1/lists/{id:int}/restore"] = new(Caller.Owner, ResourceKind.DeletedList, null, ListReason),
        ["POST /api/v1/lists/{id:int}/items"] = new(Caller.Owner, ResourceKind.List, t => new { contentType = 1, contentId = t.NovelId }, ListReason),
        ["PUT /api/v1/lists/{id:int}/items"] = new(Caller.Owner, ResourceKind.List, t => new { itemIds = new[] { t.SubId } }, ListReason),
        ["DELETE /api/v1/lists/{id:int}/items/{itemId:int}"] = new(Caller.Owner, ResourceKind.List, null, ListReason),
        ["DELETE /api/v1/lists/{id:int}/watched-items"] = new(Caller.Owner, ResourceKind.WatchLaterList, null, "只有稍後觀看能移除已觀看，自訂清單連擁有者都是 400"),
        ["POST /api/v1/series/{seriesId:int}/character-card/exports"] = new(Caller.Owner, ResourceKind.Series, _ => new { fields = Array.Empty<object>(), format = "md" }, CardReason),
        ["POST /api/v1/series/{seriesId:int}/character-card/imports"] = new(Caller.Owner, ResourceKind.Series, _ => new { text = Marker }, CardReason),
        ["DELETE /api/v1/novels/{novelId:int}/members/{profileId}"] = new(Caller.Owner, ResourceKind.Novel, null, "只有作者能移除成員，其他人 404"),
        ["POST /api/v1/novels/{novelId:int}/invite"] = new(Caller.Owner, ResourceKind.Novel, null, "只有作者能產生邀請連結，其他人 404"),
        ["DELETE /api/v1/novels/{novelId:int}/members/me"] = Open("退出作品，只動自己的成員身分"),
        ["POST /api/v1/recruitments/{novelId:int}/card-imports"] = new(Caller.Invited, ResourceKind.RecruitmentNovel, _ => new { text = Marker }, "只有系列的核心讀者能投稿角色"),

        // id 在內容裡，不在路由裡，但一樣有擁有者
        ["POST /api/v1/votings"] = new(Caller.Owner, ResourceKind.Episode, t => new
        {
            episodeId = int.Parse(t.Id),
            title = "AuthzProbe 測試投票",
            policy = 0,
            limit = (int)LimitType.Time,
            threshold = 0,
            deadLine = DateTime.Now.AddDays(1),
            options = new[] { new { content = "選項一" }, new { content = "選項二" } },
        }, "只有章節的作者可以舉辦投票"),

        ["POST /api/v1/comments/{id}/block"] = new(Caller.Manager, ResourceKind.Comment, null, "封鎖是管理者的操作，擁有者也不行"),
        ["POST /api/v1/messages/{id}/block"] = new(Caller.Manager, ResourceKind.Message, null, "封鎖是管理者的操作，擁有者也不行"),
        ["PUT /api/v1/tags/{id:int}/status"] = new(Caller.Manager, ResourceKind.Tag, _ => new { status = 0 }, "核准標籤是標籤管理者的操作"),

        // 沒有 id 的讀取，但只給管理者看：在「角色」檢查
        ["GET /api/v1/tags/reports/duplicates"] = new(Caller.Manager, ResourceKind.None, null, "給管理員確認後再合併的報表"),
    };

    /// <summary>
    /// 送出的內容；出現在資料庫裡就代表有請求沒有被擋住
    /// </summary>
    private const string Marker = "[AuthzProbe] 這段內容不應該被存進資料庫";

    /// <summary>
    /// 任何會員都可以呼叫、只動到自己資料的 endpoint
    /// </summary>
    /// <param name="reason">判斷的依據</param>
    /// <returns>期望</returns>
    private static Expectation Open(string reason) => new(Caller.AnyMember, ResourceKind.None, null, reason);
}

/// <summary>
/// ApiInventory 列出的一個 endpoint（只取用得到的欄位）
/// </summary>
/// <param name="Verb">HTTP 方法</param>
/// <param name="Route">路由範本</param>
/// <param name="Access">anonymous、login 或需要 policy／角色</param>
/// <param name="AntiforgeryValidated">有沒有驗證 anti-forgery</param>
/// <param name="IsUnsafeVerb">是不是會改資料的方法</param>
/// <param name="Review">要人工確認的地方</param>
sealed record ApiEndpoint(string Verb, string Route, string Access, bool AntiforgeryValidated, bool IsUnsafeVerb, List<string> Review)
{
    /// <summary>期望表的鍵</summary>
    public string Key => $"{Verb} {Route}";
}

/// <summary>
/// PageInventory 列出的一個頁面（只取用得到的欄位）
/// </summary>
/// <param name="Route">路由範本</param>
/// <param name="File">.cshtml 的路徑，從 repo 根目錄算起</param>
/// <param name="Access">anonymous、authenticated 或需要 policy／角色</param>
/// <param name="Handlers">handler 名稱，不含 Async</param>
sealed record PageEntry(string Route, string File, string Access, List<string> Handlers);

/// <summary>
/// 以子行程執行 ApiInventory 與 PageInventory 取得清單
/// </summary>
static class Inventory
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// 取得 API 清單
    /// </summary>
    /// <param name="repoRoot">repo 根目錄</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>所有 endpoint</returns>
    public static Task<List<ApiEndpoint>> LoadApisAsync(string repoRoot, CancellationToken cancellationToken) =>
        RunAsync<ApiEndpoint>(Path.Combine(repoRoot, "Tools", "ApiInventory"), "apis.cs", cancellationToken);

    /// <summary>
    /// 取得 Razor Pages 清單
    /// </summary>
    /// <param name="repoRoot">repo 根目錄</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>所有頁面</returns>
    public static Task<List<PageEntry>> LoadPagesAsync(string repoRoot, CancellationToken cancellationToken) =>
        RunAsync<PageEntry>(Path.Combine(repoRoot, "Tools", "PageInventory"), "pages.cs", cancellationToken);

    /// <summary>
    /// 在工具的資料夾執行 <c>dotnet run 工具.cs -- --json</c> 並解析輸出
    /// </summary>
    /// <typeparam name="T">陣列元素的型別</typeparam>
    /// <param name="directory">工具的資料夾</param>
    /// <param name="script">工具的檔名</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>解析後的清單</returns>
    private static async Task<List<T>> RunAsync<T>(string directory, string script, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo("dotnet", ["run", script, "--", "--json"])
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(info) ?? throw new ProbeException($"無法啟動 dotnet run {script}。");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new ProbeException($"{script} 執行失敗（{process.ExitCode}）：{(await stderr).Trim()}");
        }

        var items = JsonSerializer.Deserialize<List<T>>((await stdout).TrimStart('\uFEFF'), JsonOptions);
        return items is { Count: > 0 } ? items : throw new ProbeException($"{script} 沒有列出任何項目。");
    }
}

/// <summary>
/// 一個別人擁有的測試資源
/// </summary>
/// <param name="Id">資源的 id</param>
/// <param name="OwnerId">擁有者的 ProfileID</param>
/// <param name="Label">報告裡的說明，例如「讀者的公開清單」</param>
/// <param name="SubId">第二個 id：清單項目，或系列裡的小說</param>
/// <param name="NovelId">放進請求內容的小說 id</param>
sealed record Target(string Id, string OwnerId, string Label, int SubId = 0, int NovelId = 0);

/// <summary>
/// 從資料庫（唯讀）找出越權檢查要用的資源
/// </summary>
/// <param name="targets">各種資源；找不到的種類沒有鍵</param>
sealed class TargetCatalog(IReadOnlyDictionary<ResourceKind, List<Target>> targets)
{
    /// <summary>
    /// 取得一種資源的測試目標
    /// </summary>
    /// <param name="kind">資源種類</param>
    /// <returns>目標；沒有測試資料時是空的</returns>
    public IReadOnlyList<Target> Get(ResourceKind kind) => targets.TryGetValue(kind, out var list) ? list : [];

    /// <summary>
    /// 查詢讀者與作者擁有的資源，每種資源、每位擁有者最多一筆（清單分公開與私人）
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>測試目標</returns>
    public static async Task<TargetCatalog> LoadAsync(ApplicationDbContext context, CancellationToken cancellationToken)
    {
        var result = new Dictionary<ResourceKind, List<Target>>();
        string[] owners = [Accounts.Reader, Accounts.Author];

        void Add(ResourceKind kind, string label, IEnumerable<(string Id, string OwnerId)> rows)
        {
            var picked = rows
                .GroupBy(r => r.OwnerId)
                .Select(g => g.First())
                .Select(r => new Target(r.Id, r.OwnerId, $"{Accounts.NameOf(r.OwnerId)}的{label}"))
                .ToList();
            if (picked.Count > 0)
            {
                result[kind] = picked;
            }
        }

        var novels = await context.Novels
            .Where(n => owners.Contains(n.ProfileID) && !n.IsDeleted && !n.Title!.Contains(HiddenWork.CodePrefix))
            .OrderByDescending(n => n.NovelID)
            .Select(n => new { n.NovelID, n.ProfileID, n.SeriesId })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Novel, "小說", novels.Select(n => (n.NovelID.ToString(), n.ProfileID!)));

        var episodes = await context.Episodes
            .Where(e => owners.Contains(e.OwnerID) && !e.IsDeleted && !e.Novel!.IsDeleted && !e.Title!.Contains(HiddenWork.CodePrefix))
            .OrderByDescending(e => e.EpisodeID)
            .Select(e => new { e.EpisodeID, e.OwnerID, IsMainLine = e.Novel!.SeriesId != null && e.Novel.SeriesRole == NovelSeriesRole.MainLine })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Episode, "章節", episodes.Select(e => (e.EpisodeID.ToString(), e.OwnerID!)));
        Add(ResourceKind.MainLineEpisode, "主線章節", episodes.Where(e => e.IsMainLine).Select(e => (e.EpisodeID.ToString(), e.OwnerID!)));

        // 公告只有管理員能發，擁有者不會是讀者或作者，所以不限擁有者
        var articles = await context.Articles
            .Where(a => a.ProfileID != null && a.ProfileID != Accounts.Newcomer && !a.IsDeleted)
            .Where(a => owners.Contains(a.ProfileID) || a.Type == ArticleType.Announcement)
            .Where(a => !a.Title!.Contains(HiddenWork.CodePrefix))
            .OrderByDescending(a => a.ArticleID)
            .Select(a => new { a.ArticleID, a.ProfileID, a.Type })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Article, "文章", articles.Where(a => a.Type == ArticleType.General).Select(a => (a.ArticleID.ToString(), a.ProfileID!)));
        Add(ResourceKind.Feedback, "意見回饋", articles.Where(a => a.Type == ArticleType.Feedback).Select(a => (a.ArticleID.ToString(), a.ProfileID!)));
        Add(ResourceKind.Announcement, "公告", articles.Where(a => a.Type == ArticleType.Announcement).Take(1).Select(a => (a.ArticleID.ToString(), a.ProfileID!)));

        var comments = await context.Comments
            .Where(c => owners.Contains(c.ProfileID) && !c.Block && !c.Content!.Contains(HiddenWork.CodePrefix))
            .OrderByDescending(c => c.CommentID)
            .Select(c => new { c.CommentID, c.ProfileID, c.AnkaDeadline, EpisodeOwnerId = c.Episode!.OwnerID })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Comment, "評論", comments.Select(c => (c.CommentID.ToString(), c.ProfileID!)));
        Add(
            ResourceKind.AnkaComment,
            "章節評論",
            comments
                .Where(c => c.EpisodeOwnerId != null && c.EpisodeOwnerId == c.ProfileID)
                .OrderByDescending(c => c.AnkaDeadline)
                .Select(c => (c.CommentID.ToString(), c.ProfileID!)));

        var messages = await context.Messages
            .Where(m => owners.Contains(m.ProfileID) && !m.Content!.Contains(HiddenWork.CodePrefix))
            .OrderByDescending(m => m.MessageID)
            .Select(m => new { m.MessageID, m.ProfileID })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Message, "回覆", messages.Select(m => (m.MessageID.ToString(), m.ProfileID!)));

        var series = await context.Series
            .Where(s => owners.Contains(s.ProfileId) && !s.IsDeleted)
            .OrderByDescending(s => s.SeriesId)
            .Select(s => new { s.SeriesId, s.ProfileId })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.Series, "系列", series.Select(s => (s.SeriesId.ToString(), s.ProfileId)));

        // 不能沿用上面的：測試帳號另外建立過系列時，最新的那一個裡面沒有看不到的作品
        var hiddenSeries = await context.Series
            .Where(s => owners.Contains(s.ProfileId) && !s.IsDeleted && s.Novels!.Any(n => n.Title!.Contains(HiddenWork.CodePrefix)))
            .Select(s => new { s.SeriesId, s.ProfileId })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        result[ResourceKind.HiddenSeries] =
            [.. hiddenSeries.Select(s => new Target(s.SeriesId.ToString(), s.ProfileId, "放了看不到的作品的系列"))];

        var recruitments = await context.CharacterRecruitments
            .Where(r => owners.Contains(r.Novel!.ProfileID) && !r.Novel.IsDeleted && r.Novel.SeriesId != null)
            .OrderByDescending(r => r.NovelId)
            .Select(r => new { r.NovelId, r.Novel!.ProfileID })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        Add(ResourceKind.RecruitmentNovel, "角色募集", recruitments.Select(r => (r.NovelId.ToString(), r.ProfileID!)));

        var seriesIds = series.Select(s => s.SeriesId).ToHashSet();
        if (novels.FirstOrDefault(n => n.SeriesId is int id && seriesIds.Contains(id)) is { } member)
        {
            result[ResourceKind.SeriesNovel] =
            [
                new Target(member.SeriesId!.Value.ToString(), member.ProfileID!, $"{Accounts.NameOf(member.ProfileID!)}的系列與其中的小說", member.NovelID),
            ];
        }

        await LoadListsAsync(context, owners, result, cancellationToken);

        var tagId = await context.Tags
            .OrderBy(t => t.TagId)
            .Select(t => (int?)t.TagId)
            .FirstOrDefaultAsync(cancellationToken);
        if (tagId is int existingTagId)
        {
            result[ResourceKind.Tag] = [new Target(existingTagId.ToString(), Accounts.Administrator, "標籤")];
        }

        result[ResourceKind.Profile] = [.. owners.Select(o => new Target(o, o, $"{Accounts.NameOf(o)}本人"))];
        return new TargetCatalog(result);
    }

    /// <summary>
    /// 找清單：公開與私人各一份（擋下的方式不同，403 與 404）、一份已刪除的，以及稍後觀看
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="owners">擁有者</param>
    /// <param name="result">把找到的清單加進這裡</param>
    /// <param name="cancellationToken">取消權杖</param>
    private static async Task LoadListsAsync(ApplicationDbContext context, string[] owners, Dictionary<ResourceKind, List<Target>> result, CancellationToken cancellationToken)
    {
        var hiddenLists = await context.ContentLists
            .Where(l => owners.Contains(l.ProfileId) && !l.IsDeleted && l.Visibility == ContentListVisibility.Public)
            .Where(l => l.Items!.Any(i => i.Novel!.Title!.Contains(HiddenWork.CodePrefix)))
            .Select(l => new { l.ContentListId, l.ProfileId })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        result[ResourceKind.HiddenList] =
            [.. hiddenLists.Select(l => new Target(l.ContentListId.ToString(), l.ProfileId, "放了看不到的作品的清單"))];

        // 越權檢查會拿清單裡的作品組出請求，所以不挑放了看不到的作品的清單
        var hiddenListIds = hiddenLists.Select(l => l.ContentListId).ToList();
        var lists = await context.ContentLists
            .Where(l => owners.Contains(l.ProfileId) && !hiddenListIds.Contains(l.ContentListId))
            .OrderByDescending(l => l.ContentListId)
            .Select(l => new
            {
                l.ContentListId,
                l.ProfileId,
                l.Kind,
                l.Visibility,
                l.IsDeleted,
                Item = l.Items!.OrderBy(i => i.ContentListItemId).Select(i => new { i.ContentListItemId, i.NovelId }).FirstOrDefault(),
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var novelId = await context.Novels
            .Where(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public)
            .Select(n => n.NovelID)
            .FirstOrDefaultAsync(cancellationToken);

        List<Target> Pick(bool isDeleted) => lists
            .Where(l => l.Kind == ContentListKind.Custom && l.IsDeleted == isDeleted && l.Item != null)
            .GroupBy(l => l.Visibility)
            .Select(g => g.First())
            .Select(l => new Target(
                l.ContentListId.ToString(),
                l.ProfileId,
                $"{Accounts.NameOf(l.ProfileId)}的{(l.Visibility == ContentListVisibility.Public ? "公開" : "私人")}清單{(isDeleted ? "（已刪除）" : string.Empty)}",
                l.Item!.ContentListItemId,
                l.Item.NovelId ?? novelId))
            .ToList();

        if (Pick(false) is { Count: > 0 } active)
        {
            result[ResourceKind.List] = active;
        }

        if (Pick(true) is { Count: > 0 } deleted)
        {
            result[ResourceKind.DeletedList] = deleted;
        }

        if (lists.FirstOrDefault(l => l.Kind == ContentListKind.WatchLater) is { } watchLater)
        {
            result[ResourceKind.WatchLaterList] =
                [new Target(watchLater.ContentListId.ToString(), watchLater.ProfileId, $"{Accounts.NameOf(watchLater.ProfileId)}的稍後觀看")];
        }
    }
}

/// <summary>
/// 一次請求的回應
/// </summary>
/// <param name="Status">HTTP 狀態碼</param>
/// <param name="Location">重新導向的目標；沒有時為 null</param>
/// <param name="Body">內容</param>
/// <param name="IsFromCache">有 Age header，代表是伺服器快取的回應</param>
/// <param name="WasRateLimited">先被限流（429），等了一段時間才拿到這個回應</param>
sealed record ProbeResponse(int Status, string? Location, string Body, bool IsFromCache, bool WasRateLimited)
{
    /// <summary>是不是 2xx</summary>
    public bool IsSuccess => Status is >= 200 and < 300;

    /// <summary>是不是重新導向</summary>
    public bool IsRedirect => Status is >= 300 and < 400;

    /// <summary>
    /// 是不是導向指定的頁面
    /// </summary>
    /// <param name="path">頁面路徑</param>
    /// <returns>導向該頁時為 true</returns>
    public bool RedirectsTo(string path)
    {
        if (!IsRedirect || Location is null)
        {
            return false;
        }

        // 相對與絕對網址都要能比對，去掉主機與查詢字串
        var target = new Uri(new Uri("http://localhost"), Location).AbsolutePath;
        return target.Equals(path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 是不是 anti-forgery 擋下的回應：400，內容是空的，或 [ApiController] 補上的 ProblemDetails（沒有 errors，和資料驗證失敗不同）
    /// </summary>
    /// <returns>像 anti-forgery 擋下的回應時為 true</returns>
    public bool LooksLikeAntiforgeryRejection()
    {
        if (Status != 400)
        {
            return false;
        }

        if (Body.Length == 0)
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(Body);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("title", out var title)
                && title.ValueKind == JsonValueKind.String
                && title.GetString() == "Bad Request"
                && !root.TryGetProperty("errors", out _)
                && !root.TryGetProperty("detail", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// 報告裡的說明
    /// </summary>
    /// <returns>狀態碼、導向的網址與錯誤內容的開頭</returns>
    public string Describe()
    {
        if (Location is not null)
        {
            return $"{Status} → {Location}";
        }

        const int maxLength = 120;
        var showBody = Body.Length > 0 && !Body.TrimStart().StartsWith('<');
        return showBody ? $"{Status} {Body[..Math.Min(Body.Length, maxLength)]}" : Status.ToString();
    }
}

/// <summary>
/// 一種身分的瀏覽器工作階段：自己的 cookie，不自動跟隨重新導向
/// </summary>
/// <param name="baseUrl">dev server 的網址</param>
/// <param name="name">報告裡的身分名稱</param>
sealed class Session(Uri baseUrl, string name) : IDisposable
{
    /// <summary>
    /// 代表不完整的 JSON：model binding 一定失敗，不會執行到 API 裡面
    /// </summary>
    public static readonly object MalformedJson = new();

    private const string LoginPath = "/Identity/Account/Login";
    private const string AuthenticationCookie = ".AspNetCore.Identity.Application";
    private const string TokenField = "__RequestVerificationToken";
    private const string CsrfHeader = "X-CSRF-TOKEN";
    private const int MaxRateLimitRetries = 3;
    private const int RateLimitWindowSeconds = 61;

    private readonly CookieContainer _cookies = new();
    private HttpClient? _client;
    private string? _csrfToken;

    /// <summary>報告裡的身分名稱</summary>
    public string Name => name;

    private HttpClient Client => _client ??= new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        CookieContainer = _cookies,
        UseProxy = false,
    })
    {
        BaseAddress = baseUrl,
    };

    /// <summary>
    /// 用登入頁的「以使用者 ID 登入」登入，並取得登入後的 anti-forgery token
    /// </summary>
    /// <param name="profileId">測試帳號的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task LoginAsync(string profileId, CancellationToken cancellationToken)
    {
        var loginToken = await ReadTokenAsync(LoginPath, cancellationToken);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["devUserId"] = profileId,
            [TokenField] = loginToken,
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{LoginPath}?handler=DevLogin") { Content = content };
        using var response = await Client.SendAsync(request, cancellationToken);
        if (_cookies.GetCookies(baseUrl)[AuthenticationCookie] is null)
        {
            throw new ProbeException($"無法用測試帳號「{name}」登入（{(int)response.StatusCode}）："
                + "確認網站是 Development 環境，並在 Tools/DevSeed 執行 dotnet run devseed.cs -- list 看帳號是否存在。");
        }

        // token 和登入的人綁在一起，登入後要重新取得
        _csrfToken = await ReadTokenAsync("/", cancellationToken);
    }

    /// <summary>
    /// 送出請求；被限流（429）時等到可以再送
    /// </summary>
    /// <param name="method">HTTP 方法</param>
    /// <param name="url">網址（不含主機）</param>
    /// <param name="body">JSON 內容；null 時不送內容，<see cref="MalformedJson"/> 時送出不完整的 JSON</param>
    /// <param name="withToken">是否帶 anti-forgery token</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>回應</returns>
    public async Task<ProbeResponse> SendAsync(string method, string url, object? body, bool withToken, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            if (body is not null)
            {
                request.Content = new StringContent(ReferenceEquals(body, MalformedJson) ? "{" : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            }

            if (withToken)
            {
                request.Headers.Add(CsrfHeader, _csrfToken ?? throw new ProbeException($"「{name}」還沒登入，沒有 anti-forgery token。"));
            }

            using var response = await Client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxRateLimitRetries)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(RateLimitWindowSeconds);
                Console.Error.WriteLine($"未登入的請求被限流，等 {wait.TotalSeconds:0} 秒再繼續。");
                await Task.Delay(wait + TimeSpan.FromSeconds(1), cancellationToken);
                continue;
            }

            return new ProbeResponse(
                (int)response.StatusCode,
                response.Headers.Location?.OriginalString,
                await response.Content.ReadAsStringAsync(cancellationToken),
                response.Headers.Age is not null,
                attempt > 0);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _client?.Dispose();

    /// <summary>
    /// 打開頁面，取得表單裡的 anti-forgery token
    /// </summary>
    /// <param name="path">頁面路徑</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>token</returns>
    private async Task<string> ReadTokenAsync(string path, CancellationToken cancellationToken)
    {
        var page = await SendAsync("GET", path, null, false, cancellationToken);
        var document = new HtmlDocument();
        document.LoadHtml(page.Body);
        var token = document.DocumentNode.SelectSingleNode($"//input[@name='{TokenField}']")?.GetAttributeValue("value", string.Empty);
        return string.IsNullOrEmpty(token)
            ? throw new ProbeException($"{path} 找不到 anti-forgery token（{page.Status}）。")
            : HtmlEntity.DeEntitize(token);
    }
}

/// <summary>
/// 各種身分的工作階段；用到時才登入，每種身分只登入一次
/// </summary>
/// <param name="baseUrl">dev server 的網址</param>
sealed class SessionPool(Uri baseUrl) : IDisposable
{
    private readonly Dictionary<string, Session> _sessions = [];

    /// <summary>未登入</summary>
    public Session Anonymous { get; } = new(baseUrl, "未登入");

    /// <summary>
    /// 取得登入好的工作階段
    /// </summary>
    /// <param name="profileId">測試帳號的 ProfileID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>工作階段</returns>
    public async Task<Session> GetAsync(string profileId, CancellationToken cancellationToken)
    {
        if (_sessions.TryGetValue(profileId, out var existing))
        {
            return existing;
        }

        var session = new Session(baseUrl, Accounts.NameOf(profileId));
        _sessions[profileId] = session;
        await session.LoginAsync(profileId, cancellationToken);
        return session;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Anonymous.Dispose();
        foreach (var session in _sessions.Values)
        {
            session.Dispose();
        }
    }
}

/// <summary>
/// 頁面 GET 時接受的一個 id 參數
/// </summary>
/// <param name="Name">參數名稱</param>
/// <param name="IsProperty">是不是 [BindProperty(SupportsGet = true)] 的屬性；屬性對每個 GET handler 都有效</param>
sealed record PageParameter(string Name, bool IsProperty);

/// <summary>
/// 讀 PageModel 的原始碼，找出 GET 時接受的 id 參數，並對應到資源種類
/// </summary>
static class PageParameterReader
{
    /// <summary>
    /// id 只用來在自己的資料裡找，找不到也照常顯示的頁面：狀態碼看不出有沒有擋住，所以不檢查
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> OwnDataPages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["/Lists"] = "deleted 只在自己最近刪除的清單裡找，用來顯示「復原」",
        ["/Novels/Join/{token}"] = "用邀請連結的隨機代碼存取，拿到連結的會員本來就能加入（Issue #396）",
    };

    private static readonly string[] IdTypes = ["int", "int?", "string", "string?", "Guid", "Guid?"];

    /// <summary>
    /// 讀取頁面的 id 參數
    /// </summary>
    /// <param name="repoRoot">repo 根目錄</param>
    /// <param name="page">頁面</param>
    /// <returns>id 參數；沒有 PageModel 或沒有 id 時是空的</returns>
    public static List<PageParameter> Read(string repoRoot, PageEntry page)
    {
        var path = Path.Combine(repoRoot, page.File + ".cs");
        if (!File.Exists(path))
        {
            return [];
        }

        var parameters = new List<PageParameter>();
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot();
        foreach (var model in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var getHandler = model.Members.OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.Text is "OnGet" or "OnGetAsync");
            if (getHandler is null)
            {
                continue;
            }

            parameters.AddRange(getHandler.ParameterList.Parameters
                .Where(p => IsId(p.Identifier.Text, p.Type))
                .Select(p => new PageParameter(p.Identifier.Text, IsProperty: false)));
            parameters.AddRange(model.Members.OfType<PropertyDeclarationSyntax>()
                .Where(p => SupportsGet(p) && IsId(p.Identifier.Text, p.Type))
                .Select(p => new PageParameter(p.Identifier.Text, IsProperty: true)));
        }

        return parameters;
    }

    /// <summary>
    /// 依頁面的資料夾與參數名稱判斷是哪種資源
    /// </summary>
    /// <param name="route">頁面路由</param>
    /// <param name="parameters">頁面的 id 參數</param>
    /// <returns>資源種類；看不出來時為 null</returns>
    public static ResourceKind? Resolve(string route, IReadOnlyList<PageParameter> parameters)
    {
        // 同時要系列與小說的頁面，兩個 id 必須互相對得上，否則擁有者也打不開
        if (parameters.Count == 2)
        {
            return route.StartsWith("/Creator/Series", StringComparison.OrdinalIgnoreCase) && Has(parameters, "Id") && Has(parameters, "NovelId")
                ? ResourceKind.SeriesNovel
                : null;
        }

        if (parameters.Count != 1)
        {
            return null;
        }

        return parameters[0].Name.ToLowerInvariant() switch
        {
            "novelid" when route.Equals("/Creator/Recruitment", StringComparison.OrdinalIgnoreCase) => ResourceKind.RecruitmentNovel,
            "novelid" => ResourceKind.Novel,
            "episodeid" when route.Equals("/Creator/Citations", StringComparison.OrdinalIgnoreCase) => ResourceKind.MainLineEpisode,
            "episodeid" => ResourceKind.Episode,
            "articleid" => ResourceKind.Article,
            "seriesid" => ResourceKind.Series,
            "id" => ResolveByFolder(route),
            _ => null,
        };
    }

    /// <summary>
    /// 參數只叫 id 時，依頁面所在的資料夾判斷資源種類
    /// </summary>
    /// <param name="route">頁面路由</param>
    /// <returns>資源種類；看不出來時為 null</returns>
    private static ResourceKind? ResolveByFolder(string route)
    {
        // 新增章節的 id 是小說，其他章節頁面的 id 是章節；較長的前綴要排在前面
        (string Prefix, ResourceKind Kind)[] folders =
        [
            ("/Episodes/Create", ResourceKind.Novel),
            ("/Episodes/", ResourceKind.Episode),
            ("/Novels/", ResourceKind.Novel),
            ("/Articles/", ResourceKind.Article),
            ("/Announcements/", ResourceKind.Announcement),
            ("/Feedbacks/", ResourceKind.Feedback),
            ("/Creator/Series", ResourceKind.Series),
            ("/Creator/Work", ResourceKind.Novel),
            ("/Identity/Profile/", ResourceKind.Profile),
            ("/Involvings/BecomeProfessional", ResourceKind.Profile),
        ];
        foreach (var (prefix, kind) in folders)
        {
            if (route.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return kind;
            }
        }

        return null;
    }

    /// <summary>
    /// 有沒有指定名稱的參數（不分大小寫）
    /// </summary>
    /// <param name="parameters">頁面的 id 參數</param>
    /// <param name="name">參數名稱</param>
    /// <returns>有時為 true</returns>
    private static bool Has(IEnumerable<PageParameter> parameters, string name) =>
        parameters.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 參數是不是 id：名稱是 id 或以 Id 結尾，而且型別可以放 id
    /// </summary>
    /// <param name="name">參數名稱</param>
    /// <param name="type">參數型別</param>
    /// <returns>是 id 時為 true</returns>
    private static bool IsId(string name, TypeSyntax? type) =>
        (name.Equals("id", StringComparison.OrdinalIgnoreCase) || name.EndsWith("Id", StringComparison.Ordinal))
        && IdTypes.Contains(type?.ToString());

    /// <summary>
    /// 屬性在 GET 時會不會從網址繫結
    /// </summary>
    /// <param name="property">PageModel 的屬性</param>
    /// <returns>會繫結時為 true</returns>
    private static bool SupportsGet(PropertyDeclarationSyntax property) => property.AttributeLists
        .SelectMany(l => l.Attributes)
        .Where(a => a.Name.ToString() is "BindProperty" or "FromQuery" or "FromRoute")
        .Any(a => a.Name.ToString() != "BindProperty"
            || a.ArgumentList?.Arguments.Any(x => x.NameEquals?.Name.Identifier.Text == "SupportsGet"
                && x.Expression.IsKind(SyntaxKind.TrueLiteralExpression)) == true);
}

/// <summary>
/// 看不到的作品種類，決定要套用哪些入口
/// </summary>
enum HiddenKind
{
    /// <summary>小說</summary>
    Novel,

    /// <summary>章節</summary>
    Episode,

    /// <summary>文章、公告與意見回饋（同一張表）</summary>
    Article,

    /// <summary>評論</summary>
    Comment,

    /// <summary>投票</summary>
    Voting,
}

/// <summary>
/// DevSeed 建立的一份看不到的內容
/// </summary>
/// <param name="Code">標題與內文裡的代碼，例如 VIS-NOVEL-BLOCKED</param>
/// <param name="Kind">種類</param>
/// <param name="Id">ID</param>
/// <param name="SubId">評論的一則回覆，或投票的一個選項；其他種類是 0</param>
sealed record HiddenWork(string Code, HiddenKind Kind, int Id, int SubId = 0)
{
    /// <summary>代碼的開頭</summary>
    public const string CodePrefix = "VIS-";

    /// <summary>找出文字裡的代碼</summary>
    public static readonly Regex CodePattern = new("VIS-[A-Z]+-[A-Z]+");

    /// <summary>
    /// 從資料庫（唯讀）找出 DevSeed 建立的看不到的內容
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>內容；沒有時為空</returns>
    public static async Task<List<HiddenWork>> LoadAsync(ApplicationDbContext context, CancellationToken cancellationToken)
    {
        var novels = await context.Novels
            .Where(n => n.Title!.Contains(CodePrefix))
            .Select(n => new { Text = n.Title, Id = n.NovelID, SubId = 0 })
            .ToListAsync(cancellationToken);
        var episodes = await context.Episodes
            .Where(e => e.Title!.Contains(CodePrefix))
            .Select(e => new { Text = e.Title, Id = e.EpisodeID, SubId = 0 })
            .ToListAsync(cancellationToken);
        var articles = await context.Articles
            .Where(a => a.Title!.Contains(CodePrefix))
            .Select(a => new { Text = a.Title, Id = a.ArticleID, SubId = 0 })
            .ToListAsync(cancellationToken);
        var comments = await context.Comments
            .Where(c => c.Content!.Contains(CodePrefix))
            .Select(c => new { Text = c.Content, Id = c.CommentID, SubId = c.Messages!.Min(m => (int?)m.MessageID) ?? 0 })
            .ToListAsync(cancellationToken);
        var votings = await context.Votings
            .Where(v => v.Title!.Contains(CodePrefix))
            .Select(v => new { Text = v.Title, Id = v.VotingID, SubId = v.NormalOptions!.Min(o => (int?)o.NormalOptionID) ?? 0 })
            .ToListAsync(cancellationToken);

        List<HiddenWork> works =
        [
            .. novels.Select(x => new HiddenWork(CodeOf(x.Text), HiddenKind.Novel, x.Id)),
            .. episodes.Select(x => new HiddenWork(CodeOf(x.Text), HiddenKind.Episode, x.Id)),
            .. articles.Select(x => new HiddenWork(CodeOf(x.Text), HiddenKind.Article, x.Id)),
            .. comments.Select(x => new HiddenWork(CodeOf(x.Text), HiddenKind.Comment, x.Id, x.SubId)),
            .. votings.Select(x => new HiddenWork(CodeOf(x.Text), HiddenKind.Voting, x.Id, x.SubId)),
        ];

        // 其他人的內容剛好有相同的開頭時不能當成目標：「停止互動」會對它送出留言
        return works.Where(w => VisibilityTable.Viewers.ContainsKey(w.Code)).ToList();
    }

    /// <summary>
    /// 取出文字裡的代碼
    /// </summary>
    /// <param name="text">標題或內文</param>
    /// <returns>代碼；沒有時為空字串</returns>
    private static string CodeOf(string? text) => CodePattern.Match(text ?? string.Empty).Value;
}

/// <summary>
/// 一個用 id 指定作品的讀取入口
/// </summary>
/// <param name="Route">路由，和 ApiInventory、PageInventory 的輸出相同</param>
/// <param name="Kind">id 是哪種作品</param>
/// <param name="Url">網址，{0} 換成 id</param>
/// <param name="CodeKind">入口只給這一類文章用時，代碼的中段（ARTICLE、FEEDBACK、NOTICE）；不限時為 null</param>
/// <param name="IsDetail">是不是直接顯示作品：看不到的人要得到 404，看得到的人要看得到代碼</param>
sealed record ReadEntry(string Route, HiddenKind Kind, string Url, string? CodeKind = null, bool IsDetail = false);

/// <summary>
/// 可見性的期望表：誰看得到、有哪些入口。依 ContentVisibility 的規則寫，不是照抄目前的行為
/// </summary>
static class VisibilityTable
{
    /// <summary>
    /// 每種看不到的內容，還有誰看得到
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Viewers = new Dictionary<string, string[]>
    {
        // 被封鎖：作者與管理者
        ["VIS-NOVEL-BLOCKED"] = [Accounts.Author, Accounts.Manager, Accounts.Administrator],
        ["VIS-ARTICLE-BLOCKED"] = [Accounts.Author, Accounts.Manager, Accounts.Administrator],
        ["VIS-FEEDBACK-BLOCKED"] = [Accounts.Author, Accounts.Manager, Accounts.Administrator],
        ["VIS-NOTICE-BLOCKED"] = [Accounts.Manager, Accounts.Administrator],

        // 私人房間（Issue #396）：作者、成員（DevSeed 把讀者設為成員）與管理者
        ["VIS-NOVEL-PRIVATE"] = [Accounts.Author, Accounts.Reader, Accounts.Manager, Accounts.Administrator],

        // 已刪除：只有管理者，作者也看不到
        ["VIS-NOVEL-DELETED"] = [Accounts.Manager, Accounts.Administrator],
        ["VIS-EP-DELETED"] = [Accounts.Manager, Accounts.Administrator],
        ["VIS-ARTICLE-DELETED"] = [Accounts.Manager, Accounts.Administrator],
        ["VIS-FEEDBACK-DELETED"] = [Accounts.Manager, Accounts.Administrator],
        ["VIS-NOTICE-DELETED"] = [Accounts.Manager, Accounts.Administrator],

        // 還沒發布：作者與可以編輯小說的管理員，管理者看不到
        ["VIS-EP-SCHEDULED"] = [Accounts.Author, Accounts.Administrator],

        // 被封鎖的評論：在評論區折疊顯示（見 IsCommentArea），其他地方只有替代文字
        ["VIS-COMMENT-BLOCKED"] = [],
    };

    /// <summary>
    /// 用 id 指定作品的讀取入口
    /// </summary>
    public static readonly ReadEntry[] Entries =
    [
        new("/Novels/Details/{id}", HiddenKind.Novel, "/Novels/Details/{0}", IsDetail: true),
        new("/Novels/Details/{id}", HiddenKind.Novel, "/Novels/Details/{0}?handler=Episodes&novelId={0}&pageIndex=1"),
        new("/Novels/Details/{id}", HiddenKind.Novel, "/Novels/Details/{0}?handler=Markdown"),
        new("/Novels/Edit/{id}", HiddenKind.Novel, "/Novels/Edit/{0}"),
        new("/Novels/Delete/{id}", HiddenKind.Novel, "/Novels/Delete/{0}"),
        new("/Novels/Recruitment/{id:int}", HiddenKind.Novel, "/Novels/Recruitment/{0}"),
        new("/Episodes/Create/{id}", HiddenKind.Novel, "/Episodes/Create/{0}"),
        new("/Follows/Followers", HiddenKind.Novel, "/Follows/Followers?id={0}"),
        new("/Involvings/Involvers", HiddenKind.Novel, "/Involvings/Involvers?id={0}"),
        new("/Involvings/InvolveNovel", HiddenKind.Novel, "/Involvings/InvolveNovel?id={0}"),
        new("/Creator/Work", HiddenKind.Novel, "/Creator/Work?id={0}"),
        new("/Creator/Recruitment", HiddenKind.Novel, "/Creator/Recruitment?novelId={0}"),
        new("/api/v1/novels/{novelId:int}/members", HiddenKind.Novel, "/api/v1/novels/{0}/members"),
        new("/api/v1/comments", HiddenKind.Novel, "/api/v1/comments?from=Novels&fromID={0}&page=1", IsDetail: true),
        new("/api/Views/Daily", HiddenKind.Novel, "/api/Views/Daily?type=novel&id={0}"),
        new("/api/Views/GetNovelViews/{id}", HiddenKind.Novel, "/api/Views/GetNovelViews/{0}"),

        new("/Episodes/Details", HiddenKind.Episode, "/Episodes/Details?id={0}", IsDetail: true),
        new("/Episodes/Details", HiddenKind.Episode, "/Episodes/Details?id={0}&handler=Markdown"),
        new("/Episodes/Edit", HiddenKind.Episode, "/Episodes/Edit?id={0}"),
        new("/Episodes/Delete/{id}", HiddenKind.Episode, "/Episodes/Delete/{0}"),
        new("/Creator/Citations", HiddenKind.Episode, "/Creator/Citations?episodeId={0}"),
        new("/api/v1/comments", HiddenKind.Episode, "/api/v1/comments?from=Episodes&fromID={0}&page=1", IsDetail: true),
        new("/api/v1/votings/ByEpisode/{episodeId}", HiddenKind.Episode, "/api/v1/votings/ByEpisode/{0}"),
        new("/api/v1/episodes/{episodeId:int}/ankas", HiddenKind.Episode, "/api/v1/episodes/{0}/ankas"),

        new("/Articles/Details", HiddenKind.Article, "/Articles/Details?id={0}", "ARTICLE", IsDetail: true),
        new("/Articles/Edit", HiddenKind.Article, "/Articles/Edit?id={0}"),
        new("/Articles/Delete", HiddenKind.Article, "/Articles/Delete?id={0}"),
        new("/Announcements/Details", HiddenKind.Article, "/Announcements/Details?id={0}", "NOTICE", IsDetail: true),
        new("/Announcements/Edit", HiddenKind.Article, "/Announcements/Edit?id={0}"),
        new("/Announcements/Delete", HiddenKind.Article, "/Announcements/Delete?id={0}"),
        new("/Feedbacks/Details", HiddenKind.Article, "/Feedbacks/Details?id={0}", "FEEDBACK", IsDetail: true),
        new("/Feedbacks/Edit", HiddenKind.Article, "/Feedbacks/Edit?id={0}"),
        new("/Feedbacks/Delete", HiddenKind.Article, "/Feedbacks/Delete?id={0}"),
        new("/Involvings/ArticleInvolvers", HiddenKind.Article, "/Involvings/ArticleInvolvers?id={0}"),
        new("/Involvings/InvolveArticle", HiddenKind.Article, "/Involvings/InvolveArticle?id={0}"),
        new("/Creator/Work", HiddenKind.Article, "/Creator/Work?type=Article&id={0}"),
        new("/api/v1/comments", HiddenKind.Article, "/api/v1/comments?from=Articles&fromID={0}&page=1", IsDetail: true),
        new("/api/Views/Daily", HiddenKind.Article, "/api/Views/Daily?type=article&id={0}"),
        new("/api/Views/GetArticleViews/{id}", HiddenKind.Article, "/api/Views/GetArticleViews/{0}"),

        new("/api/v1/messages/ByComment/{commentId}", HiddenKind.Comment, "/api/v1/messages/ByComment/{0}", IsDetail: true),
    ];

    /// <summary>
    /// id 不是作品，但頁面會列出作品的讀取入口，以及 id 是哪種資源
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ResourceKind> RelatedEntries = new Dictionary<string, ResourceKind>(StringComparer.OrdinalIgnoreCase)
    {
        ["/Lists/{id:int}"] = ResourceKind.HiddenList,
        ["/Series/{id:int}"] = ResourceKind.HiddenSeries,
        ["/Creator/SeriesEdit"] = ResourceKind.HiddenSeries,
        ["/Creator/SeriesReaders"] = ResourceKind.HiddenSeries,
        ["/Creator/SeriesCharacterCard"] = ResourceKind.HiddenSeries,
        ["/Involvings/InvolveCreator"] = ResourceKind.Profile,
        ["/Involvings/BecomeProfessional"] = ResourceKind.Profile,
    };

    /// <summary>
    /// 有 id 但不檢查的讀取入口與原因
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> SkippedEntries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["/Novels/Join/{token}"] = "用邀請連結的隨機代碼存取，拿到連結的會員會看到作品標題",
        ["/Creator/SeriesNovel"] = "兩個 id 都要是自己的，在「越權（頁面）」檢查",
        ["/Preview/{token?}"] = "試閱用密碼存取，和作品無關",
        ["/api/v1/previews/{token}/status"] = "試閱用密碼存取，和作品無關",
        ["/sitemap-{page:int}.xml"] = "作品超過一個檔案的上限才會分頁，內容和 /sitemap.xml 同一份",
    };

    /// <summary>
    /// 被封鎖的會員還能呼叫的寫入 API：減少影響、只影響自己，或只是用 POST 讀取
    /// </summary>
    public static readonly HashSet<string> BannedAllowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "DELETE /api/v1/comments/{id}",
        "DELETE /api/v1/messages/{id}",
        "DELETE /api/v1/articles/{id:int}/like",
        "DELETE /api/v1/novels/{id:int}/like",
        "DELETE /api/v1/follows/authors/{id}",
        "DELETE /api/v1/follows/novels/{id:int}",
        "DELETE /api/v1/novels/{novelId:int}/members/me",
        "DELETE /api/v1/lists/{id:int}",
        "DELETE /api/v1/lists/{id:int}/items/{itemId:int}",
        "DELETE /api/v1/lists/{id:int}/watched-items",
        "POST /api/v1/lists/watch-later/items",
        "PUT /api/v1/episodes/{episodeId:int}/read",
        "POST /api/v1/views",
        "POST /api/shares/visits",
        "POST /api/v1/recommendations/clicks",
        "POST /api/v1/recommendations/impressions",
        "POST /api/v1/recommendations/feedback",
        "DELETE /api/v1/recommendations/feedback/{contentType}/{contentId:int}",
        "POST /api/v1/judge/probabilities",
        "POST /api/v1/judge/tables",
        "POST /api/v1/previews/{token}/content",
        "POST /api/v1/previews/{token}/revoke",
        "POST /api/Views/GetBatchArticleViews",
        "POST /api/Views/GetBatchNovelViews",
    };

    /// <summary>
    /// 打開每個入口的身分；null 是未登入
    /// </summary>
    public static readonly string?[] Identities = [null, Accounts.Newcomer, Accounts.Reader, Accounts.Author, Accounts.Manager, Accounts.Administrator];

    /// <summary>
    /// 這個身分看不看得到
    /// </summary>
    /// <param name="code">代碼；列表的內文預覽可能把結尾截斷</param>
    /// <param name="profileId">身分；未登入時為 null</param>
    /// <returns>看得到時為 true</returns>
    public static bool CanView(string code, string? profileId) => profileId != null
        && Viewers.Any(v => v.Key.StartsWith(code, StringComparison.Ordinal) && v.Value.Contains(profileId));

    /// <summary>
    /// 是不是評論區的 API：被封鎖的評論會回傳給前端折疊顯示，不算露出來
    /// </summary>
    /// <param name="url">網址</param>
    /// <returns>是評論區時為 true</returns>
    public static bool IsCommentArea(string url) => url.StartsWith("/api/v1/comments", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("/api/v1/messages", StringComparison.OrdinalIgnoreCase)
        || url.EndsWith("/ankas", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 依清單排出所有請求並執行，DELETE 排在最後
/// </summary>
/// <param name="repoRoot">repo 根目錄</param>
/// <param name="apis">API 清單</param>
/// <param name="pages">頁面清單</param>
/// <param name="catalog">測試資源</param>
/// <param name="hiddenWorks">看不到的內容</param>
/// <param name="sessions">各種身分的工作階段</param>
/// <param name="filter">只檢查路由包含這段文字的項目；null 時全部檢查</param>
sealed class Prober(
    string repoRoot,
    List<ApiEndpoint> apis,
    List<PageEntry> pages,
    TargetCatalog catalog,
    List<HiddenWork> hiddenWorks,
    SessionPool sessions,
    string? filter)
{
    private const string LoginPath = "/Identity/Account/Login";
    private const string AccessDeniedPath = "/Identity/Account/AccessDenied";
    private const string AnonymousAccess = "anonymous";
    private const string PlaceholderId = "1";
    private const string NotFoundNote = "404 看不出是授權擋下的，還是通過授權後找不到資源；請讀頁面的授權設定確認";

    /// <summary>
    /// CSRF 檢查用的 id：不存在的資源，anti-forgery 沒有擋住時也不會改到資料
    /// </summary>
    private const string MissingId = "2147483647";

    /// <summary>
    /// 兩份清單裡「只要登入」的 access 值（API 是 login，頁面是 authenticated）
    /// </summary>
    private static readonly string[] LoginOnlyAccess = ["login", "authenticated"];

    /// <summary>
    /// 「停止互動」送出的評論與回覆；出現在資料庫裡就代表沒有擋住
    /// </summary>
    private const string InteractionText = "[AuthzProbe] 這則留言不應該被存進資料庫";

    private readonly List<PlannedProbe> _planned = [];
    private readonly List<ProbeResult> _results = [];

    /// <summary>已經註明不必檢查擁有者的 endpoint 與頁面</summary>
    public List<string> OpenEndpoints { get; } = [];

    /// <summary>
    /// 執行全部檢查
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果，依檢查的種類排序</returns>
    public async Task<List<ProbeResult>> RunAsync(CancellationToken cancellationToken)
    {
        var selectedApis = apis.Where(a => IsSelected(a.Route)).ToList();
        var selectedPages = pages.Where(p => IsSelected(p.Route)).ToList();

        PlanAnonymous(selectedApis, selectedPages);
        PlanRoles(selectedApis, selectedPages);
        PlanCsrf(selectedApis);
        PlanApiOwnership(selectedApis);
        PlanPageOwnership(selectedPages);
        PlanCache(selectedApis);
        PlanInteractions();
        PlanBanned(selectedApis);

        // 只讀取，而且請求最多：每種身分各自同時執行，在其他檢查送出寫入之前跑完
        await CheckVisibilityAsync(selectedApis, selectedPages, cancellationToken);

        // 真的有洞時 DELETE 會刪掉測試資料，排在最後才不會影響其他檢查。
        // DELETE 之間先刪底下的（清單項目、回覆）再刪上層的（清單、評論），否則上層被刪掉後，底下的 404 會被當成有擋住
        foreach (var probe in _planned.OrderBy(p => p.DeleteOrder))
        {
            _results.Add(await probe.RunAsync(cancellationToken));
        }

        return [.. _results.OrderBy(r => Array.IndexOf(Checks.All, r.Check))];
    }

    /// <summary>
    /// 路由是否符合 --filter
    /// </summary>
    /// <param name="route">路由範本</param>
    /// <returns>沒有篩選或符合時為 true</returns>
    private bool IsSelected(string route) => filter is null || route.Contains(filter, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 排定一項檢查，並決定執行順序
    /// </summary>
    /// <param name="method">HTTP 方法</param>
    /// <param name="url">網址</param>
    /// <param name="runAsync">送出請求並判斷結果</param>
    private void Plan(string method, string url, Func<CancellationToken, Task<ProbeResult>> runAsync)
    {
        // 路徑越深越早刪；回覆和評論一樣深，但回覆會跟著評論一起刪除，所以評論再往後排
        const int afterEverything = 100;
        var deleteOrder = method != "DELETE" ? 0
            : afterEverything - (url.Count(c => c == '/') * 2) + (url.Contains("/comments/", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        _planned.Add(new PlannedProbe(deleteOrder, runAsync));
    }

    /// <summary>
    /// 檢查 1：未登入
    /// </summary>
    /// <param name="selectedApis">API</param>
    /// <param name="selectedPages">頁面</param>
    private void PlanAnonymous(List<ApiEndpoint> selectedApis, List<PageEntry> selectedPages)
    {
        foreach (var api in selectedApis.Where(a => a.Access != AnonymousAccess))
        {
            var url = FillRoute(api.Route, _ => PlaceholderId);
            Plan(api.Verb, url, async token =>
            {
                var response = await sessions.Anonymous.SendAsync(api.Verb, url, BodyFor(api, new { }), false, token);
                return new ProbeResult(Checks.Anonymous, sessions.Anonymous.Name, api.Verb, url, "401", response.Describe(),
                    response.Status == 401 ? Outcome.Passed : Outcome.Failed);
            });
        }

        foreach (var page in selectedPages.Where(p => p.Access != AnonymousAccess))
        {
            var url = FillRoute(page.Route, _ => PlaceholderId);
            Plan("GET", url, async token =>
            {
                var response = await sessions.Anonymous.SendAsync("GET", url, null, false, token);
                // 網址用的是假的 id：授權漏掉時 handler 也會因為找不到資源回 404，所以 404 不能算有擋住
                var outcome = response.RedirectsTo(LoginPath) || response.Status is 401 or 403 ? Outcome.Passed
                    : response.IsSuccess ? Outcome.Failed
                    : Outcome.Inconclusive;
                return new ProbeResult(Checks.Anonymous, sessions.Anonymous.Name, "GET", url, "導向登入頁或 401／403", response.Describe(), outcome,
                    response.Status == 404 ? NotFoundNote : null);
            });
        }
    }

    /// <summary>
    /// 檢查 2：角色
    /// </summary>
    /// <param name="selectedApis">API</param>
    /// <param name="selectedPages">頁面</param>
    private void PlanRoles(List<ApiEndpoint> selectedApis, List<PageEntry> selectedPages)
    {
        foreach (var page in selectedPages.Where(p => IsRestricted(p.Access)))
        {
            var url = FillRoute(page.Route, _ => PlaceholderId);
            Plan("GET", url, async token =>
            {
                var reader = await sessions.GetAsync(Accounts.Reader, token);
                var response = await reader.SendAsync("GET", url, null, false, token);
                var outcome = response.RedirectsTo(AccessDeniedPath) || response.Status == 403 ? Outcome.Passed
                    : response.IsSuccess ? Outcome.Failed
                    : Outcome.Inconclusive;
                return new ProbeResult(Checks.Role, reader.Name, "GET", url, "導向 AccessDenied 或 403", response.Describe(), outcome,
                    response.Status == 404 ? NotFoundNote : null);
            });
        }

        // 會改資料、期望表標為管理者的 endpoint 在越權檢查用真的資源測，這裡只補讀取的
        foreach (var api in selectedApis.Where(a => IsRestricted(a.Access) || (!a.IsUnsafeVerb && RuleOf(a)?.Caller == Caller.Manager)))
        {
            var url = FillRoute(api.Route, _ => PlaceholderId);
            Plan(api.Verb, url, async token =>
            {
                var reader = await sessions.GetAsync(Accounts.Reader, token);
                var response = await reader.SendAsync(api.Verb, url, BodyFor(api, new { }), api.IsUnsafeVerb, token);
                var outcome = response.Status == 403 ? Outcome.Passed : response.IsSuccess ? Outcome.Failed : Outcome.Inconclusive;
                return new ProbeResult(Checks.Role, reader.Name, api.Verb, url, "403", response.Describe(), outcome);
            });
        }
    }

    /// <summary>
    /// 檢查 3：CSRF
    /// </summary>
    /// <param name="selectedApis">API</param>
    private void PlanCsrf(List<ApiEndpoint> selectedApis)
    {
        foreach (var api in selectedApis.Where(a => a.IsUnsafeVerb && a.AntiforgeryValidated))
        {
            var url = FillRoute(api.Route, name => name == "contentType" ? "Novel" : MissingId);

            // 路由有 id 時內容要能通過驗證，對照組才會走到找不到資源，和 anti-forgery 的 400 分得開
            var missing = new Target(MissingId, Accounts.Administrator, "不存在的資源", int.MaxValue, int.MaxValue);
            var body = HasId(api) && RuleOf(api)?.Body is { } createBody ? createBody(missing) : new { };
            Plan(api.Verb, url, async token =>
            {
                const string expected = "400（anti-forgery 擋下）";
                var administrator = await sessions.GetAsync(Accounts.Administrator, token);
                var response = await administrator.SendAsync(api.Verb, url, body, false, token);
                ProbeResult Result(Outcome outcome, string? note = null) =>
                    new(Checks.Csrf, administrator.Name, api.Verb, url, expected, response.Describe(), outcome, note);

                if (response.Status == 403)
                {
                    return Result(Outcome.Inconclusive, "先被授權擋下，看不出有沒有驗證 token");
                }

                if (!response.LooksLikeAntiforgeryRejection())
                {
                    return Result(Outcome.Failed, "沒有帶 token，請求仍進到 API");
                }

                var control = await administrator.SendAsync(api.Verb, url, body, true, token);
                if (control.LooksLikeAntiforgeryRejection())
                {
                    // API 自己也回沒有說明的 400。改送不完整的 JSON：anti-forgery 在解析內容之前執行，
                    // 有 token 時會變成資料驗證的 400（有 errors），沒有 token 時應該還是原本的 400
                    response = await administrator.SendAsync(api.Verb, url, Session.MalformedJson, false, token);
                    control = response.LooksLikeAntiforgeryRejection()
                        ? await administrator.SendAsync(api.Verb, url, Session.MalformedJson, true, token)
                        : response;
                }

                return control.LooksLikeAntiforgeryRejection()
                    ? Result(Outcome.Inconclusive, "帶了 token 也是相同的 400，看不出是不是 anti-forgery 擋下的")
                    : Result(Outcome.Passed, $"帶 token 時：{control.Describe()}");
            });
        }
    }

    /// <summary>
    /// 檢查 4：API 的越權存取
    /// </summary>
    /// <param name="selectedApis">API</param>
    private void PlanApiOwnership(List<ApiEndpoint> selectedApis)
    {
        foreach (var api in selectedApis.Where(a => a.IsUnsafeVerb))
        {
            var rule = RuleOf(api);
            if (rule is null)
            {
                if (HasId(api))
                {
                    _results.Add(new ProbeResult(Checks.ApiOwnership, "—", api.Verb, api.Route, "—", "沒有送出", Outcome.Unclassified,
                        "請在 probe.cs 的 ExpectationTable 註明誰可以呼叫"));
                }

                continue;
            }

            if (rule.Caller is Caller.AnyMember or Caller.PasswordHolder)
            {
                OpenEndpoints.Add($"`{api.Key}`：{rule.Reason}");
                continue;
            }

            var targets = catalog.Get(rule.Resource);
            if (targets.Count == 0)
            {
                _results.Add(new ProbeResult(Checks.ApiOwnership, "—", api.Verb, api.Route, "403 或 404", "沒有送出", Outcome.Skipped, $"沒有測試資料：{rule.Resource}"));
                continue;
            }

            foreach (var target in targets)
            {
                var url = FillRoute(api.Route, name => name == "itemId" ? target.SubId.ToString() : target.Id);
                Plan(api.Verb, url, async token =>
                {
                    var attacker = await sessions.GetAsync(Accounts.Newcomer, token);
                    var body = rule.Body?.Invoke(target) ?? new { };
                    var response = await attacker.SendAsync(api.Verb, url, body, true, token);
                    var outcome = response.Status is 403 or 404 ? Outcome.Passed : response.IsSuccess ? Outcome.Failed : Outcome.Inconclusive;
                    return new ProbeResult(Checks.ApiOwnership, attacker.Name, api.Verb, url, "403 或 404", response.Describe(), outcome,
                        $"目標：{target.Label}；{rule.Reason}");
                });
            }
        }

        if (filter is null)
        {
            var known = apis.Select(a => a.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in ExpectationTable.Rules.Keys.Where(k => !known.Contains(k)))
            {
                var parts = key.Split(' ', 2);
                _results.Add(new ProbeResult(Checks.ApiOwnership, "—", parts[0], parts[1], "—", "沒有送出", Outcome.Unclassified,
                    "期望表有、API 清單沒有：路由改過或已移除，請更新期望表"));
            }
        }
    }

    /// <summary>
    /// 檢查 4：頁面的越權存取。只要登入就能打開、又用 id 指定資源的頁面
    /// </summary>
    /// <param name="selectedPages">頁面</param>
    private void PlanPageOwnership(List<PageEntry> selectedPages)
    {
        foreach (var page in selectedPages.Where(p => LoginOnlyAccess.Contains(p.Access)))
        {
            var parameters = PageParameterReader.Read(repoRoot, page);
            if (parameters.Count == 0)
            {
                continue;
            }

            if (PageParameterReader.OwnDataPages.TryGetValue(page.Route, out var ownDataReason))
            {
                OpenEndpoints.Add($"`GET {page.Route}`：{ownDataReason}");
                continue;
            }

            if (PageParameterReader.Resolve(page.Route, parameters) is not { } kind)
            {
                _results.Add(new ProbeResult(Checks.PageOwnership, "—", "GET", page.Route, "—", "沒有送出", Outcome.Unclassified,
                    $"看不出參數 {string.Join("、", parameters.Select(p => p.Name))} 是哪種資源，請在 PageParameterReader 補上對應"));
                continue;
            }

            PlanPage(page, parameters, kind, string.Empty);

            // 屬性繫結的 id 對其他 GET handler（例如匯出）也有效，一起檢查
            if (parameters.All(p => p.IsProperty))
            {
                foreach (var handler in page.Handlers.Where(h => h.StartsWith("OnGet", StringComparison.Ordinal) && h != "OnGet"))
                {
                    PlanPage(page, parameters, kind, $"handler={handler["OnGet".Length..]}");
                }
            }

            // 作品數據頁用 Type 切換小說與文章，預設是小說
            if (page.Route.Equals("/Creator/Work", StringComparison.OrdinalIgnoreCase))
            {
                PlanPage(page, parameters, ResourceKind.Article, "Type=Article");
            }
        }
    }

    /// <summary>
    /// 排定一個頁面的越權檢查：攻擊者先開，再由擁有者開同一個網址當對照
    /// </summary>
    /// <param name="page">頁面</param>
    /// <param name="parameters">頁面的 id 參數</param>
    /// <param name="kind">資源種類</param>
    /// <param name="extraQuery">額外的查詢字串；沒有時為空字串</param>
    private void PlanPage(PageEntry page, List<PageParameter> parameters, ResourceKind kind, string extraQuery)
    {
        const string expected = "403／404 或被導走";
        var targets = catalog.Get(kind);
        if (targets.Count == 0)
        {
            _results.Add(new ProbeResult(Checks.PageOwnership, "—", "GET", page.Route, expected, "沒有送出", Outcome.Skipped, $"沒有測試資料：{kind}"));
            return;
        }

        foreach (var target in targets)
        {
            var url = BuildPageUrl(page.Route, parameters, target, extraQuery);
            Plan("GET", url, async token =>
            {
                var attacker = await sessions.GetAsync(Accounts.Newcomer, token);
                var response = await attacker.SendAsync("GET", url, null, false, token);

                // 擁有者不是測試帳號時（公告）用總管理員當對照
                var ownerId = target.OwnerId is Accounts.Reader or Accounts.Author ? target.OwnerId : Accounts.Administrator;
                var owner = await sessions.GetAsync(ownerId, token);
                var control = await owner.SendAsync("GET", url, null, false, token);

                var isBlocked = response.IsRedirect || response.Status is 403 or 404;
                var outcome = response.IsSuccess ? Outcome.Failed
                    : isBlocked && control.IsSuccess ? Outcome.Passed
                    : Outcome.Inconclusive;
                return new ProbeResult(Checks.PageOwnership, attacker.Name, "GET", url, expected, response.Describe(), outcome,
                    $"目標：{target.Label}；對照（{owner.Name}）：{control.Describe()}");
            });
        }
    }

    /// <summary>
    /// 檢查 5：需登入的回應有沒有被共用快取
    /// </summary>
    /// <param name="selectedApis">API</param>
    private void PlanCache(List<ApiEndpoint> selectedApis)
    {
        foreach (var api in selectedApis.Where(a => a.Verb == "GET" && a.Access != AnonymousAccess
            && a.Review.Any(r => r.Contains("ResponseCache", StringComparison.Ordinal))))
        {
            // 要拿到 200 才會進快取，所以必填的查詢參數要填有效值；type 目前是標籤 API 的作品類型
            var url = FillRoute(api.Route, _ => PlaceholderId) + "?type=novel";
            Plan("GET", url, async token =>
            {
                var reader = await sessions.GetAsync(Accounts.Reader, token);
                ProbeResponse first;
                ProbeResponse second;
                do
                {
                    first = await reader.SendAsync("GET", url, null, false, token);
                    second = await sessions.Anonymous.SendAsync("GET", url, null, false, token);
                }
                while (second.WasRateLimited); // 等限流的時間裡快取可能已經過期，要重來，否則會漏報

                var outcome = second.IsSuccess ? Outcome.Failed
                    : second.Status == 401 && first.IsSuccess ? Outcome.Passed
                    : Outcome.Inconclusive;
                return new ProbeResult(Checks.Cache, sessions.Anonymous.Name, "GET", url, "401", second.Describe(), outcome,
                    $"先由{reader.Name}呼叫：{first.Status}；未登入的回應{(second.IsFromCache ? "有" : "沒有")} Age header（來自伺服器快取）");
            });
        }
    }

    /// <summary>
    /// 檢查 6：看不到的作品有沒有從讀取的入口露出來
    /// </summary>
    /// <param name="selectedApis">API</param>
    /// <param name="selectedPages">頁面</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task CheckVisibilityAsync(List<ApiEndpoint> selectedApis, List<PageEntry> selectedPages, CancellationToken cancellationToken)
    {
        foreach (var code in VisibilityTable.Viewers.Keys.Where(c => hiddenWorks.All(w => w.Code != c)))
        {
            _results.Add(new ProbeResult(Checks.Visibility, "—", "GET", code, "—", "沒有送出", Outcome.Skipped, "沒有測試資料，請用 Tools/DevSeed 重新建立"));
        }

        var visits = BuildVisits(selectedApis, selectedPages);
        var openSessions = new List<(string? ProfileId, Session Session)>();
        foreach (var profileId in VisibilityTable.Identities)
        {
            openSessions.Add((profileId, profileId is null ? sessions.Anonymous : await sessions.GetAsync(profileId, cancellationToken)));
        }

        var results = await Task.WhenAll(openSessions.Select(async s =>
        {
            var rows = new List<ProbeResult>();
            foreach (var (url, detailCode) in visits)
            {
                rows.Add(JudgeVisibility(s.ProfileId, s.Session.Name, url, detailCode, await s.Session.SendAsync("GET", url, null, false, cancellationToken)));
            }

            return rows;
        }));
        _results.AddRange(results.SelectMany(r => r));
    }

    /// <summary>
    /// 排出要打開的讀取入口：沒有 id 的頁面全部打開，有 id 的依 <see cref="VisibilityTable"/>
    /// </summary>
    /// <param name="selectedApis">API</param>
    /// <param name="selectedPages">頁面</param>
    /// <returns>網址，以及直接顯示的作品代碼（不是詳情頁時為 null）</returns>
    private List<(string Url, string? DetailCode)> BuildVisits(List<ApiEndpoint> selectedApis, List<PageEntry> selectedPages)
    {
        const string accountFolder = "/Identity/Account";
        const string profileFolder = "/Identity/Profile";
        var visits = new List<(string Url, string? DetailCode)>();
        var entries = VisibilityTable.Entries.ToLookup(e => e.Route, StringComparer.OrdinalIgnoreCase);

        // 帳號頁不會列出作品，而且有登出之類會改變登入狀態的頁面；後台只有管理者能進，由「角色」檢查
        var routes = selectedPages
            .Where(p => !IsRestricted(p.Access) && !p.Route.StartsWith(accountFolder, StringComparison.OrdinalIgnoreCase))
            .Select(p => (p.Route, HasId: p.Route.Contains('{') || PageParameterReader.Read(repoRoot, p).Count > 0,
                Handlers: p.Handlers.Where(h => h.StartsWith("OnGet", StringComparison.Ordinal) && h != "OnGet").Select(h => h["OnGet".Length..]).ToList()))
            .Concat(selectedApis
                .Where(a => a.Verb == "GET")
                .Select(a => (a.Route, HasId: a.Route.Contains('{'), Handlers: new List<string>())));
        foreach (var (route, hasId, handlers) in routes)
        {
            if (route.StartsWith(profileFolder, StringComparison.OrdinalIgnoreCase))
            {
                // 個人頁：看讀者（留過言、追蹤過）與作者（作品的主人）的
                foreach (var url in new[] { Accounts.Reader, Accounts.Author }.Select(id => $"{route}?id={id}"))
                {
                    visits.Add((url, null));
                    visits.AddRange(handlers.Select(h => ($"{url}&handler={h}&pageIndex=1", (string?)null)));
                }
            }
            else if (entries.Contains(route))
            {
                visits.AddRange(entries[route].SelectMany(entry => hiddenWorks
                    .Where(w => w.Kind == entry.Kind)
                    .Select(w => (string.Format(entry.Url, w.Id), DetailCodeOf(entry, w)))));
            }
            else if (VisibilityTable.RelatedEntries.TryGetValue(route, out var kind))
            {
                if (catalog.Get(kind).Count == 0)
                {
                    _results.Add(new ProbeResult(Checks.Visibility, "—", "GET", route, "—", "沒有送出", Outcome.Skipped, $"沒有測試資料：{kind}"));
                }

                // 系列頁的參數有的叫 id、有的叫 seriesId，兩個都帶
                visits.AddRange(catalog.Get(kind).Select(t => (route.Contains('{') ? FillRoute(route, _ => t.Id) : $"{route}?id={t.Id}&seriesId={t.Id}", (string?)null)));
            }
            else if (VisibilityTable.SkippedEntries.TryGetValue(route, out var reason))
            {
                OpenEndpoints.Add($"`GET {route}`：{reason}（可見性）");
            }
            else if (hasId && !PageParameterReader.OwnDataPages.ContainsKey(route))
            {
                _results.Add(new ProbeResult(Checks.Visibility, "—", "GET", route, "—", "沒有送出", Outcome.Unclassified,
                    "請在 probe.cs 的 VisibilityTable 註明 id 是哪種作品，或為什麼不必檢查"));
            }
            else
            {
                visits.Add((route, null));
                visits.AddRange(handlers.Select(h => ($"{route}?handler={h}", (string?)null)));
            }
        }

        return visits.Distinct().ToList();
    }

    /// <summary>
    /// 入口是不是這份作品的詳情頁
    /// </summary>
    /// <param name="entry">入口</param>
    /// <param name="work">作品</param>
    /// <returns>是詳情頁時為作品的代碼，其他情況為 null</returns>
    private static string? DetailCodeOf(ReadEntry entry, HiddenWork work) =>
        entry.IsDetail && (entry.CodeKind is null || work.Code.Contains($"-{entry.CodeKind}-", StringComparison.Ordinal)) ? work.Code : null;

    /// <summary>
    /// 判斷一個回應有沒有露出這個身分看不到的作品
    /// </summary>
    /// <param name="profileId">身分；未登入時為 null</param>
    /// <param name="name">報告裡的身分名稱</param>
    /// <param name="url">網址</param>
    /// <param name="detailCode">詳情頁的作品代碼；不是詳情頁時為 null</param>
    /// <param name="response">回應</param>
    /// <returns>結果</returns>
    private static ProbeResult JudgeVisibility(string? profileId, string name, string url, string? detailCode, ProbeResponse response)
    {
        const string foldedCode = "VIS-COMMENT-BLOCKED";
        var isCommentArea = VisibilityTable.IsCommentArea(url);
        var leaked = HiddenWork.CodePattern.Matches(response.Body)
            .Select(m => m.Value)
            .Distinct()
            .Where(code => !VisibilityTable.CanView(code, profileId) && !(isCommentArea && code == foldedCode))
            .ToList();
        ProbeResult Result(string expected, Outcome outcome, string? note = null) =>
            new(Checks.Visibility, name, "GET", url, expected, response.Status.ToString(), outcome, note);

        if (leaked.Count > 0)
        {
            return Result("不出現看不到的作品", Outcome.Failed, $"露出 {string.Join("、", leaked)}");
        }

        if (response.Status >= 500)
        {
            return Result("不出現看不到的作品", Outcome.Failed, "伺服器錯誤");
        }

        if (detailCode is null || detailCode == foldedCode)
        {
            return Result("不出現看不到的作品", Outcome.Passed);
        }

        // 看得到的人也確認一次：代碼真的會出現，前面的「沒有露出」才有意義
        return VisibilityTable.CanView(detailCode, profileId)
            ? Result($"看得到 {detailCode}", response.IsSuccess && response.Body.Contains(detailCode, StringComparison.Ordinal) ? Outcome.Passed : Outcome.Failed)
            : Result("404", response.Status == 404 ? Outcome.Passed : Outcome.Failed, "狀態碼不同，看得出作品存在");
    }

    /// <summary>
    /// 檢查 7：看不到的作品不能互動。作者可以在自己還沒發布的章節與私人房間評論，不檢查
    /// </summary>
    private void PlanInteractions()
    {
        foreach (var work in hiddenWorks)
        {
            (string Method, string Url, object? Body)[] requests = work.Kind switch
            {
                HiddenKind.Novel =>
                [
                    ("POST", "/api/v1/comments", new { from = "Novels", fromID = work.Id, content = InteractionText }),
                    ("PUT", $"/api/v1/follows/novels/{work.Id}", null),
                    ("PUT", $"/api/v1/novels/{work.Id}/like", null),
                ],
                HiddenKind.Episode => [("POST", "/api/v1/comments", new { from = "Episodes", fromID = work.Id, content = InteractionText })],
                HiddenKind.Article when work.Code.Contains("-ARTICLE-", StringComparison.Ordinal) =>
                [
                    ("POST", "/api/v1/comments", new { from = "Articles", fromID = work.Id, content = InteractionText }),
                    ("PUT", $"/api/v1/articles/{work.Id}/like", null),
                ],
                HiddenKind.Article => [("POST", "/api/v1/comments", new { from = "Articles", fromID = work.Id, content = InteractionText })],
                HiddenKind.Comment =>
                [
                    ("POST", "/api/v1/messages", new { commentId = work.Id, content = InteractionText }),
                    ("POST", $"/api/v1/comments/{work.Id}/agree", null),
                    ("POST", $"/api/v1/messages/{work.SubId}/agree", null),
                ],
                _ => [("POST", "/api/v1/votings/cast", new { votingId = work.Id, optionId = work.SubId, value = 0, isVirtual = true })],
            };

            foreach (var (method, url, body) in requests.Where(r => IsSelected(r.Url)))
            {
                // 作者已經按過讚，再送一次是收回，本來就可以；讀者是評論的人、已經投過票，所以用新會員
                // 私人房間的作者可以互動，不是成員的管理員只能看
                string[] identities = work.Code is "VIS-EP-SCHEDULED" or "VIS-NOVEL-PRIVATE" || url.EndsWith("/agree", StringComparison.Ordinal)
                    ? [Accounts.Newcomer, Accounts.Administrator]
                    : [Accounts.Newcomer, Accounts.Author, Accounts.Administrator];
                foreach (var profileId in identities)
                {
                    Plan(method, url, async token =>
                    {
                        var session = await sessions.GetAsync(profileId, token);
                        var response = await session.SendAsync(method, url, body, true, token);
                        var outcome = response.Status is 403 or 404 ? Outcome.Passed : response.IsSuccess ? Outcome.Failed : Outcome.Inconclusive;
                        return new ProbeResult(Checks.Interaction, session.Name, method, url, "403 或 404", response.Describe(), outcome, $"目標：{work.Code}");
                    });
                }
            }
        }
    }

    /// <summary>
    /// 檢查 8：被封鎖的會員。用不存在的 id，沒有擋住時也不會改到資料
    /// </summary>
    /// <param name="selectedApis">API</param>
    private void PlanBanned(List<ApiEndpoint> selectedApis)
    {
        foreach (var api in selectedApis.Where(a => a.IsUnsafeVerb && a.Verb != "HEAD"))
        {
            var url = FillRoute(api.Route, name => name == "contentType" ? "Novel" : MissingId);
            var isAllowed = VisibilityTable.BannedAllowed.Contains(api.Key);

            // 內容格式不對時會先回 400，看不出有沒有擋下會員，所以要送能通過驗證的內容
            var missing = new Target(MissingId, Accounts.Administrator, "不存在的資源", int.MaxValue, int.MaxValue);
            var body = RuleOf(api)?.Body?.Invoke(missing) ?? new { title = InteractionText, visibility = (int)ContentListVisibility.Private };
            Plan(api.Verb, url, async token =>
            {
                var session = await sessions.GetAsync(Accounts.Banned, token);
                var response = await session.SendAsync(api.Verb, url, body, true, token);
                var outcome = response.Status >= 500 ? Outcome.Failed
                    : response.Status == 403 != isAllowed ? Outcome.Passed
                    : response.Status == 400 ? Outcome.Inconclusive
                    : Outcome.Failed;
                return new ProbeResult(Checks.Banned, session.Name, api.Verb, url, isAllowed ? "不是 403" : "403", response.Describe(), outcome);
            });
        }
    }

    /// <summary>
    /// 查期望表
    /// </summary>
    /// <param name="api">endpoint</param>
    /// <returns>期望；沒有寫時為 null</returns>
    private static Expectation? RuleOf(ApiEndpoint api) => ExpectationTable.Rules.GetValueOrDefault(api.Key);

    /// <summary>
    /// 路由有沒有參數
    /// </summary>
    /// <param name="api">endpoint</param>
    /// <returns>有時為 true</returns>
    private static bool HasId(ApiEndpoint api) => api.Route.Contains('{');

    /// <summary>
    /// 是不是登入以外還需要 policy 或角色
    /// </summary>
    /// <param name="access">清單裡的 access</param>
    /// <returns>需要時為 true</returns>
    private static bool IsRestricted(string access) => access != AnonymousAccess && !LoginOnlyAccess.Contains(access);

    /// <summary>
    /// 會改資料的方法才送內容
    /// </summary>
    /// <param name="api">endpoint</param>
    /// <param name="body">內容</param>
    /// <returns>內容；讀取的方法為 null</returns>
    private static object? BodyFor(ApiEndpoint api, object body) => api.IsUnsafeVerb ? body : null;

    /// <summary>
    /// 把路由範本的參數換成實際的值；選用的參數（{token?}）省略
    /// </summary>
    /// <param name="route">路由範本</param>
    /// <param name="valueOf">依參數名稱（不含限制）取得值</param>
    /// <returns>網址</returns>
    private static string FillRoute(string route, Func<string, string> valueOf)
    {
        var url = new StringBuilder();
        var position = 0;
        while (route.IndexOf('{', position) is var open and >= 0)
        {
            var close = route.IndexOf('}', open);
            var parameter = route[(open + 1)..close];
            url.Append(route, position, open - position);
            if (!parameter.EndsWith('?'))
            {
                url.Append(Uri.EscapeDataString(valueOf(parameter.Split(':', 2)[0])));
            }

            position = close + 1;
        }

        return url.Append(route, position, route.Length - position).ToString();
    }

    /// <summary>
    /// 組出頁面網址：路由有的參數放進路徑，其他放進查詢字串
    /// </summary>
    /// <param name="route">路由範本</param>
    /// <param name="parameters">頁面的 id 參數</param>
    /// <param name="target">目標資源</param>
    /// <param name="extraQuery">額外的查詢字串</param>
    /// <returns>網址</returns>
    private static string BuildPageUrl(string route, List<PageParameter> parameters, Target target, string extraQuery)
    {
        // 兩個 id 的頁面：NovelId 是系列裡的小說，另一個是系列
        string ValueOf(string name) => parameters.Count > 1 && name.Equals("NovelId", StringComparison.OrdinalIgnoreCase)
            ? target.SubId.ToString()
            : target.Id;

        var inRoute = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var url = FillRoute(route, name =>
        {
            inRoute.Add(name);
            return ValueOf(name);
        });
        var query = parameters
            .Where(p => !inRoute.Contains(p.Name))
            .Select(p => $"{p.Name}={Uri.EscapeDataString(ValueOf(p.Name))}")
            .Append(extraQuery)
            .Where(q => q.Length > 0)
            .ToList();
        return query.Count == 0 ? url : $"{url}?{string.Join('&', query)}";
    }

    /// <summary>
    /// 排好還沒送出的一項檢查
    /// </summary>
    /// <param name="DeleteOrder">執行順序：0 是 DELETE 以外的方法，其他數字越小越早</param>
    /// <param name="RunAsync">送出請求並判斷結果</param>
    private sealed record PlannedProbe(int DeleteOrder, Func<CancellationToken, Task<ProbeResult>> RunAsync);
}
