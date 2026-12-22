#:property TargetFramework=net10.0
#:property PublishAot=false

// 開發維運排程報告（#271）：套件與弱點、master 健康檢查、待部署的 migration、分支清理。
// GitHub Actions 的 .github/workflows/ops-*.yml 每週執行，報告寫進 job summary 與固定的 issue「開發維運排程報告」：
// issue 內文是每份報告的最新結果，有要處理的事才另外留言（舊的留言下一次會刪掉）。
// 只讀取與產生報告：不修改檔案、不 commit、不推送、不連資料庫。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK 與已登入的 gh）：
//   dotnet run opsreport.cs -- packages      套件與弱點：NuGet（dotnet list package）與 libman.json 的前端函式庫
//   dotnet run opsreport.cs -- health        master 健康檢查：build、test、FormatCheck／FrontendLint 全庫檢查、AgentSkills check
//   dotnet run opsreport.cs -- migrations    上次套用 migration 的部署（deploy.yml 勾選 run_migration）之後新增的 migration
//   dotnet run opsreport.cs -- branches      已合併、可以刪除的遠端分支，以及超過 30 天沒有 commit 的未合併分支
//
// 選項：
//   --out <檔案>           報告另存成 Markdown
//   --post                 寫進 job summary（GITHUB_STEP_SUMMARY），更新 issue「開發維運排程報告」的內文（沒有開著的就建立一個），
//                          刪掉同一份報告之前的留言，有要處理的事才留言
//   --metrics <檔案>       health：把這次的數字存成 JSON，下次用 --previous 比較
//   --previous <檔案>      health：上次的數字（檔案不存在時當作第一次執行）
//
// 在本機執行時，health 會在目前的 checkout 跑 build 與 test；migrations 比較的是目前 checkout 的 migration；branches 會先 git fetch --prune。
// 結束代碼：0 報告產生完成（不論有沒有要處理的事，要處理的事寫在報告裡）；1 無法產生報告；2 用法錯誤。

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

Console.OutputEncoding = Encoding.UTF8;

const string IssueTitle = "開發維運排程報告";
const int FrameworkMajor = 10;
const int StaleDays = 30;

// 報告的指令與名稱，也是 issue 內文段落的順序
var reportTitles = new Dictionary<string, string>
{
    ["packages"] = "套件與弱點檢查",
    ["health"] = "master 健康檢查",
    ["migrations"] = "待部署 migration 提醒",
    ["branches"] = "分支清理報告",
};

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("用法：dotnet run opsreport.cs -- <packages | health | migrations | branches> [--out <檔案>] [--post] [--metrics <檔案>] [--previous <檔案>]");
    return args.Length == 0 ? 2 : 0;
}

if (FindRepoRoot() is not { } root)
{
    Console.Error.WriteLine("找不到 Involver.sln，請在儲存庫內執行。");
    return 2;
}

