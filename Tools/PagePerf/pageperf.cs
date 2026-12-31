#:project ../../DataAccess/DataAccess.csproj
#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:package HtmlAgilityPack@1.13.1
#:property TargetFramework=net10.0
#:property PublishAot=false

// 頁面查詢數量測：在本機啟動網站，逐頁送 GET，量出每個請求發了幾個 SQL 查詢、SQL 花多少時間、回應多大。
// 正式環境是單核心的 App Service B1，本機的回應時間不能代表正式環境，所以重點看查詢次數，不是總時間。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK 以上與 Node.js）：
//   dotnet run pageperf.cs                             量所有頁面，輸出 Markdown
//   dotnet run pageperf.cs -- --filter Novels          只量網址或路由包含指定文字的頁面（不分大小寫）
//   dotnet run pageperf.cs -- --budget 20              查詢數預算（預設 15），超過的列在摘要
//   dotnet run pageperf.cs -- --json                   改輸出 JSON（同樣的資料，可以當 baseline）
//   dotnet run pageperf.cs -- --save <路徑前綴>         另外把同一次結果存成 <前綴>.md 與 <前綴>.json
//   dotnet run pageperf.cs -- --baseline <json 檔>     和之前的 JSON 比較，在備註標出查詢數變多的頁面
//   dotnet run pageperf.cs -- --check                  有頁面超過預算、回應 5xx，或比 baseline 多 2 個以上查詢時，結束代碼 1
//   dotnet run pageperf.cs -- --help                   顯示說明
//
// 量測方式：
//   - 以子行程執行 node .claude/dev-server.mjs，用環境變數打開 EF Core 與 Hosting 的 log；結束時（含例外、Ctrl+C）會結束整個行程樹。
//   - 請求一次只送一個。EF 的 "Executed DbCommand" 落在 "Request starting" 與 "Request finished" 之間的才算這個請求的查詢。
//   - 每個網址送 3 次：第一次暖機（快取是空的，查詢數另外列在 JSON 的 coldQueries），取後兩次查詢數較少的那次；
//     再送 1 次帶 Accept-Encoding: br 的請求量壓縮後大小。請求帶 Cache-Control: no-cache，不會讀到 ResponseCaching 的快取。
//   - 帶 id 的頁面用資料最少與最多的兩筆各量一次；沒有 id 的會員頁面用測試帳號與「資料最多的會員」各量一次。
//     較多的那組多 3 個以上查詢時，標成「查詢數隨資料量成長（疑似 N+1）」。
//   - 同一個請求裡，同一句 SQL（參數不同也算同一句）執行 3 次以上時標「重複 SQL」，這是 N+1 的另一個跡象。
//
// 資料庫：和 .claude/dev-server.mjs 相同（INVOLVER_SQL_DATABASE → .claude/dev-database.local → 共用的 Involver），只能是本機。
// 工具自己的查詢都是唯讀；但登入與打開頁面時，網站會寫入每日任務、觀看與閱讀紀錄。所以：
//   - 建議用 Tools/DbSnapshot 還原出來的副本執行（INVOLVER_SQL_DATABASE=Involver_xxx）。
//   - 連共用的 Involver 時只登入 DevSeed 的測試帳號，不會登入其他會員，因此少了「資料最多的會員」那一組。
// 需要 DevSeed 的測試帳號（Tools/DevSeed，seed）。
// 結束代碼：0 完成；1 執行失敗，或 --check 發現問題；2 用法錯誤。

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

using DataAccess.Common;
using DataAccess.Data;

using HtmlAgilityPack;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

Console.OutputEncoding = Encoding.UTF8;

// ── 參數 ──────────────────────────────

var asJson = false;
var check = false;
var budget = 15;
string? filter = null;
string? baselinePath = null;
string? savePrefix = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help":
        case "-h":
            PrintUsage(Console.Out);
            return 0;
        case "--json":
            asJson = true;
            break;
        case "--check":
            check = true;
            break;
        case "--filter" when i + 1 < args.Length:
            filter = args[++i];
            break;
        case "--baseline" when i + 1 < args.Length:
            baselinePath = args[++i];
            break;
        case "--save" when i + 1 < args.Length:
            savePrefix = args[++i];
            break;
        case "--budget" when i + 1 < args.Length && int.TryParse(args[i + 1], out var value) && value > 0:
            budget = value;
            i++;
            break;
        default:
            Console.Error.WriteLine($"不認得的參數，或參數後面少了值：{args[i]}");
            PrintUsage(Console.Error);
            return 2;
    }
}

var root = FindRepoRoot();
if (root is null)
{
    Console.Error.WriteLine("找不到 Involver.sln，請在儲存庫內執行。");
    return 2;
}

PerfReport? baseline = null;
if (baselinePath is not null)
{
    try
    {
        baseline = JsonSerializer.Deserialize<PerfReport>(File.ReadAllText(baselinePath), PerfReport.JsonOptions);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
    {
        Console.Error.WriteLine($"讀不到 baseline「{baselinePath}」：{ex.Message}");
        return 2;
    }
}

if (savePrefix is not null)
{
    savePrefix = Path.GetFullPath(savePrefix);
    if (!Directory.Exists(Path.GetDirectoryName(savePrefix)))
    {
        Console.Error.WriteLine($"--save 的資料夾不存在：{Path.GetDirectoryName(savePrefix)}");
        return 2;
    }
}

// ── 資料庫（和 dev-server.mjs 相同的規則，並把同一個連線字串傳給它） ──────────────────────────────

const string SharedDatabase = "Involver";
var databaseFile = Path.Combine(root, ".claude", "dev-database.local");
var database = Environment.GetEnvironmentVariable("INVOLVER_SQL_DATABASE")?.Trim();
if (string.IsNullOrEmpty(database) && File.Exists(databaseFile))
{
    database = File.ReadLines(databaseFile).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
}

database = string.IsNullOrEmpty(database) ? SharedDatabase : database;
var connectionString = new SqlConnectionStringBuilder
{
    DataSource = Environment.GetEnvironmentVariable("INVOLVER_SQL_SERVER")?.Trim() is { Length: > 0 } name ? name : @".\SQLEXPRESS",
    InitialCatalog = database,
    IntegratedSecurity = true,
    MultipleActiveResultSets = true,
    TrustServerCertificate = true,
};
var server = connectionString.DataSource.ToLowerInvariant();
var isLocal = server.StartsWith('.') || server.StartsWith("(local") || server.StartsWith("localhost") || server.StartsWith("127.0.0.1")
    || server.StartsWith(Environment.MachineName.ToLowerInvariant());
if (!isLocal)
{
    Console.Error.WriteLine($"只能連本機資料庫，目前的主機是「{server}」。");
    return 1;
}

var isShared = database.Equals(SharedDatabase, StringComparison.OrdinalIgnoreCase);

// ── 量測 ──────────────────────────────

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // 不讓行程立刻結束，取消後由 finally 結束 dev server
    e.Cancel = true;
    cancellation.Cancel();
};

try
{
    var token = cancellation.Token;
    Log($"資料庫：{database}{(isShared ? "（共用；只登入 DevSeed 的測試帳號）" : "（副本）")}");

    var pages = await PageCatalog.LoadAsync(root, token);
    var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString.ConnectionString).Options;
    await using var context = new ApplicationDbContext(options);
    var pending = (await context.Database.GetPendingMigrationsAsync(token)).ToList();
    if (pending.Count > 0)
    {
        // 少了欄位的頁面會回 500，量出來的查詢數沒有意義
        throw new InvalidOperationException($"資料庫 {database} 還有沒套用的 migration：{string.Join("、", pending)}。請先執行 dotnet ef database update（見 run-involver skill）。");
    }

    var planner = new TargetPlanner(context, canImpersonate: !isShared);
    var plan = await planner.BuildAsync(pages, filter, token);
    Log($"頁面 {pages.Count} 個，要量的請求 {plan.Targets.Count} 組，略過 {plan.Skipped.Count} 項");
    if (plan.Targets.Count == 0)
    {
        Console.Error.WriteLine("沒有符合條件的頁面。");
        return 1;
    }

    PerfReport report;
    await using (var devServer = new DevServer(root, connectionString.ConnectionString))
    {
        await devServer.StartAsync(token);
        var runner = new Runner(devServer);
        var results = await runner.RunAsync(plan.Targets, token);
        report = PerfReport.Create(database, budget, results, plan.Skipped, runner.OutsideQueries, baseline);
    }

    var json = JsonSerializer.Serialize(report, PerfReport.JsonOptions);
    var markdown = report.ToMarkdown();
    if (savePrefix is not null)
    {
        await File.WriteAllTextAsync(savePrefix + ".json", json, token);
        await File.WriteAllTextAsync(savePrefix + ".md", markdown, token);
        Log($"已存檔：{savePrefix}.md、{savePrefix}.json");
    }

    Console.WriteLine(asJson ? json : markdown);
    if (check && report.HasProblems)
    {
        Console.Error.WriteLine("檢查未通過：有頁面超過預算、回應 5xx，或查詢數比 baseline 多 2 個以上。");
        return 1;
    }

    return 0;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("已中斷。");
    return 1;
}
catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or SqlException or IOException or TimeoutException or OperationCanceledException)
{
    Console.Error.WriteLine($"執行失敗：{ex.Message}");
    return 1;
}

