#:property TargetFramework=net10.0
#:property PublishAot=false

// 部署前檢查：比較上次部署（deploy.yml 成功的執行）到這次要部署的 commit，列出 Deploy to production 要勾哪些選項、
// 新增的 migration、部署相關檔案（infra、workflow、Program.cs、appsettings、Dockerfile、csproj）的變更，
// 以及新增的設定 key 在 Azure（App Service、Function App、Key Vault）上有沒有設定。給 deploy-check skill 用，人也可以直接看。
// 只讀取：不修改檔案、不 commit、不連資料庫；Azure 只列出設定的名稱，不讀取值。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK、已登入的 gh；比對 Azure 需要已登入的 az）：
//   dotnet run deploycheck.cs                       比較 origin/master 與上次部署
//   dotnet run deploycheck.cs -- --target <ref>     改用其他要部署的 commit 或分支
//   dotnet run deploycheck.cs -- --no-azure         不比對 Azure 上的設定
//   dotnet run deploycheck.cs -- --no-fetch         不先 git fetch origin
//   dotnet run deploycheck.cs -- --out <檔案>       報告另存成 Markdown
//
// 「上次部署」分開找：網站看 Deploy web app 步驟、排程看 Deploy Functions 步驟、migration 看 Apply migration 步驟，
// 各自取最近一次成功的執行，因為三者可以分開勾選。
// 結束代碼：0 沒有要先處理的事；1 有要先處理或確認的事（寫在報告開頭），或無法產生報告；2 用法錯誤。

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

Console.OutputEncoding = Encoding.UTF8;

const string MigrationsDir = "DataAccess/Migrations";
string[] webPaths = ["Involver/", "DataAccess/"];
string[] functionPaths = ["InvolverRoutineWork/", "DataAccess/"];

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("用法：dotnet run deploycheck.cs -- [--target <ref>] [--no-azure] [--no-fetch] [--out <檔案>]");
    return 0;
}

var known = new[] { "--target", "--no-azure", "--no-fetch", "--out" };
var unknown = args.Where((a, i) => a.StartsWith("--") && !known.Contains(a)).ToList();
if (unknown.Count > 0 || (args.Contains("--target") && Option("--target") is null) || (args.Contains("--out") && Option("--out") is null))
{
    Console.Error.WriteLine($"用法錯誤{(unknown.Count > 0 ? $"：不認得 {string.Join("、", unknown)}" : "：--target 與 --out 後面要接值")}。用 --help 查看用法。");
    return 2;
}

if (FindRepoRoot() is not { } root)
{
    Console.Error.WriteLine("找不到 Involver.sln，請在儲存庫內執行。");
    return 2;
}

try
{
    var (markdown, needsAction) = BuildReport();
    Console.WriteLine(markdown);
    if (Option("--out") is { } outPath)
    {
        File.WriteAllText(outPath, markdown, new UTF8Encoding(false));
        Console.Error.WriteLine($"報告已存到 {Path.GetFullPath(outPath)}");
    }

    return needsAction ? 1 : 0;
}
catch (CheckException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"無法寫入報告檔：{ex.Message}");
    return 1;
}