var today = DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd");
Report? report;
try
{
    report = args[0] switch
    {
        "packages" => await PackagesAsync(),
        "health" => Health(),
        "migrations" => Migrations(),
        "branches" => Branches(),
        _ => null,
    };
}
catch (OpsException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

if (report is null)
{
    Console.Error.WriteLine($"沒有「{args[0]}」這個報告，可用：packages、health、migrations、branches。");
    return 2;
}

var markdown = report.ToMarkdown(today);
Console.WriteLine(markdown);
if (Option("--out") is { } outPath)
{
    File.WriteAllText(outPath, markdown);
}

if (args.Contains("--post"))
{
    Post(report, markdown);
}

return 0;

// ── 1. 套件與弱點 ──────────────────────────────

async Task<Report> PackagesAsync()
{
    RunOrThrow(root, "dotnet", "restore", "Involver.sln");
    var vulnerableRows = ReadPackages(ListPackages("--vulnerable", "--include-transitive"));
    var outdatedRows = ReadPackages(ListPackages("--outdated"));
    var highestMinor = ReadPackages(ListPackages("--outdated", "--highest-minor"))
        .Where(p => !p.Transitive)
        .DistinctBy(p => (p.Project, p.Id))
        .ToDictionary(p => (p.Project, p.Id), p => p.Latest);

    // 弱點：同一個套件與版本合併成一列，列出受影響的專案
    var vulnerabilities = vulnerableRows
        .Where(p => p.Vulnerabilities.Count > 0)
        .GroupBy(p => (p.Id, p.Resolved))
        .Select(g => new Vulnerability(
            $"{g.Key.Id} {g.Key.Resolved}",
            g.SelectMany(p => p.Vulnerabilities).MaxBy(v => SeverityRank(v.Severity))!.Severity,
            string.Join("、", g.Select(p => p.Project).Distinct().Order()),
            string.Join(" ", g.SelectMany(p => p.Vulnerabilities).Select(v => v.Url).Distinct().Select(u => $"[{u.Split('/').Last()}]({u})"))
                + (g.All(p => p.Transitive) ? $"<br>轉移相依：`dotnet nuget why Involver.sln {g.Key.Id}` 找出來源" : "")))
        .ToList();

    // 可以升級：隨 .NET 發行的套件只升到 10.0.x，新的主版號要換 TargetFramework，不列入
    var upgrades = new List<Upgrade>();
    var frameworkHeld = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var group in outdatedRows.Where(p => !p.Transitive && p.Latest is not null).GroupBy(p => (p.Id, p.Resolved)))
    {
        var row = group.First();
        var latest = row.Latest!;
        if (IsFrameworkPackage(row.Id) && ParseVersion(latest).Major > FrameworkMajor)
        {
            frameworkHeld.Add(row.Id);
            if (highestMinor.GetValueOrDefault((row.Project, row.Id)) is not { } sameMajor || sameMajor == row.Resolved)
            {
                continue;
            }

            latest = sameMajor;
        }

        var kind = Classify(row.Resolved, latest);
        upgrades.Add(new Upgrade(kind, row.Id, row.Resolved, latest, string.Join("、", group.Select(p => p.Project).Distinct().Order()),
            kind == UpgradeKind.Major ? $"[release notes](https://www.nuget.org/packages/{row.Id}/{latest}#releasenotes-body-tab)，先確認 breaking changes" : ""));
    }

    // 前端函式庫：libman.json 沒有 outdated 指令，用 npm registry 的 latest（skill 也是用 npm view）
    using var http = new HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("involver-opsreport");
    var libraries = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "Involver", "libman.json"))).RootElement
        .GetProperty("libraries").EnumerateArray()
        .Select(l => l.GetProperty("library").GetString()!)
        .Select(l => (Name: l[..l.LastIndexOf('@')], Version: l[(l.LastIndexOf('@') + 1)..]))
        .ToList();
    var dependencies = new Dictionary<string, Dictionary<string, string>>();
    foreach (var (name, version) in libraries)
    {
        var meta = await GetJsonAsync(http, $"https://registry.npmjs.org/{EscapeNpmName(name)}/{version}");
        dependencies[name] = meta.TryGetProperty("dependencies", out var deps)
            ? deps.EnumerateObject().ToDictionary(d => d.Name, d => d.Value.GetString() ?? "")
            : [];
    }

    foreach (var (name, version) in libraries)
    {
        var tags = await GetJsonAsync(http, $"https://registry.npmjs.org/-/package/{EscapeNpmName(name)}/dist-tags");
        var latest = tags.GetProperty("latest").GetString()!;

        // 被其他函式庫相依的（例如 chart.js 帶入的 @kurkle/color）跟著那個函式庫的版本範圍，不單獨升級
        var parent = dependencies.FirstOrDefault(d => d.Value.ContainsKey(name));
        if (ParseVersion(latest) > ParseVersion(version) && parent.Key is null)
        {
            var kind = Classify(version, latest);
            var note = kind == UpgradeKind.Major ? $"[npm](https://www.npmjs.com/package/{name}/v/{latest})，先確認 breaking changes" : "";
            if (name == "bootstrap")
            {
                note += (note.Length > 0 ? "；" : "") + "AGENTS.md 的 Bootstrap 版本要一起改";
            }

            upgrades.Add(new Upgrade(kind, name, version, latest, "libman.json", note));
        }

        foreach (var advisory in GhJson("api", "-X", "GET", "advisories", "-f", "ecosystem=npm", "-f", $"affects={name}@{version}", "-f", "per_page=100").EnumerateArray())
        {
            var url = advisory.GetProperty("html_url").GetString()!;
            vulnerabilities.Add(new Vulnerability(
                $"{name} {version}",
                advisory.GetProperty("severity").GetString()!,
                "libman.json",
                $"[{advisory.GetProperty("ghsa_id").GetString()}]({url}) {advisory.GetProperty("summary").GetString()}"));
        }
    }

    // 要處理的事只有弱點與主版號（要評估 breaking changes）；修補版與次版號列在報告裡，但不急著處理、不留言通知
    var majors = upgrades.Count(u => u.Kind == UpgradeKind.Major);
    var needsAction = vulnerabilities.Count > 0 || majors > 0;
    var conclusion = vulnerabilities.Count > 0
        ? $"有 {vulnerabilities.Count} 個已知弱點要盡快處理" + (upgrades.Count > 0 ? $"，另有 {upgrades.Count} 個套件可以升級（{CountByKind(upgrades)}）" : "")
        : majors > 0
            ? $"沒有已知弱點；{majors} 個套件有新的主版號，要先評估 breaking changes（全部可升級：{CountByKind(upgrades)}）"
            : upgrades.Count > 0
                ? $"沒有已知弱點；{upgrades.Count} 個套件可以升級（{CountByKind(upgrades)}），不急"
                : "沒有已知弱點，套件都是最新版";
    var body = new StringBuilder();
    if (vulnerabilities.Count > 0)
    {
        body.AppendLine("#### 弱點（要盡快處理）");
        body.AppendLine("| 套件 | 嚴重度 | 專案 | 說明 |");
        body.AppendLine("|---|---|---|---|");
        foreach (var v in vulnerabilities.OrderByDescending(v => SeverityRank(v.Severity)))
        {
            body.AppendLine($"| {Cell(v.Package)} | {Cell(v.Severity)} | {Cell(v.Projects)} | {Cell(v.Details)} |");
        }

        body.AppendLine();
    }

    if (upgrades.Count > 0)
    {
        body.AppendLine("#### 可以升級");
        body.AppendLine("| 類別 | 套件 | 目前 → 最新 | 專案 | 備註 |");
        body.AppendLine("|---|---|---|---|---|");
        foreach (var u in upgrades.OrderBy(u => u.Kind).ThenBy(u => u.Id, StringComparer.OrdinalIgnoreCase))
        {
            body.AppendLine($"| {KindLabel(u.Kind)} | {Cell(u.Id)} | {u.Current} → {u.Latest} | {Cell(u.Projects)} | {Cell(u.Note)} |");
        }

        body.AppendLine();
    }

    if (body.Length > 0)
    {
        if (frameworkHeld.Count > 0)
        {
            body.AppendLine($"隨 .NET 發行的套件只升到 {FrameworkMajor}.0.x：有 {frameworkHeld.Count} 個套件的新主版號需要換 TargetFramework，不列入（升級 .NET 是另一個決定）。");
            body.AppendLine();
        }

        body.AppendLine("升級流程見 `.agents/skills/dependency-upgrade/SKILL.md`。");
    }

    return new Report(reportTitles["packages"], needsAction, conclusion, body.ToString());
}

JsonDocument ListPackages(params string[] options)
{
    var result = RunOrThrow(root, "dotnet", ["list", "Involver.sln", "package", .. options, "--format", "json"]);
    return JsonDocument.Parse(result.Output);
}