static void PrintUsage(TextWriter writer) =>
    writer.WriteLine("用法：dotnet run pageperf.cs -- [--filter <文字>] [--budget <N>] [--json] [--save <路徑前綴>] [--baseline <json 檔>] [--check]");

static void Log(string message) => Console.Error.WriteLine($"[pageperf] {message}");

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

// ── 頁面清單 ──────────────────────────────

/// <summary>
/// 一個 Razor Page
/// </summary>
/// <param name="Route">路由，例如 /Novels/Details/{id}</param>
/// <param name="Access">需要的身分：anonymous、authenticated、policy</param>
/// <param name="IdParameters">GET 需要的資源參數名稱（OnGet 的參數或 SupportsGet 屬性），沒有時是空的</param>
sealed record PageInfo(string Route, string Access, IReadOnlyList<string> IdParameters)
{
    /// <summary>
    /// 去掉路由參數的路徑，例如 /Novels/Details
    /// </summary>
    public string Path => Route.IndexOf("/{", StringComparison.Ordinal) is var index and >= 0 ? Route[..index] : Route;
}

/// <summary>
/// 從 Tools/PageInventory 取得頁面，並用 Roslyn 讀出每一頁 GET 的資源參數
/// </summary>
static class PageCatalog
{
    /// <summary>
    /// 代表資源的參數名稱；分頁、排序、搜尋等參數不帶也能打開頁面，不在這裡
    /// </summary>
    private static readonly HashSet<string> ResourceParameters = new(StringComparer.OrdinalIgnoreCase) { "id", "token", "episodeId", "novelId", "userId" };

