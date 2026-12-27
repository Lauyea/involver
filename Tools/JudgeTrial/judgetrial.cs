#:project ../../Involver/Involver.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false

// 判定助手的試跑工具：在本機資料庫驗證與試跑判定助手。
// 對戰模擬用網站的 JS 引擎（Involver/wwwroot/js/tools/judge-engine.js，透過 run-engine.mjs 以 node 執行），和瀏覽器跑的是同一份；
// 骰子的理論值用 Involver/Services/Judge 的 DiceExpression，留言擲骰用網站的 DiceHelper。
//   fis       讀《Fate/ if Somewhere》的戰鬥留言，比較作者實際擲出的骰子與引擎的理論值，並用心得文章的數值模擬 Saber 對 Rider
//   simulate  依劇本檔的每一次試算（attempts）跑對戰模擬，印出勝率與回合數，給作者調數值用
//   seed      依劇本檔建立一部試跑小說：規則說明、試算紀錄，以及用網站留言擲骰（DiceHelper）實際打一場的戰鬥章節
//   clean     刪除這個工具建立的試跑小說
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK 以上與 node 20 以上）：
//   dotnet run judgetrial.cs -- fis
//   dotnet run judgetrial.cs -- simulate scenarios/knight-vs-wolf.json
//   dotnet run judgetrial.cs -- seed scenarios/knight-vs-wolf.json
//   dotnet run judgetrial.cs -- clean
//
// 連線字串：環境變數 INVOLVER_JUDGE_CONNECTION，預設本機的 Involver；只能連本機資料庫。
// 試跑小說的作者是 DevSeed 的作者帳號（00000000-de00-0000-0000-000000000002），要先跑 DevSeed 的 seed；
// 標題開頭固定是「[DEV] 判定助手試跑」，clean 只刪這種小說。DevSeed 的 clean 也會一併刪掉（作者相同）。

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Helpers;
using Involver.Services.Judge;

using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

using static Format;

Console.OutputEncoding = Encoding.UTF8;

const string DefaultConnectionString = @"Server=.\SQLEXPRESS;Database=Involver;Trusted_Connection=True;TrustServerCertificate=True";
const string AuthorId = "00000000-de00-0000-0000-000000000002";
const string TitlePrefix = "[DEV] 判定助手試跑";
const int FisNovelId = 3;

var connectionString = Environment.GetEnvironmentVariable("INVOLVER_JUDGE_CONNECTION") ?? DefaultConnectionString;
var builder = new SqlConnectionStringBuilder(connectionString);
var server = builder.DataSource.Trim().ToLowerInvariant();
var isLocal = server.StartsWith('.') || server.StartsWith("(local") || server.StartsWith("localhost") || server.StartsWith("127.0.0.1")
    || server.StartsWith(Environment.MachineName.ToLowerInvariant());
if (!isLocal)
{
    Console.Error.WriteLine($"只能連本機資料庫，目前的主機是「{server}」。");
    return 1;
}

var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString).Options;
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
var mode = args.FirstOrDefault() ?? string.Empty;

try
{
    switch (mode)
    {
        case "fis":
            return await AnalyzeFisAsync();
        case "simulate":
            {
                var scenario = LoadScenario(args.ElementAtOrDefault(1));
                if (scenario is null)
                {
                    return 2;
                }

                PrintAttempts(scenario);
                return 0;
            }
        case "seed":
            {
                var scenario = LoadScenario(args.ElementAtOrDefault(1));
                if (scenario is null)
                {
                    return 2;
                }

                await CleanAsync();
                return await SeedAsync(scenario);
            }
        case "clean":
            await CleanAsync();
            return 0;
        default:
            Console.Error.WriteLine("用法：dotnet run judgetrial.cs -- fis | simulate <劇本.json> | seed <劇本.json> | clean");
            return 2;
    }
}
catch (EngineException ex)
{
    Console.Error.WriteLine($"判定引擎回報錯誤：{ex.Message}");
    return 1;
}

// ── 讀劇本 ──────────────────────────────

Scenario? LoadScenario(string? path)
{
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
    {
        Console.Error.WriteLine($"找不到劇本檔「{path}」。用法：dotnet run judgetrial.cs -- simulate scenarios/knight-vs-wolf.json");
        return null;
    }

    var scenario = JsonSerializer.Deserialize<Scenario>(File.ReadAllText(path), jsonOptions);
    if (scenario is null || scenario.Attempts.Count == 0)
    {
        Console.Error.WriteLine("劇本至少要有一次試算（attempts）。");
        return null;
    }

    return scenario;
}