static List<PackageRow> ReadPackages(JsonDocument document)
{
    var rows = new List<PackageRow>();
    foreach (var project in document.RootElement.GetProperty("projects").EnumerateArray())
    {
        var projectName = Path.GetFileNameWithoutExtension(project.GetProperty("path").GetString()!);
        if (!project.TryGetProperty("frameworks", out var frameworks))
        {
            continue;
        }

        foreach (var framework in frameworks.EnumerateArray())
        {
            foreach (var (property, transitive) in new[] { ("topLevelPackages", false), ("transitivePackages", true) })
            {
                if (!framework.TryGetProperty(property, out var packages))
                {
                    continue;
                }

                foreach (var package in packages.EnumerateArray())
                {
                    var vulnerabilities = package.TryGetProperty("vulnerabilities", out var list)
                        ? list.EnumerateArray().Select(v => new Advisory(v.GetProperty("severity").GetString()!, v.GetProperty("advisoryurl").GetString()!)).ToList()
                        : [];
                    rows.Add(new PackageRow(
                        projectName,
                        package.GetProperty("id").GetString()!,
                        package.GetProperty("resolvedVersion").GetString()!,
                        package.TryGetProperty("latestVersion", out var latest) ? latest.GetString() : null,
                        transitive,
                        vulnerabilities));
                }
            }
        }
    }

    return rows;
}

// .NET 的主版號跟著 TargetFramework 走（dependency-upgrade skill）
static bool IsFrameworkPackage(string id) =>
    new[] { "Microsoft.AspNetCore.", "Microsoft.EntityFrameworkCore", "Microsoft.Extensions.", "System." }
        .Any(prefix => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

// 0.x 的次版號視同主版號（semver：0.x 的次版號變更可能不相容）
static UpgradeKind Classify(string current, string latest)
{
    var from = ParseVersion(current);
    var to = ParseVersion(latest);
    return from.Major != to.Major || (from.Major == 0 && from.Minor != to.Minor) ? UpgradeKind.Major
        : from.Minor != to.Minor ? UpgradeKind.Minor
        : UpgradeKind.Patch;
}

static Version ParseVersion(string text)
{
    var core = text.Split('-', '+')[0];
    var parts = core.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).Concat([0, 0]).Take(3).ToArray();
    return new Version(parts[0], parts[1], parts[2]);
}

static int SeverityRank(string severity) => severity.ToLowerInvariant() switch
{
    "critical" => 4,
    "high" => 3,
    "moderate" or "medium" => 2,
    "low" => 1,
    _ => 0,
};

static string KindLabel(UpgradeKind kind) => kind switch
{
    UpgradeKind.Patch => "修補版",
    UpgradeKind.Minor => "次版號",
    _ => "主版號",
};

static string CountByKind(List<Upgrade> upgrades) => string.Join("、", upgrades
    .GroupBy(u => u.Kind)
    .OrderBy(g => g.Key)
    .Select(g => $"{KindLabel(g.Key)} {g.Count()}"));

// scoped 套件（@kurkle/color）的 / 要編碼
static string EscapeNpmName(string name) => name.Replace("/", "%2f");

static async Task<JsonElement> GetJsonAsync(HttpClient http, string url)
{
    using var response = await http.GetAsync(url);
    if (!response.IsSuccessStatusCode)
    {
        throw new OpsException($"讀取 {url} 失敗：{(int)response.StatusCode}");
    }

    return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
}

// ── 2. master 健康檢查 ──────────────────────────────