    /// <summary>
    /// 載入所有頁面
    /// </summary>
    /// <param name="root">儲存庫根目錄</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面清單，依路由排序</returns>
    public static async Task<IReadOnlyList<PageInfo>> LoadAsync(string root, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.Combine(root, "Tools", "PageInventory"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in new[] { "run", "pages.cs", "--", "--json" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("無法執行 Tools/PageInventory。");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Tools/PageInventory 失敗：{await error}");
            }

            using var document = JsonDocument.Parse(await output);
            var pages = new List<PageInfo>();
            foreach (var element in document.RootElement.EnumerateArray())
            {
                var file = Path.Combine(root, element.GetProperty("file").GetString()!);
                pages.Add(new PageInfo(
                    element.GetProperty("route").GetString()!,
                    element.GetProperty("access").GetString()!,
                    await ReadIdParametersAsync(file + ".cs", cancellationToken)));
            }

            return pages;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>
    /// 讀出 PageModel 的 OnGet／OnGetAsync 參數與 [BindProperty(SupportsGet = true)] 屬性中，代表資源的名稱
    /// </summary>
    /// <param name="path">.cshtml.cs 的路徑</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>參數名稱；沒有 PageModel 檔案或不需要資源時是空的</returns>
    private static async Task<IReadOnlyList<string>> ReadIdParametersAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var tree = CSharpSyntaxTree.ParseText(await File.ReadAllTextAsync(path, cancellationToken), cancellationToken: cancellationToken);
        var syntaxRoot = await tree.GetRootAsync(cancellationToken);
        var parameters = syntaxRoot.DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "OnGet" or "OnGetAsync")
            .SelectMany(m => m.ParameterList.Parameters)
            .Select(p => p.Identifier.ValueText);
        // 後台「重要事件」的 UserId 這類字串屬性是篩選條件，只收數字型別的 id 與名稱就是 Id 的屬性
        var properties = syntaxRoot.DescendantNodes()
            .OfType<PropertyDeclarationSyntax>()
            .Where(p => p.AttributeLists
                .SelectMany(l => l.Attributes)
                .Any(a => a.Name.ToString() == "BindProperty"
                    && a.ArgumentList?.Arguments.Any(x => x.NameEquals?.Name.Identifier.ValueText == "SupportsGet"
                        && x.Expression.IsKind(SyntaxKind.TrueLiteralExpression)) == true))
            .Where(p => p.Identifier.ValueText == "Id" || p.Type.ToString() == "int")
            .Select(p => p.Identifier.ValueText);
        return parameters.Concat(properties)
            .Where(ResourceParameters.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

// ── 要量的請求 ──────────────────────────────

/// <summary>
/// 登入身分
/// </summary>
/// <param name="Label">報表上顯示的名稱</param>
/// <param name="UserId">使用者 ID；匿名是 null</param>
sealed record Identity(string Label, string? UserId);

/// <summary>
/// 一個要量的請求
/// </summary>
/// <param name="Page">頁面路由或 API 路徑（不含實際的 id），和身分、資料組一起當作跨次比較的鍵</param>
/// <param name="Identity">登入身分</param>
/// <param name="Url">相對網址</param>
/// <param name="DataSet">資料組：最少、最多，或單一（沒有兩組可以比較）</param>
/// <param name="Size">資料量；不適用時是 null</param>
/// <param name="Unit">資料量的單位，例如「章節」</param>
/// <param name="Group">同一個 Group 的「最少」與「最多」互相比較</param>
sealed record Target(string Page, Identity Identity, string Url, string DataSet, int? Size, string? Unit, string Group);

/// <summary>
/// 略過的頁面
/// </summary>
/// <param name="Page">頁面路由</param>
/// <param name="Reason">原因</param>
sealed record SkippedPage(string Page, string Reason);

/// <summary>
/// 量測計畫
/// </summary>
/// <param name="Targets">要量的請求</param>
/// <param name="Skipped">略過的頁面</param>
sealed record Plan(IReadOnlyList<Target> Targets, IReadOnlyList<SkippedPage> Skipped);

/// <summary>
/// 一筆可以用來打開頁面的資源（查詢投影用，所以是可寫的屬性）
/// </summary>
sealed class Candidate
{
    /// <summary>
    /// 資源的 ID
    /// </summary>
    public string Id { get; set; } = "";

    /// <summary>
    /// 擁有者的使用者 ID；沒有擁有者時是 null
    /// </summary>
    public string? OwnerId { get; set; }

    /// <summary>
    /// 第二個 ID（例如系列裡的小說）；不需要時是 null
    /// </summary>
    public string? SecondId { get; set; }

    /// <summary>
    /// 資料量，用來挑最少與最多的一筆
    /// </summary>
    public int Size { get; set; }
}

/// <summary>
/// 頁面的資源參數對應到哪一種資源
/// </summary>
/// <param name="Unit">資料量的單位</param>
/// <param name="Query">候選的資源</param>
/// <param name="As">用什麼身分打開</param>
/// <param name="AllowEmpty">「最少」可不可以是 0（例如沒有留言的章節）；false 時有非空的就不用空的，兩組資料才會走同樣的程式路徑</param>
sealed record ResourceRule(string Unit, IQueryable<Candidate> Query, Viewer As = Viewer.Default, bool AllowEmpty = false);

/// <summary>
/// 打開帶 id 的頁面時使用的身分
/// </summary>
enum Viewer
{
    /// <summary>
    /// 依頁面的權限：匿名頁面用匿名與讀者，需登入的用讀者，/Admin 用總管理員
    /// </summary>
    Default,

    /// <summary>
    /// 資源的擁有者（編輯、刪除、創作者中心）
    /// </summary>
    Owner,

    /// <summary>
    /// 會員本人（只有自己看得到的個人頁面）；連共用的資料庫時只用讀者
    /// </summary>
    Self,

    /// <summary>
    /// 總管理員（公告、意見回饋的編輯與刪除）
    /// </summary>
    Administrator,
}

/// <summary>
/// 決定每個頁面用哪些身分與資料量測。只查詢資料庫，不寫入
/// </summary>
/// <param name="context">資料庫</param>
/// <param name="canImpersonate">可不可以登入測試帳號以外的會員（只有資料庫副本可以）</param>
sealed class TargetPlanner(ApplicationDbContext context, bool canImpersonate)
{
    private const string Smallest = "最少";
    private const string Largest = "最多";
    private const string Single = "單一";
    private static readonly Identity Anonymous = new("匿名", null);
    private static readonly Identity Reader = new("讀者", "00000000-de00-0000-0000-000000000001");
    private static readonly Identity Author = new("作者", "00000000-de00-0000-0000-000000000002");
    private static readonly Identity Administrator = new("總管理員", "00000000-de00-0000-0000-000000000005");

    /// <summary>
    /// 不能或不應該直接打開的頁面
    /// </summary>
    private static readonly Dictionary<string, string> Unreachable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/Identity/Account/ConfirmEmail"] = "需要驗證信裡的連結（userId 與 code），而且 GET 會寫入資料",
        ["/Identity/Account/ConfirmEmailChange"] = "需要驗證信裡的連結（userId 與 code），而且 GET 會寫入資料",
        ["/Identity/Account/ResetPassword"] = "需要重設密碼信裡的 code",
        ["/Identity/Account/ExternalLogin"] = "GET 只會導回登入頁",
        ["/Identity/Account/LoginWith2fa"] = "要先通過密碼登入、進入兩步驟驗證才打得開",
        ["/Identity/Account/LoginWithRecoveryCode"] = "要先通過密碼登入、進入兩步驟驗證才打得開",
        ["/Identity/Account/Manage/Disable2fa"] = "測試帳號沒有啟用兩步驟驗證，GET 會丟例外",
        ["/Identity/Account/Manage/GenerateRecoveryCodes"] = "測試帳號沒有啟用兩步驟驗證，GET 會丟例外",
        ["/Identity/Account/Manage/ShowRecoveryCodes"] = "只有剛產生備用碼時才有內容",
        ["/Identity/Account/Manage/EnableAuthenticator"] = "GET 會替帳號建立兩步驟驗證的金鑰（寫入帳號設定）",
        ["/Identity/Account/Manage/DownloadPersonalData"] = "只有 POST",
    };

    /// <summary>
    /// 匿名也能看，但登入後內容依會員資料產生的頁面：多量一次資料最多的會員
    /// </summary>
    private static readonly HashSet<string> PersonalizedPages = new(StringComparer.OrdinalIgnoreCase)
    {
        "/",
        "/Feed/Notifications",
        "/Feed/TrendingCreations",
        "/Novels",
        "/Articles",
    };

    private readonly List<Target> _targets = [];
    private readonly List<SkippedPage> _skipped = [];

    /// <summary>
    /// 建立量測計畫
    /// </summary>
    /// <param name="pages">所有頁面</param>
    /// <param name="filter">只留網址或路由包含這段文字的；null 表示全部</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>量測計畫</returns>
    public async Task<Plan> BuildAsync(IReadOnlyList<PageInfo> pages, string? filter, CancellationToken cancellationToken)
    {
        string[] required = [Reader.UserId!, Author.UserId!, Administrator.UserId!];
        var existing = await context.Users
            .Where(u => required.Contains(u.Id))
            .AsNoTracking()
            .CountAsync(cancellationToken);
        if (existing != required.Length)
        {
            throw new InvalidOperationException("找不到 DevSeed 的測試帳號，請先在 Tools/DevSeed 執行 dotnet run devseed.cs -- seed。");
        }

        // 資料最多的會員與創作者；只有副本可以登入他們
        var readerSize = await MemberSizes().SingleAsync(c => c.Id == Reader.UserId, cancellationToken);
        var authorSize = await CreatorSizes().SingleAsync(c => c.Id == Author.UserId, cancellationToken);
        var heavyReader = canImpersonate ? await MemberSizes().OrderByDescending(c => c.Size).ThenBy(c => c.Id).FirstAsync(cancellationToken) : null;
        var heavyAuthor = canImpersonate ? await CreatorSizes().OrderByDescending(c => c.Size).ThenBy(c => c.Id).FirstAsync(cancellationToken) : null;

        foreach (var page in pages)
        {
            if (Unreachable.TryGetValue(page.Path, out var reason))
            {
                _skipped.Add(new SkippedPage(page.Route, reason));
            }
            else if (page.IdParameters.Count > 0)
            {
                await AddResourcePageAsync(page, cancellationToken);
            }
            else if (page.Route.Contains('{'))
            {
                _skipped.Add(new SkippedPage(page.Route, "路由需要參數，但 PageModel 沒有對應的參數"));
            }
            else if (page.Path.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase))
            {
                AddSingle(page.Route, Administrator, page.Path);
            }
            else if (page.Path.StartsWith("/Creator", StringComparison.OrdinalIgnoreCase))
            {
                AddMemberPair(page, "小說＋章節＋文章", Author, authorSize, heavyAuthor);
            }
            else if (page.Access != "anonymous")
            {
                // 公告只有管理者可以建立
                if (page.Path == "/Announcements/Create")
                {
                    AddSingle(page.Route, Administrator, page.Path);
                }
                else
                {
                    AddMemberPair(page, "會員資料", Reader, readerSize, heavyReader);
                }
            }
            else
            {
                AddSingle(page.Route, Anonymous, page.Path);
                if (PersonalizedPages.Contains(page.Path))
                {
                    AddMemberPair(page, "會員資料", Reader, readerSize, heavyReader);
                }
                else
                {
                    AddSingle(page.Route, Reader, page.Path);
                }
            }
        }

        await AddApisAsync(cancellationToken);
        return new Plan(
            _targets.Where(t => Matches(t.Url) || Matches(t.Page)).ToList(),
            _skipped.Where(s => Matches(s.Page)).ToList());

        bool Matches(string text) => filter is null || text.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 每個會員的資料量：追蹤＋閱讀紀錄＋通知＋投票＋觀看過的小說
    /// </summary>
    /// <returns>候選的會員</returns>
    private IQueryable<Candidate> MemberSizes() => context.Profiles
        .Where(p => !p.Banned && context.Users.Any(u => u.Id == p.ProfileID))
        .AsNoTracking()
        .Select(p => new Candidate
        {
            Id = p.ProfileID,
            OwnerId = p.ProfileID,
            Size = context.Follows.Count(f => f.FollowerID == p.ProfileID)
                + context.EpisodeReads.Count(r => r.ProfileId == p.ProfileID)
                + context.Notifications.Count(n => n.ProfileID == p.ProfileID)
                + context.Novels.Count(n => n.NovelViewers!.Any(v => v.ProfileID == p.ProfileID)),
        });

    /// <summary>
    /// 每個創作者的作品量：小說＋章節＋文章
    /// </summary>
    /// <returns>候選的創作者</returns>
    private IQueryable<Candidate> CreatorSizes() => context.Profiles
        .Where(p => !p.Banned && context.Users.Any(u => u.Id == p.ProfileID))
        .AsNoTracking()
        .Select(p => new Candidate
        {
            Id = p.ProfileID,
            OwnerId = p.ProfileID,
            Size = context.Novels.Count(n => n.ProfileID == p.ProfileID)
                + context.Episodes.Count(e => e.Novel!.ProfileID == p.ProfileID)
                + context.Articles.Count(a => a.ProfileID == p.ProfileID),
        });

    /// <summary>
    /// 以頁面路徑與參數對應到資源種類
    /// </summary>
    /// <param name="page">頁面</param>
    /// <returns>規則；沒有對應時是 null</returns>
    private ResourceRule? FindRule(PageInfo page)
    {
        var path = page.Path;
        var novels = context.Novels.Where(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public).AsNoTracking();
        var episodes = context.Episodes.Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= DateTime.UtcNow) && !e.Novel!.IsDeleted && !e.Novel.Block && e.Novel.Visibility == NovelVisibility.Public).AsNoTracking();
        var series = context.Series.Where(s => !s.IsDeleted).AsNoTracking();
        var novelsByEpisodes = novels
            .Select(n => new Candidate { Id = n.NovelID.ToString(), OwnerId = n.ProfileID, Size = n.Episodes!.Count(e => !e.IsDeleted) });
        var episodesByComments = episodes
            .Select(e => new Candidate { Id = e.EpisodeID.ToString(), OwnerId = e.Novel!.ProfileID, Size = e.Comments!.Count });
        var seriesByWorks = series
            .Select(s => new Candidate { Id = s.SeriesId.ToString(), OwnerId = s.ProfileId, Size = s.Novels!.Count + s.Articles!.Count });
        var novelsByInvolvings = novels
            .Select(n => new Candidate { Id = n.NovelID.ToString(), OwnerId = n.ProfileID, Size = n.Involvers!.Count });
        var articlesByInvolvings = context.Articles
            .Where(a => !a.IsDeleted && !a.Block && a.Type == ArticleType.General)
            .AsNoTracking()
            .Select(a => new Candidate { Id = a.ArticleID.ToString(), OwnerId = a.ProfileID, Size = a.Involvers!.Count });

        var recruitments = context.CharacterRecruitments
            .Where(r => !r.Novel!.IsDeleted && !r.Novel.Block && r.Novel.Visibility == NovelVisibility.Public)
            .AsNoTracking()
            .Select(r => new Candidate { Id = r.NovelId.ToString(), OwnerId = r.Novel!.ProfileID, Size = r.Submissions!.Count });

        return path switch
        {
            "/Admin/Achievements/Details" or "/Admin/Achievements/Edit" => new("取得者", context.Achievements
                .AsNoTracking()
                .Select(a => new Candidate { Id = a.AchievementID.ToString(), Size = a.ProfileAchievements!.Count })),
            "/Admin/Payments/Details" => new("付款", context.Payments
                .AsNoTracking()
                .Select(p => new Candidate { Id = p.PaymentID.ToString(), Size = 1 })),
            "/Admin/Users/Details" => new("會員資料", MemberSizes()),
            "/Announcements/Details" => new("留言", Articles(ArticleType.Announcement), AllowEmpty: true),
            "/Announcements/Edit" or "/Announcements/Delete" => new("留言", Articles(ArticleType.Announcement), Viewer.Administrator),
            "/Feedbacks/Details" => new("留言", Articles(ArticleType.Feedback), AllowEmpty: true),
            // 意見回饋只有作者本人可以編輯
            "/Feedbacks/Edit" => new("留言", Articles(ArticleType.Feedback), Viewer.Owner),
            "/Feedbacks/Delete" => new("留言", Articles(ArticleType.Feedback), Viewer.Administrator),
            "/Articles/Details" => new("留言", Articles(ArticleType.General), AllowEmpty: true),
            "/Articles/Edit" or "/Articles/Delete" => new("留言", Articles(ArticleType.General), Viewer.Owner),
            "/Novels/Details" => new("章節", novelsByEpisodes),
            "/Novels/Edit" or "/Novels/Delete" or "/Episodes/Create" or "/Creator/Work" or "/Creator/NovelMembers" => new("章節", novelsByEpisodes, Viewer.Owner),
            "/Novels/Recruitment" => new("投稿", recruitments),
            "/Creator/Recruitment" => new("投稿", recruitments, Viewer.Owner),
            "/Episodes/Details" => new("留言", episodesByComments, AllowEmpty: true),
            "/Episodes/Edit" or "/Episodes/Delete" => new("留言", episodesByComments, Viewer.Owner),
            // 只有系列的主線章節可以引用支線結果
            "/Creator/Citations" => new("引用", episodes
                .Where(e => e.Novel!.SeriesId != null && e.Novel.SeriesRole == NovelSeriesRole.MainLine)
                .Select(e => new Candidate
                {
                    Id = e.EpisodeID.ToString(),
                    OwnerId = e.Novel!.ProfileID,
                    Size = context.EpisodeCitations.Count(c => c.EpisodeId == e.EpisodeID),
                }), Viewer.Owner),
            "/Follows/Followers" => new("追蹤者", novels
                .Select(n => new Candidate { Id = n.NovelID.ToString(), Size = n.Follows!.Count })),
            "/Involvings/Involvers" or "/Involvings/InvolveNovel" => new("贊助", novelsByInvolvings),
            "/Involvings/ArticleInvolvers" or "/Involvings/InvolveArticle" => new("贊助", articlesByInvolvings),
            "/Involvings/InvolveCreator" => new("贊助", Profiles(p => context.Involvings.Count(i => i.ProfileID == p))),
            // 用擁有者打開：私人的清單也能量
            "/Lists" => new("作品", context.ContentLists
                .Where(l => !l.IsDeleted)
                .AsNoTracking()
                .Select(l => new Candidate { Id = l.ContentListId.ToString(), OwnerId = l.ProfileId, Size = l.Items!.Count }), Viewer.Owner),
            "/Preview" => new("預覽", context.Previews
                .Where(p => p.RevokedAt == null)
                .AsNoTracking()
                .Select(p => new Candidate { Id = p.Token, Size = 1 })),
            "/Series" => new("作品", seriesByWorks),
            "/Creator/SeriesEdit" or "/Creator/SeriesReaders" or "/Creator/SeriesCharacterCard" => new("作品", seriesByWorks, Viewer.Owner),
            "/Creator/SeriesNovel" => new("作品", series
                .Where(s => s.Novels!.Any())
                .Select(s => new Candidate
                {
                    Id = s.SeriesId.ToString(),
                    OwnerId = s.ProfileId,
                    SecondId = s.Novels!.OrderBy(n => n.NovelID).Select(n => n.NovelID.ToString()).First(),
                    Size = s.Novels!.Count,
                }), Viewer.Owner),
            "/Identity/Profile" => new("小說＋章節＋文章", CreatorSizes()),
            "/Identity/Profile/Achievements" => new("成就", Profiles(p => context.Achievements.Count(a => a.ProfileAchievements!.Any(x => x.ProfileID == p)))),
            "/Identity/Profile/Agrees" => new("按讚", Profiles(p => context.Agrees.Count(a => a.ProfileID == p))),
            "/Identity/Profile/Articles" => new("文章", Profiles(p => context.Articles.Count(a => a.ProfileID == p))),
            "/Identity/Profile/ContentLists" => new("清單", Profiles(p => context.ContentLists.Count(l => l.ProfileId == p))),
            "/Identity/Profile/Creations" => new("小說", Profiles(p => context.Novels.Count(n => n.ProfileID == p))),
            "/Identity/Profile/Follow" => new("追蹤的小說", Profiles(p => context.Follows.Count(f => f.FollowerID == p && f.NovelID != null))),
            "/Identity/Profile/FollowArticles" => new("追蹤的作者", Profiles(p => context.Follows.Count(f => f.FollowerID == p && f.ProfileID != null))),
            "/Identity/Profile/FollowCreators" => new("追蹤的作者", Profiles(p => context.Follows.Count(f => f.FollowerID == p && f.ProfileID != null))),
            "/Identity/Profile/Followers" => new("追蹤者", Profiles(p => context.Follows.Count(f => f.ProfileID == p))),
            "/Identity/Profile/Interaction" => new("留言", Profiles(p => context.Comments.Count(c => c.ProfileID == p))),
            "/Identity/Profile/Involvers" => new("贊助", Profiles(p => context.Involvings.Count(i => i.ProfileID == p))),
            "/Identity/Profile/Involving" => new("贊助", Profiles(p => context.Involvings.Count(i => i.InvolverID == p))),
            "/Identity/Profile/Messages" => new("回覆", Profiles(p => context.Messages.Count(m => m.ProfileID == p))),
            "/Identity/Profile/Missions" => new("會員資料", MemberSizes()),
            "/Identity/Profile/Bookshelf" => new("閱讀紀錄", Profiles(p => context.EpisodeReads.Count(r => r.ProfileId == p)), Viewer.Self),
            "/Identity/Profile/Participation" => new("投票", Profiles(p => context.Votes.Count(v => v.OwnerID == p)), Viewer.Self),
            "/Identity/Profile/Notifications" => new("通知", Profiles(p => context.Notifications.Count(n => n.ProfileID == p)), Viewer.Self),
            "/Identity/Profile/Vieweds" => new("看過的小說", Profiles(p => context.Novels.Count(n => n.NovelViewers!.Any(v => v.ProfileID == p))), Viewer.Self),
            "/Identity/Profile/ViewedArticles" => new("看過的文章", Profiles(p => context.Articles.Count(a => a.ArticleViewers!.Any(v => v.ProfileID == p))), Viewer.Self),
            "/Involvings/BecomeProfessional" => new("小說＋章節＋文章", CreatorSizes(), Viewer.Self),
            _ => null,
        };

        IQueryable<Candidate> Articles(ArticleType type) => context.Articles
            .Where(a => !a.IsDeleted && !a.Block && a.Type == type)
            .AsNoTracking()
            .Select(a => new Candidate { Id = a.ArticleID.ToString(), OwnerId = a.ProfileID, Size = a.Comments!.Count });

        // 每個會員在某個頁面上會看到幾筆資料
        IQueryable<Candidate> Profiles(System.Linq.Expressions.Expression<Func<string, int>> count)
        {
            var profile = System.Linq.Expressions.Expression.Parameter(typeof(DataAccess.Models.Profile), "p");
            var id = System.Linq.Expressions.Expression.Property(profile, nameof(DataAccess.Models.Profile.ProfileID));
            var body = new ReplaceParameterVisitor(count.Parameters[0], id).Visit(count.Body);
            var selector = System.Linq.Expressions.Expression.Lambda<Func<DataAccess.Models.Profile, Candidate>>(
                System.Linq.Expressions.Expression.MemberInit(
                    System.Linq.Expressions.Expression.New(typeof(Candidate)),
                    System.Linq.Expressions.Expression.Bind(typeof(Candidate).GetProperty(nameof(Candidate.Id))!, id),
                    System.Linq.Expressions.Expression.Bind(typeof(Candidate).GetProperty(nameof(Candidate.OwnerId))!, id),
                    System.Linq.Expressions.Expression.Bind(typeof(Candidate).GetProperty(nameof(Candidate.Size))!, body)),
                profile);
            return context.Profiles
                .Where(p => !p.Banned && context.Users.Any(u => u.Id == p.ProfileID))
                .AsNoTracking()
                .Select(selector);
        }
    }