void PrintAttempts(Scenario scenario)
{
    Console.WriteLine($"《{scenario.Title}》共 {scenario.Attempts.Count} 次試算");
    var results = Engine.Simulate(scenario.Attempts.Select(a => a.Request));
    for (var i = 0; i < scenario.Attempts.Count; i++)
    {
        var attempt = scenario.Attempts[i];
        var result = results[i];
        Console.WriteLine();
        Console.WriteLine($"第 {i + 1} 輪：{attempt.Note}");
        Console.WriteLine($"  {Summarize(attempt.Request, result)}");
        Console.WriteLine($"  結論：{attempt.Decision}");
    }
}

static string Summarize(JsonElement request, JsonElement result)
{
    var setups = request.GetProperty("combatants").EnumerateArray().ToList();
    var sides = string.Join("、", result.GetProperty("combatants").EnumerateArray().Select((c, i) =>
        string.Create(CultureInfo.InvariantCulture,
            $"{c.GetProperty("name").GetString()}（體力 {setups[i].GetProperty("hp")}、戰鬥 {setups[i].GetProperty("combat").GetString()}、傷害 {setups[i].GetProperty("damage").GetString()}）勝率 {Pct(c.GetProperty("winRate").GetDouble(), 1)}，戰鬥 +1 時 {Pct(c.GetProperty("plusOneWinRate").GetDouble(), 1)}")));
    var top = result.GetProperty("roundHistogram").EnumerateArray().MaxBy(b => b.GetProperty("rate").GetDouble());
    return string.Create(CultureInfo.InvariantCulture,
        $"{sides}；平均 {result.GetProperty("averageRounds").GetDouble():0.0} 回合，最常在第 {top.GetProperty("round")} 回合結束（{Pct(top.GetProperty("rate").GetDouble(), 0)}），未分勝負 {Pct(result.GetProperty("drawRate").GetDouble(), 1)}，模擬 {result.GetProperty("iterations")} 場、種子 {result.GetProperty("seed")}");
}

// ── FIS 對照 ──────────────────────────────