Report Health()
{
    var previous = Option("--previous") is { } previousPath && File.Exists(previousPath)
        ? JsonSerializer.Deserialize<HealthMetrics>(File.ReadAllText(previousPath))
        : null;

    // build：-tl:off 讓輸出是一般的 console logger，同一個警告可能印很多次，依位置與訊息去重
    var build = Run(root, "dotnet", "build", "Involver.sln", "--no-incremental", "-tl:off", "-clp:NoSummary");
    var buildOutput = build.Output + build.Error;
    var warnings = Regex.Matches(buildOutput, @"^\s*(?<where>[^\r\n]*?)\s*:\s*warning\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<message>[^\r\n]*?)(?:\s+\[[^\]\r\n]+\])?\r?$", RegexOptions.Multiline)
        .Select(m => new Finding(NormalizePath(Regex.Replace(m.Groups["where"].Value, @"\(\d+,\d+(?:,\d+,\d+)?\)$", "")), m.Groups["code"].Value, $"{m.Groups["where"].Value}: {m.Groups["code"].Value}: {m.Groups["message"].Value}"))
        .DistinctBy(f => f.Message)
        .ToList();
    var buildErrors = Regex.Matches(buildOutput, @"^[^\r\n]*:\s*error\s+[A-Za-z]+\d+\s*:[^\r\n]*", RegexOptions.Multiline)
        .Select(m => m.Value.Trim())
        .Distinct()
        .ToList();

    // test：讀 trx，不依賴主控台輸出的語系
    var testTotal = 0;
    var failedTests = new List<string>();
    string? testProblem = null;
    if (build.ExitCode == 0)
    {
        var resultsDir = Directory.CreateTempSubdirectory("opsreport-trx-").FullName;
        try
        {
            var test = Run(root, "dotnet", "test", "Involver.sln", "--no-build", "--logger", "trx", "--results-directory", resultsDir);
            XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            var trxFiles = Directory.GetFiles(resultsDir, "*.trx", SearchOption.AllDirectories);
            foreach (var trx in trxFiles.Select(XDocument.Load))
            {
                testTotal += int.Parse(trx.Descendants(ns + "Counters").FirstOrDefault()?.Attribute("total")?.Value ?? "0");
                failedTests.AddRange(trx.Descendants(ns + "UnitTestResult")
                    .Where(r => r.Attribute("outcome")?.Value == "Failed")
                    .Select(r => $"{r.Attribute("testName")?.Value}：{FirstLine(r.Descendants(ns + "Message").FirstOrDefault()?.Value)}"));
            }

            if (test.ExitCode != 0 && failedTests.Count == 0)
            {
                testProblem = $"dotnet test 失敗（結束代碼 {test.ExitCode}），但沒有失敗的測試結果：{Tail(test.Output + test.Error, 5)}";
            }
        }
        finally
        {
            Directory.Delete(resultsDir, true);
        }
    }

    // 全庫的格式與前端規範檢查（CI 執行 FormatCheck 時只檢查 PR 改到的行）
    var format = RunTool("FormatCheck", "fmtcheck.cs", "--all");
    var frontend = RunTool("FrontendLint", "felint.cs", "--all");
    var skills = Run(Path.Combine(root, "Tools", "AgentSkills"), "dotnet", "run", "skills.cs", "--", "check");
    var skillProblems = skills.Output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith(".agents/")).ToList();
    var toolProblems = new List<string>();
    if (format.Problem is not null)
    {
        toolProblems.Add($"FormatCheck 無法執行：{format.Problem}");
    }

    if (frontend.Problem is not null)
    {
        toolProblems.Add($"FrontendLint 無法執行：{frontend.Problem}");
    }

    if (skills.ExitCode is not (0 or 1))
    {
        toolProblems.Add($"AgentSkills check 無法執行：{Tail(skills.Output + skills.Error, 5)}");
    }

    var metrics = new HealthMetrics
    {
        BuildSucceeded = build.ExitCode == 0,
        BuildWarnings = warnings.Count,
        TestsTotal = testTotal,
        TestsFailed = failedTests.Count,
        FormatIssues = format.Findings.Count,
        FrontendIssues = frontend.Findings.Count,
        SkillProblems = skillProblems.Count,
    };
    // 建置失敗時，警告與格式檢查的數字不完整：沿用上次的數字當下一次的比較基準，避免修好後誤報「增加」
    if (Option("--metrics") is { } metricsPath && (metrics.BuildSucceeded || previous is not null))
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(metricsPath))!);
        File.WriteAllText(metricsPath, JsonSerializer.Serialize(metrics.BuildSucceeded ? metrics : previous, new JsonSerializerOptions { WriteIndented = true }));
    }

    if (!metrics.BuildSucceeded)
    {
        previous = null; // 建置失敗時不顯示增減
    }

    // 要處理的事：失敗、skill 問題，以及和上次比增加的數量（既有的格式問題不算，避免每週都是同一份清單）
    var actions = new List<string>();
    if (!metrics.BuildSucceeded)
    {
        actions.Add("建置失敗");
    }

    if (failedTests.Count > 0)
    {
        actions.Add($"{failedTests.Count} 個測試失敗");
    }

    if (testProblem is not null)
    {
        actions.Add("測試無法執行");
    }

    if (skillProblems.Count > 0)
    {
        actions.Add($"{skillProblems.Count} 個 skill 檢查問題");
    }

    if (toolProblems.Count > 0)
    {
        actions.Add("檢查工具無法執行");
    }

    if (previous is not null)
    {
        foreach (var (label, now, before) in new[]
        {
            ("建置警告", metrics.BuildWarnings, previous.BuildWarnings),
            ("格式問題", metrics.FormatIssues, previous.FormatIssues),
            ("前端規範問題", metrics.FrontendIssues, previous.FrontendIssues),
        })
        {
            if (metrics.BuildSucceeded && now > before)
            {
                actions.Add($"{label}增加 {now - before} 個（{before} → {now}）");
            }
        }
    }

    var conclusion = actions.Count > 0
        ? string.Join("、", actions)
        : previous is null
            ? $"建置與 {testTotal} 個測試都通過（第一次執行，以這次的數字為比較基準）"
            : $"建置與 {testTotal} 個測試都通過，警告與規範問題沒有增加";

    var body = new StringBuilder();
    body.AppendLine(string.Join("、", new[]
    {
        $"建置警告 {metrics.BuildWarnings}{Delta(metrics.BuildWarnings, previous?.BuildWarnings)}",
        $"格式問題 {metrics.FormatIssues}{Delta(metrics.FormatIssues, previous?.FormatIssues)}",
        $"前端規範問題 {metrics.FrontendIssues}{Delta(metrics.FrontendIssues, previous?.FrontendIssues)}",
    }) + "。");
    body.AppendLine();
    if (buildErrors.Count > 0)
    {
        body.AppendLine("#### 建置錯誤");
        body.AppendLine("```");
        body.AppendLine(string.Join('\n', buildErrors.Take(30)));
        body.AppendLine("```");
    }

    AppendList(body, "失敗的測試", failedTests);
    AppendList(body, "測試無法執行", testProblem is null ? [] : [testProblem]);
    AppendList(body, "Skill 檢查（`cd Tools/AgentSkills && dotnet run skills.cs -- check`）", skillProblems);
    AppendList(body, "檢查工具", toolProblems);

    // 細節收合起來：每週都差不多，展開才看
    body.AppendLine("<details><summary>細節：警告與違規最多的地方</summary>");
    body.AppendLine();
    AppendTop(body, "建置警告（依代碼）", warnings.GroupBy(w => w.Rule));
    AppendTop(body, "建置警告最多的檔案", warnings.GroupBy(w => w.Path));
    AppendTop(body, "格式問題最多的檔案（`dotnet run fmtcheck.cs -- --all`）", format.Findings.GroupBy(f => f.Path));
    AppendTop(body, "前端規範問題最多的檔案（`dotnet run felint.cs -- --all`）", frontend.Findings.GroupBy(f => f.Path));
    AppendTop(body, "前端規範問題（依規則）", frontend.Findings.GroupBy(f => f.Rule));
    body.AppendLine("</details>");

    return new Report(reportTitles["health"], actions.Count > 0, conclusion, body.ToString());
}

ToolResult RunTool(string folder, string file, params string[] options)
{
    var result = Run(Path.Combine(root, "Tools", folder), "dotnet", ["run", file, "--", .. options]);
    var findings = Regex.Matches(result.Output, @"^(?<path>\S+?):(?<line>\d+)\s{2}(?<rule>\S+)\s{2}(?<message>.*)$", RegexOptions.Multiline)
        .Select(m => new Finding(m.Groups["path"].Value, m.Groups["rule"].Value, m.Groups["message"].Value.TrimEnd()))
        .ToList();
    var problem = result.ExitCode is 0 or 1 ? null : Tail(result.Output + result.Error, 5);
    return new ToolResult(findings, problem);
}