    /// <summary>
    /// 加入帶 id 的頁面：資料最少與最多各一組
    /// </summary>
    /// <param name="page">頁面</param>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task AddResourcePageAsync(PageInfo page, CancellationToken cancellationToken)
    {
        if (FindRule(page) is not { } rule)
        {
            _skipped.Add(new SkippedPage(page.Route, $"沒有「{string.Join("、", page.IdParameters)}」對應到哪種資源的規則，請在 TargetPlanner.FindRule 補上"));
            return;
        }

        var query = rule.Query;
        if (rule.As is Viewer.Owner or Viewer.Self)
        {
            var devUser = rule.As == Viewer.Owner ? Author.UserId : Reader.UserId;
            query = canImpersonate
                ? query.Where(c => context.Users.Any(u => u.Id == c.OwnerId) && context.Profiles.Any(p => p.ProfileID == c.OwnerId && !p.Banned))
                : query.Where(c => c.OwnerId == devUser);
        }

        var pair = await PickAsync(query, rule.AllowEmpty, cancellationToken);
        if (pair.Count == 0)
        {
            _skipped.Add(new SkippedPage(page.Route, $"資料庫沒有可用的資料（{rule.Unit}{(rule.As is Viewer.Owner or Viewer.Self && !canImpersonate ? "，只找測試帳號的" : "")}）"));
            return;
        }

        foreach (var (candidate, dataSet) in pair)
        {
            var url = page.Path;
            var values = page.IdParameters.ToDictionary(p => p, _ => candidate.Id, StringComparer.OrdinalIgnoreCase);
            if (candidate.SecondId is not null && values.ContainsKey("novelId"))
            {
                values["novelId"] = candidate.SecondId;
            }

            if (page.Route.Contains('{') && values.Remove("id", out var routeId) | values.Remove("token", out var token))
            {
                url += "/" + Uri.EscapeDataString(routeId ?? token!);
            }

            if (values.Count > 0)
            {
                url += "?" + string.Join("&", values.Select(v => $"{v.Key}={Uri.EscapeDataString(v.Value)}"));
            }

            Identity[] identities = rule.As switch
            {
                Viewer.Owner => [new Identity(candidate.OwnerId == Author.UserId ? "作者" : "作者（擁有者）", candidate.OwnerId)],
                Viewer.Self => [new Identity(candidate.OwnerId == Reader.UserId ? "讀者" : "會員本人", candidate.OwnerId)],
                Viewer.Administrator => [Administrator],
                _ when page.Path.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase) => [Administrator],
                _ when page.Access == "anonymous" => [Anonymous, Reader],
                _ => [Reader],
            };
            foreach (var identity in identities)
            {
                var group = rule.As is Viewer.Owner or Viewer.Self ? "擁有者" : identity.Label;
                _targets.Add(new Target(page.Route, identity, url, dataSet, candidate.Size, rule.Unit, $"{page.Route}|{group}"));
            }
        }
    }

    /// <summary>
    /// 挑出資料最少與最多的一筆；兩筆資料量相同時只留一筆
    /// </summary>
    /// <param name="query">候選</param>
    /// <param name="allowEmpty">最少的一筆可不可以是 0</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>零、一或兩筆，附資料組名稱</returns>
    private static async Task<IReadOnlyList<(Candidate Candidate, string DataSet)>> PickAsync(IQueryable<Candidate> query, bool allowEmpty, CancellationToken cancellationToken)
    {
        if (!allowEmpty && await query.AnyAsync(c => c.Size > 0, cancellationToken))
        {
            query = query.Where(c => c.Size > 0);
        }

        var small = await query
            .OrderBy(c => c.Size)
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (small is null)
        {
            return [];
        }

        var large = await query
            .OrderByDescending(c => c.Size)
            .ThenBy(c => c.Id)
            .FirstAsync(cancellationToken);
        return large.Size == small.Size ? [(large, Single)] : [(small, Smallest), (large, Largest)];
    }

    /// <summary>
    /// 加入主要的 GET API
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    private async Task AddApisAsync(CancellationToken cancellationToken)
    {
        var novels = context.Novels.Where(n => !n.IsDeleted && !n.Block && n.Visibility == NovelVisibility.Public).AsNoTracking();
        var articles = context.Articles.Where(a => !a.IsDeleted && !a.Block).AsNoTracking();
        var episodes = context.Episodes.Where(e => !e.IsDeleted && (e.PublishAt == null || e.PublishAt <= DateTime.UtcNow) && !e.Novel!.IsDeleted && !e.Novel.Block && e.Novel.Visibility == NovelVisibility.Public).AsNoTracking();
        var episodesByComments = episodes.Select(e => new Candidate { Id = e.EpisodeID.ToString(), Size = e.Comments!.Count });
        (string Page, string Unit, IQueryable<Candidate> Query)[] apis =
        [
            ("/api/v1/comments?from=Episodes&fromID={id}", "留言", episodesByComments),
            ("/api/v1/comments?from=Novels&fromID={id}", "留言", novels.Select(n => new Candidate { Id = n.NovelID.ToString(), Size = n.Comments!.Count })),
            ("/api/v1/comments?from=Articles&fromID={id}", "留言", articles.Select(a => new Candidate { Id = a.ArticleID.ToString(), Size = a.Comments!.Count })),
            ("/api/v1/votings/ByEpisode/{id}", "投票", episodes.Select(e => new Candidate { Id = e.EpisodeID.ToString(), Size = e.Votings!.Count })),
            ("/api/v1/episodes/{id}/ankas", "安價回覆", episodes.Select(e => new Candidate
            {
                Id = e.EpisodeID.ToString(),
                Size = context.Messages.Count(m => m.IsAnka && m.Comment!.EpisodeID == e.EpisodeID),
            })),
            ("/Novels/Details/{id}?handler=Episodes&novelId={id}&pageIndex=1", "章節", novels
                .Select(n => new Candidate { Id = n.NovelID.ToString(), Size = n.Episodes!.Count(e => !e.IsDeleted) })),
        ];
        foreach (var (page, unit, query) in apis)
        {
            foreach (var (candidate, dataSet) in await PickAsync(query, allowEmpty: unit == "留言", cancellationToken))
            {
                foreach (var identity in new[] { Anonymous, Reader })
                {
                    _targets.Add(new Target(page, identity, page.Replace("{id}", candidate.Id), dataSet, candidate.Size, unit, $"{page}|{identity.Label}"));
                }
            }
        }

        AddSingle("/api/v1/tags?type=novel", Reader, "/api/v1/tags?type=novel");
    }

    /// <summary>
    /// 加入沒有兩組資料可以比較的請求
    /// </summary>
    /// <param name="page">頁面</param>
    /// <param name="identity">身分</param>
    /// <param name="url">網址</param>
    private void AddSingle(string page, Identity identity, string url) =>
        _targets.Add(new Target(page, identity, url, Single, null, null, $"{page}|{identity.Label}"));

    /// <summary>
    /// 加入內容依會員資料產生的頁面：測試帳號與資料最多的會員各一次
    /// </summary>
    /// <param name="page">頁面</param>
    /// <param name="unit">資料量的單位</param>
    /// <param name="identity">測試帳號</param>
    /// <param name="own">測試帳號的資料量</param>
    /// <param name="heavy">資料最多的會員；不能登入其他會員時是 null</param>
    private void AddMemberPair(PageInfo page, string unit, Identity identity, Candidate own, Candidate? heavy)
    {
        Add(identity, own, heavy is null ? Single : Smallest);
        if (heavy is not null)
        {
            Add(new Identity(identity == Author ? "作品最多的作者" : "資料最多的會員", heavy.Id), heavy, Largest);
        }

        void Add(Identity member, Candidate candidate, string dataSet) => _targets.Add(new Target(
            page.Route, member, page.Path, dataSet, candidate.Size, unit, $"{page.Route}|會員"));
    }
}