(string Markdown, bool NeedsAction) BuildReport()
{
    if (!args.Contains("--no-fetch"))
    {
        RunOrThrow(root, "git", "fetch", "--quiet", "origin");
    }

    var targetRef = Option("--target") ?? "origin/master";
    var target = RunOrThrow(root, "git", "rev-parse", "--verify", $"{targetRef}^{{commit}}").Output.Trim();
    var (web, functions, migration) = FindLastDeploys();
    foreach (var run in new[] { web, functions, migration }.OfType<DeployRun>())
    {
        if (Run(root, "git", "cat-file", "-e", $"{run.Sha}^{{commit}}").ExitCode != 0)
        {
            throw new CheckException($"找不到部署的 commit {run.Sha}，請先 git fetch origin。");
        }
    }

    var actions = new List<string>();
    var notes = new List<string>();
    var body = new StringBuilder();
    foreach (var (run, step) in new[] { (web, "Deploy web app"), (functions, "Deploy Functions"), (migration, "Apply migration") })
    {
        if (run is null)
        {
            notes.Add($"最近 50 次成功的部署都沒有成功的「{step}」步驟，比較基準當成從頭開始。deploy.yml 改了步驟名稱時，要同步改 DeployCheck 的 FindLastDeploys");
        }
    }

    // ── 1. 部署選項 ──
    var webFiles = ChangedFiles(web?.Sha, target).Where(f => webPaths.Any(f.StartsWith)).ToList();
    var functionFiles = ChangedFiles(functions?.Sha, target).Where(f => functionPaths.Any(f.StartsWith)).ToList();
    var deployedMigrations = migration is null ? [] : ListMigrations(migration.Sha);
    var pendingMigrations = ListMigrations(target).Except(deployedMigrations).Order().ToList();

    body.AppendLine("## 部署選項");
    body.AppendLine();
    body.AppendLine("| 選項 | 建議 | 依據 | 比較基準（上次部署） |");
    body.AppendLine("|---|---|---|---|");
    body.AppendLine($"| `run_migration` | {YesNo(pendingMigrations.Count > 0)} | {(pendingMigrations.Count > 0 ? $"{pendingMigrations.Count} 個新的 migration" : "沒有新的 migration")} | {Describe(migration)} |");
    body.AppendLine($"| `deploy_web` | {YesNo(webFiles.Count > 0)} | {(webFiles.Count > 0 ? $"`Involver/`、`DataAccess/` 有 {webFiles.Count} 個檔案變更" : "網站與 DataAccess 沒有變更")} | {Describe(web)} |");
    body.AppendLine($"| `deploy_functions` | {YesNo(functionFiles.Count > 0)} | {(functionFiles.Count > 0 ? $"`InvolverRoutineWork/`、`DataAccess/` 有 {functionFiles.Count} 個檔案變更" : "排程與 DataAccess 沒有變更")} | {Describe(functions)} |");
    body.AppendLine();
    if (pendingMigrations.Count > 0 && webFiles.Count == 0)
    {
        notes.Add("有新的 migration 但網站沒有變更，確認 migration 是不是已經被別的方式套用過");
    }

    // ── 2. 這次包含的 commit ──
    var since = new[] { web, functions, migration }.OfType<DeployRun>().MinBy(r => r.CreatedAt);
    var commits = RunOrThrow(root, "git", "log", "--format=%h%x09%cs%x09%s", since is null ? target : $"{since.Sha}..{target}").Output
        .Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    body.AppendLine($"## 這次包含的 commit（{commits.Count}）");
    body.AppendLine();
    body.AppendLine(since is null ? "找不到任何部署紀錄，列出全部 commit。" : $"從最舊的比較基準 `{since.Sha[..7]}`（{since.Date}）開始。");
    body.AppendLine();
    foreach (var parts in commits.Take(100).Select(c => c.Split('\t', 3)))
    {
        body.AppendLine($"- `{parts[0]}` {parts[1]} {parts[2]}");
    }

    if (commits.Count > 100)
    {
        body.AppendLine($"- ……另外 {commits.Count - 100} 個");
    }

    body.AppendLine();

    // ── 3. Migration ──
    body.AppendLine("## Migration");
    body.AppendLine();
    if (pendingMigrations.Count == 0)
    {
        body.AppendLine("沒有新的 migration。");
    }
    else
    {
        var previous = deployedMigrations.Order().LastOrDefault();
        body.AppendLine($"正式資料庫目前應該停在 `{previous ?? "（找不到套用 migration 的部署紀錄）"}`。");
        body.AppendLine();
        body.AppendLine("| Migration | 需要注意的操作 |");
        body.AppendLine("|---|---|");
        var hasRawSql = false;
        foreach (var name in pendingMigrations)
        {
            var source = RunOrThrow(root, "git", "show", $"{target}:{MigrationsDir}/{name}.cs").Output;
            var up = source.Split("protected override void Down")[0];
            var risky = FindOperationsToReview(up);
            hasRawSql |= risky.Contains("Sql");
            body.AppendLine($"| `{name}` | {(risky.Count == 0 ? "只有新增（表、欄位、索引）" : string.Join("、", risky.Select(r => $"`{r}`")))} |");
        }

        body.AppendLine();
        body.AppendLine("部署前在本機模擬正式資料庫（本機 HEAD 要是這次要部署的 commit）：");
        body.AppendLine("```");
        body.AppendLine("cd Tools/MigrationCheck");
        body.AppendLine(previous is null ? "dotnet run migcheck.cs" : $"dotnet run migcheck.cs -- --from {previous}");
        body.AppendLine("```");
        actions.Add($"跑 `Tools/MigrationCheck`{(previous is null ? "" : $"（`--from {previous}`）")}，部署時勾 `run_migration`{(hasRawSql ? "；有手寫 SQL，確認都包了 `EXEC(N'...')`" : "")}");
    }

    body.AppendLine();

    // ── 4. 部署相關檔案 ──
    var deployFiles = DiffNumstat(since?.Sha, target)
        .Select(d => (d.Path, d.Added, d.Deleted, Note: DeployNote(d.Path)))
        .Where(d => d.Note is not null)
        .ToList();
    body.AppendLine("## 部署相關檔案的變更");
    body.AppendLine();
    if (since is null)
    {
        body.AppendLine("找不到任何部署紀錄，無法比較。");
        actions.Add("找不到上次部署的紀錄：自己讀 `infra/`、`deploy.yml`、`Program.cs`、`appsettings.json` 的近期變更");
    }
    else if (deployFiles.Count == 0)
    {
        body.AppendLine("沒有變更。");
    }
    else
    {
        body.AppendLine("| 檔案 | +/- | 要做什麼 |");
        body.AppendLine("|---|---|---|");
        foreach (var file in deployFiles)
        {
            body.AppendLine($"| `{file.Path}` | +{file.Added} -{file.Deleted} | {file.Note} |");
        }

        if (deployFiles.Any(f => f.Path.StartsWith("infra/")))
        {
            actions.Add("`infra/` 有變更：deploy.yml 不會部署 Bicep，執行 `./infra/whatif.ps1` 確認 Azure 已經一致");
        }

        if (deployFiles.Any(f => f.Path == ".github/workflows/deploy.yml"))
        {
            actions.Add("`deploy.yml` 有變更：讀 diff，確認新的選項、Environment variables 或 secrets 都準備好了");
        }
    }

    body.AppendLine();

    // 只有要在本機跑 MigrationCheck 或 whatif 時，HEAD 才有關係
    var head = RunOrThrow(root, "git", "rev-parse", "HEAD").Output.Trim();
    if (head != target && (pendingMigrations.Count > 0 || deployFiles.Any(f => f.Path.StartsWith("infra/"))))
    {
        notes.Add($"本機 HEAD（`{head[..7]}`）不是要部署的 commit（`{target[..7]}`），在本機跑 MigrationCheck 或 whatif 前先切過去");
    }

    // ── 5. 設定 key ──
    var baseKeys = ConfigKeys(since?.Sha);
    var targetKeys = ConfigKeys(target);
    var added = targetKeys.Where(k => !baseKeys.ContainsKey(k.Key)).OrderBy(k => k.Key).ToList();
    var removed = baseKeys.Keys.Where(k => !targetKeys.ContainsKey(k)).Order().ToList();
    var defaults = AppSettingsKeys(target);
    body.AppendLine("## 設定值");
    body.AppendLine();
    body.AppendLine("從程式碼的 `Configuration[...]`（含 `config[...]` 等變數名稱）、`GetValue`、`GetSection`、`BindConfiguration`、`GetConnectionString`、`GetEnvironmentVariable` 與含 `:` 的字串常數找出設定 key，比較兩個版本。");
    body.AppendLine();
    if (added.Count == 0 && removed.Count == 0)
    {
        body.AppendLine("程式碼用到的設定 key 沒有增減。");
    }
    else
    {
        var azure = args.Contains("--no-azure") ? null : ReadAzure(notes);
        if (added.Count > 0)
        {
            body.AppendLine("| 新增的 key | 用在 | `appsettings.json` 預設值 | Azure |");
            body.AppendLine("|---|---|---|---|");
            foreach (var (key, files) in added)
            {
                var apps = files.SelectMany(AppsOf).Distinct().ToList();
                var hasDefault = defaults.Contains(key);
                var found = azure is null ? null : FindInAzure(azure, key, apps);
                body.AppendLine($"| `{key}` | {string.Join("、", files.Take(3).Select(f => $"`{f}`"))} | {(hasDefault ? "有" : "沒有")} | {found?.Text ?? "未比對"} |");
                if (hasDefault)
                {
                    continue;
                }

                if (found is { Missing: true })
                {
                    actions.Add($"新的設定 `{key}` 沒有預設值，Azure 上有地方找不到（{found.Text}）：讀程式碼確認沒設定時的行為，需要的話先在 Azure 設定");
                }
                else if (found is null or { Complete: false })
                {
                    actions.Add($"新的設定 `{key}` 沒有預設值，Azure 沒有完整比對：自己確認 Azure 上已經設定，或沒設定時程式碼有退回的行為");
                }
            }

            body.AppendLine();
            body.AppendLine("App Service 的應用程式設定把 `:` 寫成 `__`；Key Vault 的秘密名稱把 `:` 寫成 `--`。");
        }

        if (removed.Count > 0)
        {
            body.AppendLine();
            body.AppendLine($"程式碼不再用到的 key（部署後可以清掉 Azure 上對應的設定）：{string.Join("、", removed.Select(k => $"`{k}`"))}");
        }
    }

    // ── 結論 ──
    var summary = new StringBuilder();
    summary.AppendLine($"# 部署前檢查：`{target[..7]}`（{targetRef}）");
    summary.AppendLine();
    var options = new List<string>();
    if (pendingMigrations.Count > 0) options.Add("`run_migration`");
    if (webFiles.Count > 0) options.Add("`deploy_web`");
    if (functionFiles.Count > 0) options.Add("`deploy_functions`");
    summary.AppendLine(options.Count == 0 ? "**結論：上次部署之後沒有要部署的變更。**" : $"**結論：部署時勾選 {string.Join("、", options)}。**");
    summary.AppendLine();
    if (actions.Count > 0)
    {
        summary.AppendLine("部署前要先處理或確認：");
        foreach (var action in actions)
        {
            summary.AppendLine($"1. {action}");
        }

        summary.AppendLine();
    }

    foreach (var note in notes)
    {
        summary.AppendLine($"> {note}");
    }

    if (notes.Count > 0)
    {
        summary.AppendLine();
    }

    return (summary.ToString() + body, actions.Count > 0);
}