static string Delta(int now, int? before) => before is not { } b ? "" : now == b ? "（持平）" : $"（{(now > b ? "+" : "")}{now - b}）";

static void AppendList(StringBuilder body, string title, List<string> items)
{
    if (items.Count == 0)
    {
        return;
    }

    body.AppendLine($"#### {title}");
    foreach (var item in items.Take(30))
    {
        body.AppendLine($"- {item}");
    }

    if (items.Count > 30)
    {
        body.AppendLine($"- …另外 {items.Count - 30} 項");
    }

    body.AppendLine();
}

static void AppendTop(StringBuilder body, string title, IEnumerable<IGrouping<string, Finding>> groups)
{
    var top = groups.OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(10).ToList();
    if (top.Count == 0)
    {
        return;
    }

    body.AppendLine($"**{title}**");
    body.AppendLine();
    foreach (var group in top)
    {
        body.AppendLine($"- `{group.Key}`：{group.Count()}");
    }

    body.AppendLine();
}

string NormalizePath(string path)
{
    var normalized = path.Replace('\\', '/');
    var rootPrefix = root.Replace('\\', '/').TrimEnd('/') + "/";
    return normalized.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) ? normalized[rootPrefix.Length..] : normalized;
}

// ── 3. 待部署的 migration ──────────────────────────────

Report Migrations()
{
    // 上次成功、而且有勾 run_migration 的部署：Generate migration SQL 這個步驟有執行（名稱要和 deploy.yml 一致），或留下 migration-sql artifact
    DeployRun? deployed = null;
    foreach (var run in GhJson("run", "list", "--workflow", "deploy.yml", "--status", "success", "--limit", "50", "--json", "databaseId,headSha,createdAt,url").EnumerateArray())
    {
        var id = run.GetProperty("databaseId").GetInt64();
        var ranMigration = GhJson("api", $"repos/{{owner}}/{{repo}}/actions/runs/{id}/jobs").GetProperty("jobs").EnumerateArray()
            .SelectMany(j => j.GetProperty("steps").EnumerateArray())
            .Any(s => s.GetProperty("name").GetString() == "Generate migration SQL" && s.GetProperty("conclusion").GetString() == "success")
            || GhJson("api", $"repos/{{owner}}/{{repo}}/actions/runs/{id}/artifacts").GetProperty("artifacts").EnumerateArray()
                .Any(a => a.GetProperty("name").GetString() == "migration-sql");
        if (ranMigration)
        {
            deployed = new DeployRun(run.GetProperty("headSha").GetString()!, run.GetProperty("createdAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd"), run.GetProperty("url").GetString()!);
            break;
        }
    }

    if (deployed is null)
    {
        return new Report(reportTitles["migrations"], true, "找不到套用過 migration 的部署紀錄（最近 50 次成功的 Deploy to production 都沒有勾 run_migration），無法判斷哪些 migration 還沒部署", "");
    }

    if (Run(root, "git", "cat-file", "-e", $"{deployed.Sha}^{{commit}}").ExitCode != 0)
    {
        throw new OpsException($"找不到部署的 commit {deployed.Sha}，請先 git fetch（Actions 要用 fetch-depth: 0）。");
    }

    const string MigrationsDir = "DataAccess/Migrations";
    var pattern = new Regex(@"^\d{14}_[^.]+\.cs$");
    var deployedMigrations = RunOrThrow(root, "git", "ls-tree", "--name-only", deployed.Sha, $"{MigrationsDir}/").Output
        .Split('\n').Select(l => l.Trim().Split('/').Last()).Where(f => pattern.IsMatch(f)).ToHashSet();
    var pending = Directory.GetFiles(Path.Combine(root, MigrationsDir), "*.cs").Select(Path.GetFileName).OfType<string>()
        .Where(f => pattern.IsMatch(f)).Where(f => !deployedMigrations.Contains(f)).Order().ToList();

    var baseNote = $"比較基準：上次套用 migration 的部署（{deployed.Date}，commit `{deployed.Sha[..7]}`，[執行紀錄]({deployed.Url})）";
    if (pending.Count == 0)
    {
        return new Report(reportTitles["migrations"], false, "沒有待部署的 migration", baseNote);
    }

    // 手寫 SQL 的 EXEC 包裝：沿用 MigrationCheck 的靜態檢查（不連資料庫）
    var check = Run(Path.Combine(root, "Tools", "MigrationCheck"), "dotnet", "run", "migcheck.cs", "--", "--static", "--since", deployed.Sha);
    var unwrapped = check.Output.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("沒有用 EXEC 包住")).ToList();

    var body = new StringBuilder();
    body.AppendLine("| Migration | 加入日期 |");
    body.AppendLine("|---|---|");
    foreach (var file in pending)
    {
        var added = Run(root, "git", "log", "-1", "--format=%cs", "--diff-filter=A", "--", $"{MigrationsDir}/{file}").Output.Trim();
        body.AppendLine($"| `{Path.GetFileNameWithoutExtension(file)}` | {added} |");
    }

    body.AppendLine();
    if (check.ExitCode is not (0 or 1))
    {
        body.AppendLine($"⚠️ MigrationCheck 的靜態檢查無法執行：{Cell(Tail(check.Output + check.Error, 3))}");
    }
    else if (unwrapped.Count > 0)
    {
        body.AppendLine("#### 手寫 SQL 沒有包 EXEC（部署會失敗，見 `ef-migration` skill）");
        foreach (var line in unwrapped)
        {
            body.AppendLine($"- {line}");
        }
    }
    else
    {
        body.AppendLine("手寫 SQL 都有包 `EXEC(N'...')`。");
    }

    body.AppendLine();
    body.AppendLine("部署前：");
    body.AppendLine("1. 在本機執行 `cd Tools/MigrationCheck` 與 `dotnet run migcheck.cs`，模擬正式環境的 idempotent script");
    body.AppendLine("2. 執行 Deploy to production 時勾選 `run_migration`");
    body.AppendLine();
    body.AppendLine(baseNote);

    var conclusion = $"有 {pending.Count} 個 migration 還沒部署到正式環境" + (unwrapped.Count > 0 ? $"，其中 {unwrapped.Count} 處手寫 SQL 沒有包 EXEC" : "");
    return new Report(reportTitles["migrations"], true, conclusion, body.ToString());
}