/// <summary>
/// 把 lambda 的參數換成另一個運算式，讓同一個計數條件可以放進 EF 的投影
/// </summary>
/// <param name="from">要換掉的參數</param>
/// <param name="to">換成的運算式</param>
sealed class ReplaceParameterVisitor(System.Linq.Expressions.ParameterExpression from, System.Linq.Expressions.Expression to)
    : System.Linq.Expressions.ExpressionVisitor
{
    /// <inheritdoc />
    protected override System.Linq.Expressions.Expression VisitParameter(System.Linq.Expressions.ParameterExpression node) =>
        node == from ? to : base.VisitParameter(node);
}

// ── dev server ──────────────────────────────

/// <summary>
/// 一個請求期間的 SQL
/// </summary>
/// <param name="Count">查詢數</param>
/// <param name="Milliseconds">查詢時間總和（EF 記到整數毫秒）</param>
/// <param name="MaxRepeat">同一句 SQL 最多執行幾次</param>
/// <param name="RepeatedSql">執行最多次的 SQL；沒有重複時是 null</param>
sealed record SqlUsage(int Count, int Milliseconds, int MaxRepeat, string? RepeatedSql);

/// <summary>
/// 以子行程執行 .claude/dev-server.mjs，並從輸出讀出網址與每個請求的 SQL
/// </summary>
/// <param name="root">儲存庫根目錄</param>
/// <param name="connectionString">網站要用的連線字串</param>
sealed class DevServer(string root, string connectionString) : IAsyncDisposable
{
    private const string UrlMarker = "[dev-server] http://localhost:";
    private const string ExecutedMarker = "Executed DbCommand (";
    private const string FailedMarker = "Failed executing DbCommand (";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan LogTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly List<string> _lines = [];
    private readonly Queue<string> _recent = new();
    private Process? _process;