async Task<int> AnalyzeFisAsync()
{
    await using var context = new ApplicationDbContext(options);
    var novel = await context.Novels.AsNoTracking().FirstOrDefaultAsync(n => n.NovelID == FisNovelId);
    if (novel is null || !novel.Title.Contains("Fate/ if Somewhere"))
    {
        Console.Error.WriteLine($"資料庫裡沒有《Fate/ if Somewhere》（NovelID {FisNovelId}）。");
        return 1;
    }

    var comments = await context.Comments.AsNoTracking()
        .Where(c => c.Episode != null && c.Episode.NovelID == FisNovelId && c.ProfileID == novel.ProfileID)
        .Select(c => c.Content)
        .ToListAsync();

    var rolls = comments
        .SelectMany(c => Regex.Matches(c, @"(\d+)D(\d+): ?(\d+)").Select(m => (Count: int.Parse(m.Groups[1].Value), Sides: int.Parse(m.Groups[2].Value), Value: int.Parse(m.Groups[3].Value))))
        .ToList();

    Console.WriteLine($"《{novel.Title}》作者的留言 {comments.Count} 則，擲骰紀錄 {rolls.Count} 筆。");
    Console.WriteLine();
    // 多顆骰子擲到最大值（例如 10D10 = 100）自然發生的機率極低，是作者直接指定的結果，另外列出並排除
    Console.WriteLine("| 骰子 | 筆數 | 擲到最大值 | 實際平均 | 理論平均 | 實際標準差 | 理論標準差 |");
    Console.WriteLine("|---|---|---|---|---|---|---|");
    foreach (var group in rolls.GroupBy(r => (r.Count, r.Sides)).Where(g => g.Count() >= 8).OrderByDescending(g => g.Count()).Take(8))
    {
        var distribution = DiceExpression.Parse($"{group.Key.Count}D{group.Key.Sides}").GetDistribution();
        var max = group.Key.Count * group.Key.Sides;
        var forced = group.Key.Count > 1 ? group.Count(g => g.Value == max) : 0;
        var values = group.Where(g => group.Key.Count == 1 || g.Value != max).Select(g => (double)g.Value).ToList();
        var mean = values.Average();
        var sd = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / Math.Max(1, values.Count - 1));
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"| {group.Key.Count}D{group.Key.Sides} | {group.Count()} | {(group.Key.Count > 1 ? forced.ToString(CultureInfo.InvariantCulture) : "—")} | {mean:0.0} | {distribution.Mean:0.0} | {sd:0.0} | {distribution.StandardDeviation:0.0} |"));
    }

    Console.WriteLine("（多顆骰子擲到最大值的那幾筆是作者指定的結果，平均與標準差不含它們。）");

    // 傷害-迴避表的選擇：1D10 後面接著列出表格（下一行是「1.」）
    var picks = comments
        .SelectMany(c => Regex.Matches(WebUtility.HtmlDecode(Regex.Replace(c, "<[^>]+>", "\n")), @"【1D10: ?(\d+)】\s*\n+\s*1\.").Select(m => int.Parse(m.Groups[1].Value)))
        .ToList();
    if (picks.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"選表格的 1D10 共 {picks.Count} 次：擲到 10（大成功／大失敗）{picks.Count(p => p == 10)} 次（{Pct(picks.Count(p => p == 10) / (double)picks.Count, 0)}，理論 10%）。"));
        Console.WriteLine("（作者在部分場景直接指定結果，例如凱薩的寶具「骰子總是對凱薩最有利」，所以 10 會偏多。）");
    }

    var request = JsonSerializer.SerializeToElement(new
    {
        combatants = new object[]
        {
            new { name = "Saber", hp = 400, combat = "200+10D10", damage = "11D10", skills = new[] { new { name = "煽動", startRound = 3, duration = 3, combatBonus = 60, damageBonus = "3D10" } } },
            new { name = "Rider", hp = 400, combat = "190+10D10", damage = "11D10", skills = new[] { new { name = "布西法拉斯", startRound = 4, duration = 3, combatBonus = 105, damageBonus = "6D10" } } }
        },
        iterations = 10_000,
        maxRounds = 30,
        seed = 340
    });
    var result = Engine.Simulate([request])[0];
    Console.WriteLine();
    Console.WriteLine("用心得文章的數值模擬第 9 話 Saber 對 Rider（不含寶具）：");
    Console.WriteLine($"  {Summarize(request, result)}");
    return 0;
}

// ── 建立試跑小說 ──────────────────────────────

async Task<int> SeedAsync(Scenario scenario)
{
    await using var context = new ApplicationDbContext(options);
    if (!await context.Profiles.AnyAsync(p => p.ProfileID == AuthorId))
    {
        Console.Error.WriteLine($"找不到 DevSeed 的作者帳號 {AuthorId}，請先在 Tools/DevSeed 執行 dotnet run devseed.cs -- seed。");
        return 1;
    }

    var results = Engine.Simulate(scenario.Attempts.Select(a => a.Request));
    var attempts = scenario.Attempts.Select((a, i) => (Attempt: a, Result: results[i])).ToList();
    var final = attempts[^1];
    var start = DateTime.Now.AddMinutes(-30);

    var novel = new Novel
    {
        Title = $"{TitlePrefix}：{scenario.Title}",
        Introduction = $"【測試資料】判定助手的試跑：作者先用對戰模擬調數值（{attempts.Count} 輪），再用網站的留言擲骰實際打一場。",
        ProfileID = AuthorId,
        CreateTime = start,
        UpdateTime = start
    };

    // 規則說明用判定助手產生的 HTML（步驟與表格），和作者在網頁上複製的相同
    var rulesHtml = final.Result.GetProperty("ruleCardWithOdds").GetProperty("html").GetString() + "<p>（由判定助手產生）</p>";
    var rules = new Episode { Title = "規則說明", Content = rulesHtml, OwnerID = AuthorId, UpdateTime = start };
    var log = new Episode { Title = "試算紀錄", Content = BuildAttemptsHtml(attempts), OwnerID = AuthorId, UpdateTime = start.AddMinutes(1) };
    var battle = new Episode { Title = scenario.BattleTitle, Content = Paragraphs(scenario.Intro), OwnerID = AuthorId, UpdateTime = start.AddMinutes(2) };
    novel.Episodes = [rules, log, battle];
    context.Novels.Add(novel);
    await context.SaveChangesAsync();

    // 引擎組好每則留言的文字，交給網站的 DiceHelper 擲骰，再依擲出的點數決定下一步
    var play = Engine.Play(final.Attempt.Request, final.Result, RollWithSite);
    var posted = play.GetProperty("comments").EnumerateArray().ToList();
    var time = start.AddMinutes(3);
    foreach (var comment in posted)
    {
        var html = string.Concat(comment.GetProperty("text").GetString()!.Split('\n').Select(line => $"<p>{WebUtility.HtmlEncode(line)}</p>"));
        var diceCount = comment.GetProperty("diceCount").GetInt32();
        var entity = new Comment { Content = html, ProfileID = AuthorId, EpisodeID = battle.EpisodeID, UpdateTime = time, DiceRolledCount = diceCount };
        if (diceCount > 0)
        {
            // 和 CommentsApiController 的文字擲骰相同：記下擲出的骰子顆數，內文最後加上系統擲骰標記
            entity.Content += $"<p class='dice-roll-info' data-dicecount='{diceCount}'>🎲 此評論擲了 {diceCount} 顆骰子</p>";
        }

        context.Comments.Add(entity);
        time = time.AddSeconds(40);
    }

    await context.SaveChangesAsync();
    Console.WriteLine($"已建立《{novel.Title}》（NovelID {novel.NovelID}）：試算 {attempts.Count} 輪，戰鬥打了 {play.GetProperty("rounds")} 回合、{posted.Count} 則留言，{play.GetProperty("summary").GetString()}");
    Console.WriteLine($"網址：/Novels/Details?id={novel.NovelID}，戰鬥章節：/Episodes/Details?id={battle.EpisodeID}");
    return 0;
}