// ── 4. 分支清理 ──────────────────────────────

Report Branches()
{
    RunOrThrow(root, "git", "fetch", "--prune", "--quiet", "origin");
    var repo = GhJson("repo", "view", "--json", "defaultBranchRef,deleteBranchOnMerge");
    var defaultBranch = repo.GetProperty("defaultBranchRef").GetProperty("name").GetString()!;
    var autoDelete = repo.GetProperty("deleteBranchOnMerge").GetBoolean();
    var pullRequests = GhJson("pr", "list", "--state", "all", "--limit", "1000", "--json", "number,state,headRefName,headRefOid,isCrossRepository,url")
        .EnumerateArray()
        .Where(p => !p.GetProperty("isCrossRepository").GetBoolean())
        .Select(p => new PullRequest(p.GetProperty("number").GetInt32(), p.GetProperty("state").GetString()!, p.GetProperty("headRefName").GetString()!, p.GetProperty("headRefOid").GetString()!, p.GetProperty("url").GetString()!))
        .ToLookup(p => p.Branch);

    var deletable = new List<(string Name, string Date, string Note)>();
    var stale = new List<(string Name, string Date, int Days, string Note)>();
    var branchCount = 0;
    foreach (var line in RunOrThrow(root, "git", "for-each-ref", "--format=%(refname:lstrip=3)%09%(objectname)%09%(committerdate:iso-strict)", "refs/remotes/origin").Output.Split('\n'))
    {
        var parts = line.Trim().Split('\t');
        if (parts.Length != 3 || parts[0] is "HEAD" || parts[0] == defaultBranch)
        {
            continue;
        }

        branchCount++;
        var (name, sha, committed) = (parts[0], parts[1], DateTimeOffset.Parse(parts[2]));
        var date = committed.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd");
        var days = (int)(DateTimeOffset.UtcNow - committed).TotalDays;
        var prs = pullRequests[name].OrderByDescending(p => p.Number).ToList();
        var open = prs.FirstOrDefault(p => p.State == "OPEN");

        // 已合併：commit 都在 master 裡（一般合併），或 squash 合併的 PR 的 head 就是這個分支目前的 commit
        var mergedPr = prs.FirstOrDefault(p => p.State == "MERGED" && p.HeadSha == sha);
        var inDefault = Run(root, "git", "merge-base", "--is-ancestor", sha, $"origin/{defaultBranch}").ExitCode == 0;
        if (open is null && (mergedPr is not null || inDefault))
        {
            deletable.Add((name, date, mergedPr is not null ? $"[#{mergedPr.Number}]({mergedPr.Url})" : $"commit 都已在 {defaultBranch}"));
        }
        else if (days > StaleDays)
        {
            var latest = prs.FirstOrDefault();
            var note = open is not null ? $"[#{open.Number}]({open.Url}) 還開著"
                : latest is null ? "沒有 PR"
                : latest.State == "MERGED" ? $"[#{latest.Number}]({latest.Url}) 合併後還有新的 commit"
                : $"[#{latest.Number}]({latest.Url}) 已關閉、沒有合併";
            stale.Add((name, date, days, note));
        }
    }

    if (deletable.Count == 0 && stale.Count == 0)
    {
        return new Report(reportTitles["branches"], false, $"沒有可以刪除或太久沒更新的分支（共 {branchCount} 個遠端分支）", "");
    }

    var body = new StringBuilder();
    if (deletable.Count > 0)
    {
        body.AppendLine($"#### 已合併、可以刪除（{deletable.Count}）");
        body.AppendLine("| 分支 | 最後 commit | 合併 |");
        body.AppendLine("|---|---|---|");
        foreach (var branch in deletable.OrderBy(b => b.Date))
        {
            body.AppendLine($"| `{branch.Name}` | {branch.Date} | {branch.Note} |");
        }

        body.AppendLine();
        body.AppendLine("確認後在本機刪除：");
        body.AppendLine("```");
        body.AppendLine($"git push origin --delete {string.Join(' ', deletable.OrderBy(b => b.Date).Select(b => b.Name))}");
        body.AppendLine("```");
        if (!autoDelete)
        {
            body.AppendLine("也可以在 Settings → General 勾選「Automatically delete head branches」，PR 合併後自動刪除分支。");
        }

        body.AppendLine();
    }

    if (stale.Count > 0)
    {
        body.AppendLine($"#### 超過 {StaleDays} 天沒有 commit 的未合併分支（{stale.Count}）");
        body.AppendLine("| 分支 | 最後 commit | 天數 | 狀態 |");
        body.AppendLine("|---|---|---|---|");
        foreach (var branch in stale.OrderByDescending(b => b.Days))
        {
            body.AppendLine($"| `{branch.Name}` | {branch.Date} | {branch.Days} | {branch.Note} |");
        }

        body.AppendLine();
        body.AppendLine("刪除前確認沒有還要用的 commit。");
    }

    var conclusion = string.Join("；", new[]
    {
        deletable.Count > 0 ? $"{deletable.Count} 個分支已合併、可以刪除" : null,
        stale.Count > 0 ? $"{stale.Count} 個未合併的分支超過 {StaleDays} 天沒有 commit" : null,
    }.OfType<string>());
    return new Report(reportTitles["branches"], true, conclusion, body.ToString());
}

// ── 發布：job summary 與固定的 issue ──────────────────────────────