// 最近一次成功部署網站、排程與套用 migration 的執行（三者可以分開勾選，所以各自找）
(DeployRun? Web, DeployRun? Functions, DeployRun? Migration) FindLastDeploys()
{
    DeployRun? web = null, functions = null, migration = null;
    var runs = GhJson("run", "list", "--workflow", "deploy.yml", "--status", "success", "--limit", "50", "--json", "databaseId,headSha,createdAt,url");
    foreach (var run in runs.EnumerateArray())
    {
        if (web is not null && functions is not null && migration is not null)
        {
            break;
        }

        var steps = GhJson("run", "view", run.GetProperty("databaseId").GetInt64().ToString(), "--json", "jobs")
            .GetProperty("jobs").EnumerateArray()
            .SelectMany(j => j.GetProperty("steps").EnumerateArray())
            .Where(s => s.GetProperty("conclusion").GetString() == "success")
            .Select(s => s.GetProperty("name").GetString())
            .ToHashSet();
        var createdAt = run.GetProperty("createdAt").GetDateTimeOffset();
        var current = new DeployRun(run.GetProperty("headSha").GetString()!, createdAt, createdAt.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm"), run.GetProperty("url").GetString()!);
        web ??= steps.Contains("Deploy web app") ? current : null;
        functions ??= steps.Contains("Deploy Functions") ? current : null;
        migration ??= steps.Contains("Apply migration") ? current : null;
    }

    return (web, functions, migration);
}

List<string> ChangedFiles(string? from, string to) => from is null
    ? RunOrThrow(root, "git", "ls-tree", "-r", "--name-only", to).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList()
    : RunOrThrow(root, "git", "diff", "--name-only", from, to).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

List<(string Path, string Added, string Deleted)> DiffNumstat(string? from, string to) => from is null
    ? []
    : RunOrThrow(root, "git", "diff", "--numstat", from, to).Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(l => l.Split('\t')).Where(p => p.Length == 3).Select(p => (p[2], p[0], p[1])).ToList();

HashSet<string> ListMigrations(string rev) => RunOrThrow(root, "git", "ls-tree", "--name-only", rev, $"{MigrationsDir}/").Output
    .Split('\n').Select(l => l.Trim().Split('/').Last())
    .Where(f => Regex.IsMatch(f, @"^\d{14}_[^.]+\.cs$"))
    .Select(f => f[..^3])
    .ToHashSet();

// 設定 key → 用到它的檔案（不含測試、工具與 migration）。設定的 key 不分大小寫
Dictionary<string, List<string>> ConfigKeys(string? rev)
{
    var keys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    if (rev is null)
    {
        return keys;
    }

    var grep = Run(root, "git", "grep", "-I", "-E",
        @"[Cc]onfig[A-Za-z_]* *\[|GetValue<|GetSection\(|BindConfiguration\(|GetConnectionString\(|GetEnvironmentVariable\(|const string [A-Za-z_]+ *= *""[A-Za-z_]+:",
        rev, "--", "*.cs", "*.cshtml", ":(exclude)InvolverTest", ":(exclude)Tools", $":(exclude){MigrationsDir}");
    if (grep.ExitCode > 1)
    {
        throw new CheckException($"git grep 失敗：{Tail(grep.Error, 3)}");
    }

    var patterns = new (Regex Pattern, string Prefix)[]
    {
        (new Regex(@"[Cc]onfig\w*\s*\[\s*""([^""]+)""\s*\]"), ""),
        (new Regex(@"GetValue<[^>]+>\(\s*""([^""]+)"""), ""),
        (new Regex(@"GetSection\(\s*""([^""]+)""\s*\)"), ""),
        (new Regex(@"BindConfiguration\(\s*""([^""]+)""\s*\)"), ""),
        (new Regex(@"GetConnectionString\(\s*""([^""]+)""\s*\)"), "ConnectionStrings:"),
        (new Regex(@"GetEnvironmentVariable\(\s*""([^""]+)""\s*\)"), ""),
        (new Regex(@"const string \w+\s*=\s*""([A-Za-z_]\w*(?::\w+)+)"""), ""),
    };
    foreach (var line in grep.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
    {
        // 格式：<rev>:<路徑>:<內容>
        var rest = line[(line.IndexOf(':') + 1)..];
        var path = rest[..rest.IndexOf(':')];
        var text = rest[(path.Length + 1)..];
        foreach (var (pattern, prefix) in patterns)
        {
            foreach (Match match in pattern.Matches(text))
            {
                var key = prefix + match.Groups[1].Value;
                if (!keys.TryGetValue(key, out var files))
                {
                    keys[key] = files = [];
                }

                if (!files.Contains(path))
                {
                    files.Add(path);
                }
            }
        }
    }

    return keys;
}

// 會部署出去的 appsettings.json（網站）裡的 key；Functions 沒有 appsettings.json
HashSet<string> AppSettingsKeys(string rev)
{
    var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var show = Run(root, "git", "show", $"{rev}:Involver/appsettings.json");
    if (show.ExitCode != 0)
    {
        return keys;
    }

    void Walk(JsonElement element, string prefix)
    {
        if (prefix.Length > 0)
        {
            keys.Add(prefix);
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Walk(property.Value, prefix.Length == 0 ? property.Name : $"{prefix}:{property.Name}");
            }
        }
    }

    using var document = JsonDocument.Parse(show.Output, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
    Walk(document.RootElement, "");
    return keys;
}

// production Environment 的 variables 找出資源名稱，再用 az 只列出設定的名稱（不讀值）
AzureSettings? ReadAzure(List<string> notes)
{
    // Windows 的 az 是 az.cmd，要給完整路徑：只給檔名時，它用來找 python.exe 的 %~dp0 會變成目前目錄
    var az = OperatingSystem.IsWindows()
        ? (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(dir => Path.Combine(dir.Trim('"'), "az.cmd")).FirstOrDefault(File.Exists) ?? "az.cmd"
        : "az";
    var account = Run(root, az, "account", "show", "--output", "none");
    if (account.ExitCode != 0)
    {
        notes.Add($"az 無法使用，沒有比對 Azure 上的設定（沒登入時執行 `az login`）：{Tail(account.Output + account.Error, 2)}");
        return null;
    }

    var variables = GhJson("variable", "list", "--env", "production", "--json", "name,value").EnumerateArray()
        .ToDictionary(v => v.GetProperty("name").GetString()!, v => v.GetProperty("value").GetString()!);
    if (!variables.TryGetValue("AZURE_RESOURCE_GROUP", out var group) || !variables.TryGetValue("WEBAPP_NAME", out var webApp))
    {
        notes.Add("production Environment 沒有 AZURE_RESOURCE_GROUP 或 WEBAPP_NAME，沒有比對 Azure 上的設定");
        return null;
    }

    // 讀不到時回傳 null，比對時當成「沒有完整比對」，不當成找不到
    HashSet<string>? Names(string what, params string[] arguments)
    {
        var result = Run(root, az, [.. arguments, "--query", "[].name", "--output", "json"]);
        if (result.ExitCode != 0)
        {
            notes.Add($"讀不到{what}的名稱：{Tail(result.Error, 1)}");
            return null;
        }

        return JsonDocument.Parse(result.Output).RootElement.EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    var webSettings = Names("網站的應用程式設定", "webapp", "config", "appsettings", "list", "--resource-group", group, "--name", webApp);
    var connectionStrings = Names("網站的連線字串", "webapp", "config", "connection-string", "list", "--resource-group", group, "--name", webApp);
    HashSet<string>? functionSettings = null;
    if (variables.TryGetValue("FUNCTIONAPP_NAME", out var functionApp))
    {
        functionSettings = Names("排程的應用程式設定", "functionapp", "config", "appsettings", "list", "--resource-group", group, "--name", functionApp);
    }
    else
    {
        notes.Add("production Environment 沒有 FUNCTIONAPP_NAME，沒有比對排程的設定");
    }

    var vaults = Names("Key Vault", "keyvault", "list", "--resource-group", group);
    var secrets = vaults is null ? null : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var vault in vaults ?? [])
    {
        if (Names($"Key Vault {vault} 的秘密", "keyvault", "secret", "list", "--vault-name", vault) is { } names)
        {
            secrets?.UnionWith(names);
        }
        else
        {
            secrets = null;
        }
    }

    return new AzureSettings(webSettings, connectionStrings, functionSettings, secrets);
}

// 每個用到這個 key 的 app 各自比對：網站看應用程式設定、連線字串、Key Vault；排程看應用程式設定
static AzureLookup FindInAzure(AzureSettings azure, string key, List<string> apps)
{
    var envName = key.Replace(":", "__");
    var connectionName = key.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase) ? key["ConnectionStrings:".Length..] : null;
    var parts = new List<string>();
    var (missing, complete) = (false, true);
    foreach (var app in apps)
    {
        var sources = app == "web"
            ? new (string Label, HashSet<string>? Names, string?[] Candidates)[]
            {
                ("應用程式設定", azure.WebSettings, [envName, key]),
                ("連線字串", azure.ConnectionStrings, [connectionName]),
                ("Key Vault", azure.Secrets, [key.Replace(":", "--")]),
            }
            : [("應用程式設定", azure.FunctionSettings, [envName, key])];
        var found = sources.Where(s => s.Names is not null && s.Candidates.Any(c => c is not null && s.Names.Contains(c))).Select(s => s.Label).ToList();
        var unread = sources.Where(s => s.Names is null).Select(s => s.Label).ToList();
        var name = app == "web" ? "網站" : "排程";
        if (found.Count > 0)
        {
            parts.Add($"{name}：{string.Join("、", found)}");
        }
        else if (unread.Count > 0)
        {
            complete = false;
            parts.Add($"{name}：沒找到，但讀不到{string.Join("、", unread)}");
        }
        else
        {
            missing = true;
            parts.Add($"⚠️ {name}：找不到");
        }
    }

    return new AzureLookup(string.Join("；", parts), missing, complete);
}

// DataAccess 兩邊都會用到
static string[] AppsOf(string path) => path.StartsWith("InvolverRoutineWork/") ? ["functions"]
    : path.StartsWith("DataAccess/") ? ["web", "functions"]
    : ["web"];


static string? DeployNote(string path) => path switch
{
    _ when path.StartsWith("infra/") && path.EndsWith(".bicep") => "Bicep 宣告：deploy.yml 不會部署，用 `infra/whatif.ps1` 確認 Azure 一致",
    _ when path.StartsWith("infra/") => "infra 說明或腳本",
    ".github/workflows/deploy.yml" => "部署流程本身：讀 diff",
    _ when path.StartsWith(".github/workflows/") => null,
    "Involver/Program.cs" => "網站的中介軟體與服務註冊",
    "InvolverRoutineWork/Program.cs" => "排程的服務註冊",
    "InvolverRoutineWork/host.json" => "Functions 主機設定",
    "Involver/Dockerfile" => "網站的 image",
    _ when Path.GetFileName(path).StartsWith("appsettings") && path.EndsWith(".json") => path.Contains("Development") ? "只在開發環境使用" : "設定值與預設值",
    _ when path.EndsWith(".csproj") && !path.StartsWith("InvolverTest/") => "套件或 TargetFramework",
    _ when path.StartsWith("docs/azure-") => "Azure 告警文件：門檻要和 `monitoring.bicep` 一致",
    _ => null,
};

// migration 的 Up 裡，不是單純新增的操作（改欄位、刪除、改名、手寫 SQL 等）。
// 只排除已知的新增操作，EF Core 以後多了別的操作也會列出來；方法可能帶泛型參數，例如 AlterColumn<string>(
static List<string> FindOperationsToReview(string up)
{
    string[] additive = ["CreateTable", "AddColumn", "CreateIndex", "AddForeignKey", "AddPrimaryKey", "AddUniqueConstraint", "AddCheckConstraint", "CreateSequence", "EnsureSchema"];
    return Regex.Matches(up, @"\bmigrationBuilder\s*\.\s*(\w+)\s*(?:<[^()]+>)?\s*\(")
        .Select(m => m.Groups[1].Value).Where(name => !additive.Contains(name)).Distinct().ToList();
}

static string YesNo(bool yes) => yes ? "**勾**" : "不用";

static string Describe(DeployRun? run) => run is null ? "找不到紀錄" : $"{run.Date}，`{run.Sha[..7]}`，[執行紀錄]({run.Url})";

string? Option(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--") ? args[index + 1] : null;
}

JsonElement GhJson(params string[] arguments) => JsonDocument.Parse(RunOrThrow(root, "gh", arguments).Output).RootElement;

static ProcessResult RunOrThrow(string workingDirectory, string fileName, params string[] arguments)
{
    var result = Run(workingDirectory, fileName, arguments);
    return result.ExitCode == 0
        ? result
        : throw new CheckException($"{fileName} {string.Join(' ', arguments)} 失敗（結束代碼 {result.ExitCode}）：{Environment.NewLine}{Tail(result.Output + result.Error, 10)}");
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

    try
    {
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new ProcessResult(process.ExitCode, stdout.Result, stderr.Result);
    }
    catch (System.ComponentModel.Win32Exception ex)
    {
        return new ProcessResult(127, "", $"無法執行 {fileName}：{ex.Message}");
    }
}

static string Tail(string text, int lines) => string.Join(" / ", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(lines));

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
/// 一次成功的部署
/// </summary>
/// <param name="Sha">部署的 commit</param>
/// <param name="CreatedAt">執行開始的時間</param>
/// <param name="Date">執行開始的時間（台灣時間，顯示用）</param>
/// <param name="Url">執行紀錄網址</param>
record DeployRun(string Sha, DateTimeOffset CreatedAt, string Date, string Url);

/// <summary>
/// Azure 上設定的名稱（不含值）；讀不到的來源是 null
/// </summary>
/// <param name="WebSettings">網站的應用程式設定</param>
/// <param name="ConnectionStrings">網站的連線字串</param>
/// <param name="FunctionSettings">排程（Function App）的應用程式設定</param>
/// <param name="Secrets">Key Vault 的秘密</param>
record AzureSettings(HashSet<string>? WebSettings, HashSet<string>? ConnectionStrings, HashSet<string>? FunctionSettings, HashSet<string>? Secrets);

/// <summary>
/// 一個設定 key 在 Azure 上的比對結果
/// </summary>
/// <param name="Text">各 app 的比對結果（顯示用）</param>
/// <param name="Missing">有 app 確定找不到</param>
/// <param name="Complete">每個來源都讀得到</param>
record AzureLookup(string Text, bool Missing, bool Complete);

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
class CheckException(string message) : Exception(message);