async Task CleanAsync()
{
    await using var context = new ApplicationDbContext(options);
    var novelIds = await context.Novels
        .Where(n => n.ProfileID == AuthorId && n.Title.StartsWith(TitlePrefix))
        .Select(n => n.NovelID)
        .ToListAsync();
    if (novelIds.Count == 0)
    {
        Console.WriteLine("沒有試跑小說要刪除。");
        return;
    }

    var ids = string.Join(",", novelIds);
    await context.Database.ExecuteSqlRawAsync($"""
        DELETE FROM Dices WHERE CommentID IN (SELECT c.CommentID FROM Comments c JOIN Episodes e ON e.EpisodeID = c.EpisodeID WHERE e.NovelID IN ({ids}));
        UPDATE Votings SET CommentID = NULL WHERE EpisodeID IN (SELECT EpisodeID FROM Episodes WHERE NovelID IN ({ids}));
        DELETE FROM Comments WHERE EpisodeID IN (SELECT EpisodeID FROM Episodes WHERE NovelID IN ({ids})) OR NovelID IN ({ids});
        DELETE FROM EpisodeReads WHERE EpisodeId IN (SELECT EpisodeID FROM Episodes WHERE NovelID IN ({ids}));
        DELETE FROM NovelViewer WHERE NovelID IN ({ids});
        DELETE FROM Views WHERE NovelId IN ({ids});
        DELETE FROM Episodes WHERE NovelID IN ({ids});
        DELETE FROM Novels WHERE NovelID IN ({ids});
        """);
    Console.WriteLine($"已刪除 {novelIds.Count} 部試跑小說（NovelID {ids}）。");
}

static string Paragraphs(string text)
{
    return string.Concat(text.Replace("\r", string.Empty).Split('\n').Select(line => $"<p>{WebUtility.HtmlEncode(line)}</p>"));
}

/// <summary>
/// 用網站的留言擲骰（和 CommentsApiController 相同的 DiceHelper）擲一則留言裡的所有 Dice 指令
/// </summary>
static string RollWithSite(string text)
{
    var count = DiceHelper.ReplaceRollDiceString(ref text);
    var rolled = Regex.Matches(text, @"(\d+)D(\d+): (\d+)").Count;
    if (count != rolled)
    {
        throw new InvalidOperationException($"DiceHelper 擲了 {count} 次，留言裡找到 {rolled} 個點數。");
    }

    return text;
}

static string BuildAttemptsHtml(List<(Attempt Attempt, JsonElement Result)> attempts)
{
    var html = new StringBuilder("<p>【測試資料】發布前用判定助手的對戰模擬調數值，每一輪都記下改了什麼、結果如何。</p>");
    for (var i = 0; i < attempts.Count; i++)
    {
        var (attempt, result) = attempts[i];
        html.Append($"<h3>第 {i + 1} 輪</h3>");
        html.Append(Paragraphs($"改動：{attempt.Note}"));
        html.Append(Paragraphs(Summarize(attempt.Request, result)));
        html.Append(Paragraphs($"結論：{attempt.Decision}"));
    }

    return html.ToString();
}