// issue 只保留最新狀態：內文是四份報告的最新結果（編輯不會寄通知）；有要處理的事才另外留言（會寄通知），
// 下一次同一份報告執行時刪掉那則留言，所以留言區只剩還沒處理的事。
void Post(Report report, string markdown)
{
    if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
    {
        File.AppendAllText(summary, markdown + Environment.NewLine);
    }

    var footer = Environment.GetEnvironmentVariable("GITHUB_RUN_ID") is { Length: > 0 } runId
        ? $"\n\n<sub>[執行紀錄]({Environment.GetEnvironmentVariable("GITHUB_SERVER_URL")}/{Environment.GetEnvironmentVariable("GITHUB_REPOSITORY")}/actions/runs/{runId})</sub>"
        : "";
    var issue = GhJson("issue", "list", "--state", "open", "--search", $"{IssueTitle} in:title", "--json", "number,title", "--limit", "20")
        .EnumerateArray()
        .Where(i => i.GetProperty("title").GetString() == IssueTitle)
        .Select(i => i.GetProperty("number").GetInt32())
        .DefaultIfEmpty(0)
        .Min();
    var bodyFile = Path.GetTempFileName();
    try
    {
        if (issue == 0)
        {
            File.WriteAllText(bodyFile, BuildIssueBody("", args[0], ""));
            var created = RunOrThrow(root, "gh", "issue", "create", "--title", IssueTitle, "--body-file", bodyFile).Output.Trim();
            issue = int.Parse(created.Split('/').Last());
            Console.WriteLine($"已建立 issue #{issue}");
        }

        // 1. 內文：只換掉這份報告的段落（issue 內文上限 65536 字元，四份報告各留 15000）
        var current = GhJson("issue", "view", issue.ToString(), "--json", "body").GetProperty("body").GetString() ?? "";
        var section = (markdown.Length > 15000 ? Truncate(markdown, 15000) : markdown) + footer;
        File.WriteAllText(bodyFile, BuildIssueBody(current, args[0], section));
        RunOrThrow(root, "gh", "issue", "edit", issue.ToString(), "--body-file", bodyFile);
        Console.WriteLine($"已更新 issue #{issue} 的內文");

        // 2. 刪掉這份報告之前的留言：以「### 報告名稱（」開頭辨識，改版前每週留的報告也會一併清掉
        var heading = $"### {report.Title}（";
        var oldComments = RunOrThrow(root, "gh", "api", "--paginate", $"repos/{{owner}}/{{repo}}/issues/{issue}/comments",
            "--jq", $".[] | select(.body | startswith(\"{heading}\")) | .id").Output
            .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        foreach (var id in oldComments)
        {
            RunOrThrow(root, "gh", "api", "-X", "DELETE", $"repos/{{owner}}/{{repo}}/issues/comments/{id}");
        }

        if (oldComments.Count > 0)
        {
            Console.WriteLine($"已刪除 {oldComments.Count} 則之前的「{report.Title}」留言");
        }

        // 3. 有要處理的事才留言（issue 留言上限 65536 字元）
        if (report.NeedsAction)
        {
            File.WriteAllText(bodyFile, (markdown.Length > 60000 ? Truncate(markdown, 60000) : markdown) + footer);
            RunOrThrow(root, "gh", "issue", "comment", issue.ToString(), "--body-file", bodyFile);
            Console.WriteLine($"有要處理的事，已留言到 issue #{issue}");
        }
    }
    finally
    {
        File.Delete(bodyFile);
    }
}

// issue 內文：說明＋四份報告的段落（以 HTML 註解標記範圍），換掉 key 的段落，其他沿用目前的內容
string BuildIssueBody(string current, string key, string section)
{
    var parts = reportTitles.Keys.ToDictionary(k => k, k =>
    {
        var match = Regex.Match(current, $@"<!-- ops:{k} -->\s*(.*?)\s*<!-- /ops:{k} -->", RegexOptions.Singleline);
        return match.Success ? match.Groups[1].Value.Replace("\r\n", "\n") : $"### {reportTitles[k]}\n尚未執行";
    });
    if (section.Length > 0)
    {
        parts[key] = section.Replace("\r\n", "\n").Trim();
    }

    var header = """
        `.github/workflows/ops-*.yml` 每週更新這裡的開發維運報告（#271）。下面是每份報告的最新結果；有要處理的事時才會另外留言（會寄通知），下一次同一份報告執行時會刪掉那則留言，所以留言區只剩還沒處理的事。

        報告只列出要處理的事，不會修改程式碼或分支。請不要關閉這個 issue，關閉後下一次排程會再建立一個新的。手動執行時請一個一個跑，同時執行可能互相覆蓋內文。
        """;
    return header + "\n\n" + string.Join("\n\n---\n\n", reportTitles.Keys.Select(k => $"<!-- ops:{k} -->\n{parts[k]}\n<!-- /ops:{k} -->")) + "\n";
}

// 在行尾截斷，補上沒有關閉的 ``` 與 </details>，避免後面的內容（執行紀錄連結）被吃掉
static string Truncate(string markdown, int maxLength)
{
    var cut = markdown[..maxLength];
    cut = cut[..Math.Max(0, cut.LastIndexOf('\n'))];
    var text = new StringBuilder(cut);
    text.AppendLine();
    if (Regex.Matches(cut, "^```", RegexOptions.Multiline).Count % 2 == 1)
    {
        text.AppendLine("```");
    }

    if (Regex.Matches(cut, "<details>").Count > Regex.Matches(cut, "</details>").Count)
    {
        text.AppendLine("</details>");
    }

    text.AppendLine();
    text.Append("…內容太長已截斷，完整報告見執行紀錄的 job summary。");
    return text.ToString();
}

// ── 共用 ──────────────────────────────

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

JsonElement GhJson(params string[] arguments) => JsonDocument.Parse(RunOrThrow(root, "gh", arguments).Output).RootElement;

static ProcessResult RunOrThrow(string workingDirectory, string fileName, params string[] arguments)
{
    var result = Run(workingDirectory, fileName, arguments);
    return result.ExitCode == 0
        ? result
        : throw new OpsException($"{fileName} {string.Join(' ', arguments)} 失敗（結束代碼 {result.ExitCode}）：{Environment.NewLine}{Tail(result.Output + result.Error, 10)}");
}