    /// <summary>
    /// 網站的網址，例如 http://localhost:5000
    /// </summary>
    public Uri BaseAddress { get; private set; } = new("http://localhost");

    /// <summary>
    /// 啟動並等到網站有回應
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add(Path.Combine(".claude", "dev-server.mjs"));
        // 讓 dev-server 自己找空的 port，不沿用外層的 PORT
        start.Environment.Remove("PORT");
        start.Environment["ConnectionStrings__ConnectionStrings"] = connectionString;
        start.Environment["Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command"] = "Information";
        start.Environment["Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics"] = "Information";
        // 匿名請求每分鐘 120 次的限流在量測時關掉，否則後面的請求都是 429
        start.Environment["RateLimiting__AnonymousPermitPerMinute"] = "0";
        // 不讓 dotnet watch 在 HTML 裡插入重新整理用的腳本，回應大小才準
        start.Environment["DOTNET_WATCH_SUPPRESS_BROWSER_REFRESH"] = "1";

        _process = new Process { StartInfo = start };
        _process.OutputDataReceived += (_, e) => Append(e.Data);
        _process.ErrorDataReceived += (_, e) => Append(e.Data);
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        Console.Error.WriteLine("[pageperf] 啟動 dev server（第一次要編譯，約一分鐘）…");
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        var watch = Stopwatch.StartNew();
        string? url = null;
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        while (true)
        {
            if (_process.HasExited || watch.Elapsed > StartTimeout)
            {
                throw new InvalidOperationException($"dev server 沒有啟動成功，最後的輸出：{Environment.NewLine}{RecentOutput()}");
            }

            url ??= FindUrl();
            if (url is not null)
            {
                BaseAddress = new Uri(url);
                try
                {
                    using var response = await client.GetAsync(new Uri(BaseAddress, "/Functions"), cancellationToken);
                    break;
                }
                catch (HttpRequestException)
                {
                    // 還在編譯
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        await WaitRequestFinishedAsync(cancellationToken);
        Console.Error.WriteLine($"[pageperf] {BaseAddress} 已就緒（{watch.Elapsed.TotalSeconds:0} 秒）");
    }

    /// <summary>
    /// 清掉目前為止的 log，開始記錄下一個請求
    /// </summary>
    /// <returns>清掉的 log 裡有幾個查詢：請求之外的背景工作</returns>
    public int BeginRequest()
    {
        lock (_lock)
        {
            var count = _lines.Count(l => l.Contains(ExecutedMarker, StringComparison.Ordinal));
            _lines.Clear();
            return count;
        }
    }

    /// <summary>
    /// 等到這個請求的 "Request finished" 寫進 log，計算期間的 SQL
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這個請求的 SQL</returns>
    public async Task<SqlUsage> EndRequestAsync(CancellationToken cancellationToken)
    {
        var lines = await WaitRequestFinishedAsync(cancellationToken);
        var count = 0;
        var milliseconds = 0;
        var statements = new Dictionary<string, int>();
        for (var i = 0; i < lines.Count; i++)
        {
            var marker = lines[i].Contains(ExecutedMarker, StringComparison.Ordinal) ? ExecutedMarker
                : lines[i].Contains(FailedMarker, StringComparison.Ordinal) ? FailedMarker
                : null;
            if (marker is null)
            {
                continue;
            }

            count++;
            var start = lines[i].IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            var end = lines[i].IndexOf("ms)", start, StringComparison.Ordinal);
            if (end > start && int.TryParse(lines[i].AsSpan(start, end - start), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var elapsed))
            {
                milliseconds += elapsed;
            }

            // 後面縮排的幾行是 SQL 本文，到下一筆 log（"info: ..."）為止
            var sql = new StringBuilder();
            while (i + 1 < lines.Count && lines[i + 1].StartsWith("      ", StringComparison.Ordinal))
            {
                sql.Append(lines[++i].Trim()).Append(' ');
            }

            var text = sql.ToString().Trim();
            statements[text] = statements.GetValueOrDefault(text) + 1;
        }

        var repeated = statements.Where(s => s.Value > 1).OrderByDescending(s => s.Value).FirstOrDefault();
        return new SqlUsage(count, milliseconds, repeated.Key is null ? Math.Min(count, 1) : repeated.Value, repeated.Key);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        KillTree();
        if (_process is not null)
        {
            await _process.WaitForExitAsync(CancellationToken.None);
            _process.Dispose();
            _process = null;
            Console.Error.WriteLine("[pageperf] dev server 已結束");
        }
    }

    /// <summary>
    /// 工具結束時的最後一道保險：沒有走到 DisposeAsync 也會結束 dev server
    /// </summary>
    /// <param name="sender">事件來源</param>
    /// <param name="e">事件資料</param>
    private void OnProcessExit(object? sender, EventArgs e) => KillTree();

    /// <summary>
    /// 結束 node、dotnet watch 與網站
    /// </summary>
    private void KillTree()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 還沒啟動或已經結束
        }
    }

    /// <summary>
    /// 收下一行輸出
    /// </summary>
    /// <param name="line">一行輸出；串流結束時是 null</param>
    private void Append(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_lock)
        {
            _lines.Add(line);
            _recent.Enqueue(line);
            if (_recent.Count > 40)
            {
                _recent.Dequeue();
            }
        }
    }

    /// <summary>
    /// 最後幾行輸出，用在錯誤訊息
    /// </summary>
    /// <returns>輸出</returns>
    private string RecentOutput()
    {
        lock (_lock)
        {
            return string.Join(Environment.NewLine, _recent);
        }
    }

    /// <summary>
    /// 從輸出找出 dev-server 印的網址
    /// </summary>
    /// <returns>網址；還沒印出來時是 null</returns>
    private string? FindUrl()
    {
        lock (_lock)
        {
            var line = _lines.FirstOrDefault(l => l.StartsWith(UrlMarker, StringComparison.Ordinal));
            return line is null ? null : "http://localhost:" + new string(line[UrlMarker.Length..].TakeWhile(char.IsAsciiDigit).ToArray());
        }
    }

    /// <summary>
    /// 等到 log 出現 "Request finished"。請求一次只有一個，所以第一個就是這次的
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>從 "Request starting" 到 "Request finished" 的 log</returns>
    private async Task<IReadOnlyList<string>> WaitRequestFinishedAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < LogTimeout)
        {
            lock (_lock)
            {
                var end = _lines.FindIndex(l => l.Contains("Request finished HTTP/", StringComparison.Ordinal));
                if (end >= 0)
                {
                    var start = _lines.FindIndex(l => l.Contains("Request starting HTTP/", StringComparison.Ordinal));
                    var lines = _lines.GetRange(Math.Max(start, 0), end - Math.Max(start, 0));
                    _lines.RemoveRange(0, end + 1);
                    return lines;
                }
            }

            await Task.Delay(10, cancellationToken);
        }

        throw new TimeoutException($"等不到網站的 Request finished log，最後的輸出：{Environment.NewLine}{RecentOutput()}");
    }
}

// ── 送出請求 ──────────────────────────────

/// <summary>
/// 一次請求的結果
/// </summary>
/// <param name="Status">HTTP 狀態碼</param>
/// <param name="Location">轉址的目的地；沒有轉址時是 null</param>
/// <param name="Bytes">回應本文的位元組數（壓縮過就是壓縮後的大小）</param>
/// <param name="Encoding">Content-Encoding；沒有壓縮時是 null</param>
/// <param name="Milliseconds">用戶端量到的總時間</param>
/// <param name="Sql">SQL 用量</param>
sealed record Sample(int Status, string? Location, long Bytes, string? Encoding, double Milliseconds, SqlUsage Sql);