// ── 型別 ──────────────────────────────

/// <summary>
/// 數字格式
/// </summary>
static class Format
{
    /// <summary>
    /// 百分比，例如 37.3%（InvariantCulture 的 P 格式會多一個空格）
    /// </summary>
    public static string Pct(double value, int digits) => (value * 100).ToString(digits == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) + "%";
}

/// <summary>
/// 劇本：多次試算，最後一次用來實際打一場
/// </summary>
sealed class Scenario
{
    /// <summary>
    /// 小說標題（會加上 [DEV] 前綴）
    /// </summary>
    public string Title { get; set; } = "試跑";

    /// <summary>
    /// 實際打一場的章節標題
    /// </summary>
    public string BattleTitle { get; set; } = "戰鬥";

    /// <summary>
    /// 戰鬥章節的開場白，一行一段
    /// </summary>
    public string Intro { get; set; } = string.Empty;

    /// <summary>
    /// 每一次試算，依序調整數值
    /// </summary>
    public List<Attempt> Attempts { get; set; } = [];
}

/// <summary>
/// 一次試算：改了什麼、模擬設定、看完結果的決定
/// </summary>
sealed class Attempt
{
    /// <summary>
    /// 這一輪改了什麼
    /// </summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>
    /// 看完結果的結論
    /// </summary>
    public string Decision { get; set; } = string.Empty;

    /// <summary>
    /// 這一輪的對戰設定，原樣交給 JS 引擎（欄位見 judge-engine.js 的 createBattleSetup）
    /// </summary>
    public JsonElement Request { get; set; }
}

/// <summary>
/// 判定引擎回報的錯誤（例如劇本的數值不合法）
/// </summary>
sealed class EngineException(string message) : Exception(message);

/// <summary>
/// 用 node 執行 run-engine.mjs，呼叫網站的對戰模擬引擎（judge-engine.js）
/// </summary>
static class Engine
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// 依序模擬每一個對戰設定
    /// </summary>
    public static List<JsonElement> Simulate(IEnumerable<JsonElement> requests)
    {
        var done = Run(new { mode = "simulate", requests = requests.ToList() }, null);
        return [.. done.GetProperty("results").EnumerateArray()];
    }

    /// <summary>
    /// 用留言擲骰實際打一場；roll 收到留言文字，回傳擲完骰的文字
    /// </summary>
    public static JsonElement Play(JsonElement request, JsonElement simulated, Func<string, string> roll)
    {
        return Run(new { mode = "play", request, simulated }, roll).GetProperty("result");
    }

    /// <summary>
    /// 送出一個指令並處理引擎的回覆，直到完成
    /// </summary>
    private static JsonElement Run(object command, Func<string, string>? roll)
    {
        var script = Path.GetFullPath("run-engine.mjs");
        if (!File.Exists(script))
        {
            throw new EngineException($"找不到 {script}，請在 Tools/JudgeTrial 資料夾執行。");
        }

        var start = new ProcessStartInfo("node", [script])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = Process.Start(start) ?? throw new EngineException("無法執行 node，請確認已安裝 node 20 以上。");
        var errors = process.StandardError.ReadToEndAsync();
        process.StandardInput.WriteLine(JsonSerializer.Serialize(command, JsonOptions));
        process.StandardInput.Flush();
        while (process.StandardOutput.ReadLine() is { } line)
        {
            var message = JsonDocument.Parse(line).RootElement;
            switch (message.GetProperty("type").GetString())
            {
                case "roll" when roll is not null:
                    process.StandardInput.WriteLine(JsonSerializer.Serialize(new { text = roll(message.GetProperty("text").GetString()!) }, JsonOptions));
                    process.StandardInput.Flush();
                    break;
                case "done":
                    process.StandardInput.Close();
                    process.WaitForExit();
                    return message;
                case "error":
                    throw new EngineException(message.GetProperty("message").GetString() ?? "未知的錯誤");
                default:
                    throw new EngineException($"看不懂引擎的回覆：{line}");
            }
        }

        process.WaitForExit();
        throw new EngineException($"node 沒有回應：{errors.Result}");
    }
}