static ProcessResult Run(string workingDirectory, string fileName, params string[] arguments)
{
    var info = new ProcessStartInfo(fileName)
    {
        WorkingDirectory = workingDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };
    foreach (var argument in arguments)
    {
        info.ArgumentList.Add(argument);
    }

    using var process = Process.Start(info)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    return new ProcessResult(process.ExitCode, stdout.Result, stderr.Result);
}

static string Tail(string text, int lines) => string.Join(" / ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(lines));

static string FirstLine(string? text) => text?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";

// Markdown 表格的儲存格不能有 | 與換行
static string Cell(string text) => text.Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");

static string? FindRepoRoot()
{
    for (var dir = new DirectoryInfo(Environment.CurrentDirectory); dir is not null; dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Involver.sln")))
        {
            return dir.FullName;
        }
    }

    return null;
}

/// <summary>
/// 一份報告：開頭是結論，沒有要處理的事時只有一行
/// </summary>
/// <param name="Title">報告名稱</param>
/// <param name="NeedsAction">是否有要處理的事</param>
/// <param name="Conclusion">結論（一句話）</param>
/// <param name="Body">細節（Markdown）</param>
record Report(string Title, bool NeedsAction, string Conclusion, string Body)
{
    /// <summary>
    /// 轉成 Markdown：標題、結論、細節
    /// </summary>
    /// <param name="date">報告日期（台灣時間）</param>
    /// <returns>Markdown 文字</returns>
    public string ToMarkdown(string date) =>
        $"### {Title}（{date}）{Environment.NewLine}{(NeedsAction ? "⚠️" : "✅")} **{Conclusion}**{Environment.NewLine}"
        + (Body.Length > 0 ? $"{Environment.NewLine}{Body.TrimEnd()}{Environment.NewLine}" : "");
}

/// <summary>
/// dotnet list package 的一列
/// </summary>
/// <param name="Project">專案名稱</param>
/// <param name="Id">套件 ID</param>
/// <param name="Resolved">目前解析的版本</param>
/// <param name="Latest">最新版本（--outdated 才有）</param>
/// <param name="Transitive">是否為轉移相依</param>
/// <param name="Vulnerabilities">已知弱點（--vulnerable 才有）</param>
record PackageRow(string Project, string Id, string Resolved, string? Latest, bool Transitive, List<Advisory> Vulnerabilities);

/// <summary>
/// 一個弱點公告
/// </summary>
/// <param name="Severity">嚴重度</param>
/// <param name="Url">公告網址</param>
record Advisory(string Severity, string Url);

/// <summary>
/// 報告裡的一列弱點
/// </summary>
/// <param name="Package">套件與版本</param>
/// <param name="Severity">最高的嚴重度</param>
/// <param name="Projects">受影響的專案</param>
/// <param name="Details">公告連結與處理方式</param>
record Vulnerability(string Package, string Severity, string Projects, string Details);

/// <summary>
/// 升級的類別，依處理的優先順序排列
/// </summary>
enum UpgradeKind
{
    /// <summary>修補版</summary>
    Patch,

    /// <summary>次版號</summary>
    Minor,

    /// <summary>主版號（要先確認 breaking changes）</summary>
    Major,
}

/// <summary>
/// 報告裡的一列可升級套件
/// </summary>
/// <param name="Kind">升級類別</param>
/// <param name="Id">套件名稱</param>
/// <param name="Current">目前版本</param>
/// <param name="Latest">建議升到的版本</param>
/// <param name="Projects">用到的專案（前端函式庫是 libman.json）</param>
/// <param name="Note">備註</param>
record Upgrade(UpgradeKind Kind, string Id, string Current, string Latest, string Projects, string Note);

/// <summary>
/// 健康檢查的數字，存成 JSON 給下一次比較
/// </summary>
class HealthMetrics
{
    /// <summary>建置是否成功</summary>
    public bool BuildSucceeded { get; set; }

    /// <summary>建置警告數（去重後）</summary>
    public int BuildWarnings { get; set; }

    /// <summary>測試總數</summary>
    public int TestsTotal { get; set; }

    /// <summary>失敗的測試數</summary>
    public int TestsFailed { get; set; }

    /// <summary>FormatCheck --all 的問題數</summary>
    public int FormatIssues { get; set; }

    /// <summary>FrontendLint --all 的問題數</summary>
    public int FrontendIssues { get; set; }

    /// <summary>AgentSkills check 的問題數</summary>
    public int SkillProblems { get; set; }
}

/// <summary>
/// 檢查工具回報的一個問題
/// </summary>
/// <param name="Path">檔案路徑</param>
/// <param name="Rule">規則或警告代碼</param>
/// <param name="Message">訊息</param>
record Finding(string Path, string Rule, string Message);

/// <summary>
/// 檢查工具的執行結果
/// </summary>
/// <param name="Findings">找到的問題</param>
/// <param name="Problem">工具本身無法執行時的訊息</param>
record ToolResult(List<Finding> Findings, string? Problem);

/// <summary>
/// 套用過 migration 的部署
/// </summary>
/// <param name="Sha">部署的 commit</param>
/// <param name="Date">部署日期（台灣時間）</param>
/// <param name="Url">執行紀錄網址</param>
record DeployRun(string Sha, string Date, string Url);

/// <summary>
/// 分支對應的 PR
/// </summary>
/// <param name="Number">PR 編號</param>
/// <param name="State">OPEN、CLOSED 或 MERGED</param>
/// <param name="Branch">head 分支名稱</param>
/// <param name="HeadSha">PR 的 head commit</param>
/// <param name="Url">PR 網址</param>
record PullRequest(int Number, string State, string Branch, string HeadSha, string Url);

/// <summary>
/// 外部指令的結果
/// </summary>
/// <param name="ExitCode">結束代碼</param>
/// <param name="Output">標準輸出</param>
/// <param name="Error">標準錯誤</param>
record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>
/// 無法產生報告的錯誤（結束代碼 1）
/// </summary>
/// <param name="message">錯誤訊息</param>
class OpsException(string message) : Exception(message);