/// <summary>
/// 依序送出每個請求並整理結果
/// </summary>
/// <param name="server">dev server</param>
sealed class Runner(DevServer server)
{
    private readonly Dictionary<string, HttpClient> _clients = [];

    /// <summary>
    /// 量測期間，在請求之外出現的查詢數（背景工作）
    /// </summary>
    public int OutsideQueries { get; private set; }

    /// <summary>
    /// 量測所有請求
    /// </summary>
    /// <param name="targets">要量的請求</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>每個請求的結果</returns>
    public async Task<IReadOnlyList<PerfResult>> RunAsync(IReadOnlyList<Target> targets, CancellationToken cancellationToken)
    {
        var results = new List<PerfResult>();
        try
        {
            foreach (var target in targets)
            {
                var client = await GetClientAsync(target.Identity, cancellationToken);
                var cold = await SendAsync(client, target.Url, compressed: false, cancellationToken);
                var second = await SendAsync(client, target.Url, compressed: false, cancellationToken);
                var third = await SendAsync(client, target.Url, compressed: false, cancellationToken);
                var compressed = await SendAsync(client, target.Url, compressed: true, cancellationToken);
                var best = (third.Sql.Count, third.Sql.Milliseconds).CompareTo((second.Sql.Count, second.Sql.Milliseconds)) < 0 ? third : second;
                results.Add(new PerfResult
                {
                    Page = target.Page,
                    Identity = target.Identity.Label,
                    Url = target.Url,
                    DataSet = target.DataSet,
                    Size = target.Size,
                    Unit = target.Unit,
                    Group = target.Group,
                    Status = best.Status,
                    Location = best.Location,
                    Queries = best.Sql.Count,
                    ColdQueries = cold.Sql.Count,
                    SqlMilliseconds = best.Sql.Milliseconds,
                    TotalMilliseconds = Math.Round(best.Milliseconds, 1),
                    Bytes = best.Bytes,
                    CompressedBytes = compressed.Encoding == "br" ? compressed.Bytes : null,
                    MaxRepeat = best.Sql.MaxRepeat,
                    RepeatedSql = best.Sql.RepeatedSql,
                });
                if (results.Count % 25 == 0)
                {
                    Console.Error.WriteLine($"[pageperf] {results.Count}/{targets.Count}");
                }
            }
        }
        finally
        {
            foreach (var client in _clients.Values)
            {
                client.Dispose();
            }
        }

        return results;
    }

    /// <summary>
    /// 取得這個身分的 HttpClient；第一次使用時登入
    /// </summary>
    /// <param name="identity">身分</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>帶著登入 cookie 的 HttpClient</returns>
    private async Task<HttpClient> GetClientAsync(Identity identity, CancellationToken cancellationToken)
    {
        var key = identity.UserId ?? "";
        if (_clients.TryGetValue(key, out var existing))
        {
            return existing;
        }

        // 不自動轉址：轉址後的頁面是另一個請求。不自動解壓縮：要量壓縮後的大小
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            CookieContainer = new CookieContainer(),
        })
        {
            BaseAddress = server.BaseAddress,
            Timeout = TimeSpan.FromSeconds(100),
        };
        _clients[key] = client;
        if (identity.UserId is null)
        {
            return client;
        }

        const string LoginPath = "/Identity/Account/Login";
        server.BeginRequest();
        var html = await client.GetStringAsync(LoginPath, cancellationToken);
        await server.EndRequestAsync(cancellationToken);
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var token = document.DocumentNode
            .SelectSingleNode("//form[@id='dev-login']//input[@name='__RequestVerificationToken']")
            ?.GetAttributeValue("value", "");
        if (string.IsNullOrEmpty(token))
        {
            throw new InvalidOperationException("登入頁沒有開發用登入的表單，網站不是以 Development 啟動。");
        }

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["devUserId"] = identity.UserId,
            ["__RequestVerificationToken"] = token,
        });
        server.BeginRequest();
        using var response = await client.PostAsync(LoginPath + "?handler=DevLogin", form, cancellationToken);
        await server.EndRequestAsync(cancellationToken);
        if (response.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"{identity.Label}登入失敗（HTTP {(int)response.StatusCode}）。");
        }

        // 登入後第一次打開首頁會發每日任務與成就，先做完才不會算進後面的頁面
        await SendAsync(client, "/", compressed: false, cancellationToken);
        return client;
    }

    /// <summary>
    /// 送出一個 GET，讀完回應並計算 SQL
    /// </summary>
    /// <param name="client">HttpClient</param>
    /// <param name="url">相對網址</param>
    /// <param name="compressed">要不要帶 Accept-Encoding: br</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    private async Task<Sample> SendAsync(HttpClient client, string url, bool compressed, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Cache-Control", "no-cache");
        if (compressed)
        {
            request.Headers.Add("Accept-Encoding", "br");
        }

        OutsideQueries += server.BeginRequest();
        var watch = Stopwatch.StartNew();
        using var response = await client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var elapsed = watch.Elapsed.TotalMilliseconds;
        var sql = await server.EndRequestAsync(cancellationToken);
        return new Sample(
            (int)response.StatusCode,
            response.Headers.Location?.ToString(),
            body.LongLength,
            response.Content.Headers.ContentEncoding.FirstOrDefault(),
            elapsed,
            sql);
    }
}

// ── 報表 ──────────────────────────────

/// <summary>
/// 一個請求的量測結果
/// </summary>
sealed class PerfResult
{
    /// <summary>
    /// 頁面路由或 API 路徑（不含實際的 id）
    /// </summary>
    public string Page { get; set; } = "";

    /// <summary>
    /// 身分
    /// </summary>
    public string Identity { get; set; } = "";

    /// <summary>
    /// 實際的相對網址
    /// </summary>
    public string Url { get; set; } = "";

    /// <summary>
    /// 資料組：最少、最多、單一
    /// </summary>
    public string DataSet { get; set; } = "";

    /// <summary>
    /// 資料量
    /// </summary>
    public int? Size { get; set; }

    /// <summary>
    /// 資料量的單位
    /// </summary>
    public string? Unit { get; set; }

    /// <summary>
    /// 兩組資料互相比較的鍵
    /// </summary>
    public string Group { get; set; } = "";

    /// <summary>
    /// HTTP 狀態碼
    /// </summary>
    public int Status { get; set; }

    /// <summary>
    /// 轉址的目的地
    /// </summary>
    public string? Location { get; set; }

    /// <summary>
    /// 查詢數（暖機後兩次中較少的）
    /// </summary>
    public int Queries { get; set; }

    /// <summary>
    /// 第一次請求（快取可能是空的）的查詢數
    /// </summary>
    public int ColdQueries { get; set; }

    /// <summary>
    /// SQL 時間總和
    /// </summary>
    public int SqlMilliseconds { get; set; }

    /// <summary>
    /// 總時間；只是本機的參考值
    /// </summary>
    public double TotalMilliseconds { get; set; }

    /// <summary>
    /// 沒有壓縮時的回應大小
    /// </summary>
    public long Bytes { get; set; }

    /// <summary>
    /// brotli 壓縮後的大小；網站沒有壓縮這個回應時是 null
    /// </summary>
    public long? CompressedBytes { get; set; }

    /// <summary>
    /// 同一句 SQL 最多執行幾次
    /// </summary>
    public int MaxRepeat { get; set; }

    /// <summary>
    /// 執行最多次的 SQL
    /// </summary>
    public string? RepeatedSql { get; set; }

    /// <summary>
    /// 查詢數隨資料量成長（資料最多的那組才會是 true）
    /// </summary>
    public bool IsGrowing { get; set; }

    /// <summary>
    /// 比 baseline 多幾個查詢；沒有 baseline 或沒有同一個頁面時是 null
    /// </summary>
    public int? BaselineDelta { get; set; }
}

/// <summary>
/// 整份報表
/// </summary>
sealed class PerfReport
{
    /// <summary>
    /// 多幾個查詢算「隨資料量成長」：有沒有資料本來就可能差一兩個查詢
    /// </summary>
    private const int GrowthThreshold = 3;

    /// <summary>
    /// 比 baseline 多幾個查詢算變差
    /// </summary>
    private const int RegressionThreshold = 2;

    /// <summary>
    /// JSON 的格式；中文不跳脫，方便直接閱讀
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    /// <summary>
    /// 量測時間
    /// </summary>
    public DateTimeOffset MeasuredAt { get; set; }

    /// <summary>
    /// 資料庫名稱
    /// </summary>
    public string Database { get; set; } = "";

    /// <summary>
    /// 查詢數預算
    /// </summary>
    public int Budget { get; set; }

    /// <summary>
    /// 量測期間，在請求之外出現的查詢數（背景工作）
    /// </summary>
    public int OutsideQueries { get; set; }

    /// <summary>
    /// 結果，依查詢數由多到少
    /// </summary>
    public List<PerfResult> Results { get; set; } = [];

    /// <summary>
    /// 略過的頁面
    /// </summary>
    public List<SkippedPage> Skipped { get; set; } = [];

    /// <summary>
    /// 有頁面超過預算、回應 5xx，或查詢數比 baseline 多 2 個以上
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasProblems => Results.Any(r => r.Queries > Budget || r.Status >= 500 || r.BaselineDelta >= RegressionThreshold);

    /// <summary>
    /// 比較兩組資料與 baseline，建立報表
    /// </summary>
    /// <param name="database">資料庫名稱</param>
    /// <param name="budget">查詢數預算</param>
    /// <param name="results">量測結果</param>
    /// <param name="skipped">略過的頁面</param>
    /// <param name="outsideQueries">請求之外的查詢數</param>
    /// <param name="baseline">之前的報表；沒有時是 null</param>
    /// <returns>報表</returns>
    public static PerfReport Create(string database, int budget, IReadOnlyList<PerfResult> results, IReadOnlyList<SkippedPage> skipped, int outsideQueries, PerfReport? baseline)
    {
        foreach (var group in results.GroupBy(r => r.Group))
        {
            var small = group.FirstOrDefault(r => r.DataSet == "最少");
            var large = group.FirstOrDefault(r => r.DataSet == "最多");
            // 兩組都要真的打開頁面，轉址或錯誤頁的查詢數不能比
            if (small is { Status: 200 } && large is { Status: 200 })
            {
                large.IsGrowing = large.Queries - small.Queries >= GrowthThreshold;
            }
        }

        if (baseline is not null)
        {
            var previous = baseline.Results
                .GroupBy(r => (r.Group, r.DataSet))
                .ToDictionary(g => g.Key, g => g.First().Queries);
            foreach (var result in results)
            {
                if (previous.TryGetValue((result.Group, result.DataSet), out var queries))
                {
                    result.BaselineDelta = result.Queries - queries;
                }
            }
        }

        return new PerfReport
        {
            MeasuredAt = DateTimeOffset.Now,
            Database = database,
            Budget = budget,
            OutsideQueries = outsideQueries,
            Results = results.OrderByDescending(r => r.Queries).ThenByDescending(r => r.SqlMilliseconds).ThenBy(r => r.Url, StringComparer.Ordinal).ToList(),
            Skipped = skipped.ToList(),
        };
    }

    /// <summary>
    /// 輸出 Markdown：表格與摘要
    /// </summary>
    /// <returns>Markdown</returns>
    public string ToMarkdown()
    {
        var text = new StringBuilder();
        text.AppendLine("# 頁面查詢數（本機）").AppendLine();
        text.AppendLine($"{MeasuredAt:yyyy-MM-dd HH:mm}，資料庫 {Database}，{Results.Count} 組請求，預算 {Budget} 個查詢。請求之外的查詢（背景工作）{OutsideQueries} 個，不計入。").AppendLine();
        text.AppendLine("| 身分 | 網址 | 查詢數 | SQL 毫秒 | 總毫秒 | 位元組 | br 壓縮後 | 備註 |");
        text.AppendLine("|---|---|--:|--:|--:|--:|--:|---|");
        foreach (var r in Results)
        {
            text.AppendLine($"| {r.Identity} | {Cell(r.Url)} | {r.Queries} | {r.SqlMilliseconds} | {r.TotalMilliseconds:0} | {r.Bytes:N0} | {(r.CompressedBytes is { } bytes ? bytes.ToString("N0") : "未壓縮")} | {Cell(Note(r))} |");
        }

        var overBudget = Results.Where(r => r.Queries > Budget).ToList();
        text.AppendLine().AppendLine("## 摘要").AppendLine();
        text.AppendLine($"### 超過預算（{Budget} 個查詢）：{overBudget.Count} 組").AppendLine();
        foreach (var group in overBudget.GroupBy(r => r.Page))
        {
            text.AppendLine($"- `{group.Key}`：{string.Join("、", group.Select(r => $"{r.Identity} {r.Queries}"))}");
        }

        var growing = Results.Where(r => r.IsGrowing).ToList();
        text.AppendLine().AppendLine($"### 查詢數隨資料量成長（疑似 N+1）：{growing.Count} 組").AppendLine();
        foreach (var large in growing)
        {
            var small = Results.First(r => r.Group == large.Group && r.DataSet == "最少");
            text.AppendLine($"- `{large.Page}`（{large.Identity}）：{small.Size} {large.Unit} → {small.Queries} 個查詢；{large.Size} {large.Unit} → {large.Queries} 個查詢。"
                + (large.MaxRepeat >= GrowthThreshold
                    ? $"同一句 SQL 最多執行 {large.MaxRepeat} 次，很可能是 N+1"
                    : $"同一句 SQL 最多執行 {large.MaxRepeat} 次，可能只是資料多時多走了固定的幾個查詢，要看程式確認"));
        }

        var repeated = Results.Where(r => r.MaxRepeat >= GrowthThreshold).ToList();
        text.AppendLine().AppendLine($"### 同一句 SQL 重複 {GrowthThreshold} 次以上：{repeated.Count} 組").AppendLine();
        foreach (var group in repeated.GroupBy(r => (r.Page, r.RepeatedSql)))
        {
            text.AppendLine($"- `{group.Key.Page}`：{string.Join("、", group.Select(r => $"{r.Identity} {r.MaxRepeat} 次"))}。`{Shorten(group.Key.RepeatedSql ?? "")}`");
        }

        var regressions = Results.Where(r => r.BaselineDelta >= RegressionThreshold).ToList();
        if (Results.Any(r => r.BaselineDelta is not null))
        {
            text.AppendLine().AppendLine($"### 比 baseline 多 {RegressionThreshold} 個以上：{regressions.Count} 組").AppendLine();
            foreach (var r in regressions)
            {
                text.AppendLine($"- `{r.Page}`（{r.Identity}，{r.DataSet}）：{r.Queries - r.BaselineDelta} → {r.Queries}");
            }
        }

        var notPages = Results.Where(r => r.Status != 200).ToList();
        text.AppendLine().AppendLine($"### 沒有打開頁面內容（轉址或錯誤）：{notPages.Count} 組").AppendLine();
        foreach (var r in notPages)
        {
            text.AppendLine($"- `{r.Page}`（{r.Identity}，{r.DataSet}）：HTTP {r.Status}{(r.Location is null ? "" : $" → {r.Location}")}");
        }

        text.AppendLine().AppendLine($"### 略過：{Skipped.Count} 項").AppendLine();
        foreach (var skipped in Skipped)
        {
            text.AppendLine($"- `{skipped.Page}`：{skipped.Reason}");
        }

        return text.ToString();
    }

    /// <summary>
    /// 表格的備註
    /// </summary>
    /// <param name="r">結果</param>
    /// <returns>備註</returns>
    private string Note(PerfResult r)
    {
        var notes = new List<string>();
        if (r.Status != 200)
        {
            notes.Add($"HTTP {r.Status}");
        }

        if (r.Size is not null)
        {
            notes.Add($"{r.DataSet}：{r.Size} {r.Unit}");
        }

        if (r.Queries > Budget)
        {
            notes.Add("超過預算");
        }

        if (r.IsGrowing)
        {
            notes.Add("查詢數隨資料量成長（疑似 N+1）");
        }

        if (r.MaxRepeat >= GrowthThreshold)
        {
            notes.Add($"重複 SQL {r.MaxRepeat} 次");
        }

        if (r.ColdQueries - r.Queries >= GrowthThreshold)
        {
            notes.Add($"第一次 {r.ColdQueries} 個查詢");
        }

        if (r.BaselineDelta is { } delta && delta != 0)
        {
            notes.Add($"baseline {delta:+0;-0}");
        }

        return string.Join("；", notes);
    }

    /// <summary>
    /// 跳脫 Markdown 表格的分隔線
    /// </summary>
    /// <param name="value">儲存格內容</param>
    /// <returns>跳脫後的內容</returns>
    private static string Cell(string value) => value.Replace("|", "\\|");

    /// <summary>
    /// 截短 SQL
    /// </summary>
    /// <param name="sql">SQL</param>
    /// <returns>最多 200 字</returns>
    private static string Shorten(string sql) => sql.Length <= 200 ? sql : sql[..200] + "…";
}
