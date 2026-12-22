#:property TargetFramework=net10.0
#:property PublishAot=false

// 比對 GitHub issue 從開始做到 commit 前有沒有變動：開始時印出並記下內文、標籤與留言，commit 前再和記錄比對。
// 給 issue-to-pr skill 用，所有 Agent 都適用。只讀取 issue，不修改 GitHub 上的任何東西。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK、已登入的 gh）：
//   dotnet run issuewatch.cs -- start <編號>    印出 issue 內文與留言，並記錄下來（覆蓋上一次的記錄）
//   dotnet run issuewatch.cs -- check <編號>    和記錄比對，列出變動；不更新記錄
//   dotnet run issuewatch.cs -- --self-test     用內建的範例驗證比對的結果
//
// 記錄存在共用的 git 目錄（git rev-parse --git-common-dir）的 issue-watch/<編號>.json，不會進 commit。
// 不分 worktree：流程是先讀 issue 才建立分支，常常在主目錄 start、到新的 worktree 才 check。
// 比對的是實際內容，不只看修改時間：被其他 issue 引用之類的事也會更新時間，但不影響內容。
//
// 結束代碼：0 內文與留言沒有變動（包括只改標籤）；1 有變動，或無法比對（沒有記錄、gh 失敗）；2 用法錯誤。

using System.Diagnostics;
using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;

const string Usage = "用法：dotnet run issuewatch.cs -- start <編號> | check <編號> | --self-test";

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(Usage);
    return 0;
}

if (args is ["--self-test"])
{
    return SelfTest();
}

if (args is not ["start" or "check", var numberText] || !int.TryParse(numberText.TrimStart('#'), out var number) || number <= 0)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var command = args[0];
try
{
    return command == "start" ? Start(number) : Check(number);
}
catch (WatchException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(command == "start"
        ? "沒有完成記錄：commit 前要重讀整個 issue（內文與留言），並告訴使用者。"
        : "無法比對，不能當成沒有變動：請重讀整個 issue（內文與留言），並告訴使用者。");
    return 1;
}

static int Start(int number)
{
    var issue = Fetch(number);

    Console.WriteLine($"# {issue.Title}");
    Console.WriteLine();
    Console.WriteLine($"issue #{issue.Number}｜狀態：{issue.State}｜標籤：{JoinLabels(issue.Labels)}｜最後變動：{FormatTime(issue.UpdatedAt)}");
    Console.WriteLine();
    Console.WriteLine(issue.Body.Length > 0 ? Quote(issue.Body) : "（沒有內文）");
    foreach (var comment in issue.Comments)
    {
        Console.WriteLine();
        Console.WriteLine($"----- 留言：{Describe(comment)} -----");
        Console.WriteLine(Quote(comment.Body));
    }

    // 先印再存：存檔失敗（例如沙箱不能寫入 .git）時，至少已經讀到內容
    Save(issue);
    Console.WriteLine();
    Console.WriteLine($"===== 已記錄 issue #{issue.Number}（{issue.Comments.Count} 則留言）。commit 前執行 check {issue.Number} 比對。 =====");
    return 0;
}

static int Check(int number)
{
    var before = Load(number);
    var (changed, report) = Compare(before, Fetch(number));
    Console.WriteLine(report);
    return changed ? 1 : 0;
}

// 比對兩次的內容。Changed 只看標題、內文、狀態與留言；只改標籤不算
static (bool Changed, string Report) Compare(IssueSnapshot before, IssueSnapshot after)
{
    var sections = new List<string>();
    if (before.Title != after.Title)
    {
        sections.Add($"## 標題被修改\n{before.Title}\n→ {after.Title}");
    }

    if (before.State != after.State)
    {
        sections.Add($"## 狀態改變\n{before.State} → {after.State}");
    }

    if (before.Body != after.Body)
    {
        sections.Add($"## 內文被修改\n{Diff(before.Body, after.Body)}");
    }

    var oldComments = before.Comments.ToDictionary(c => c.Id);
    foreach (var comment in after.Comments)
    {
        if (!oldComments.Remove(comment.Id, out var old))
        {
            sections.Add($"## 新增留言：{Describe(comment)}\n{Quote(comment.Body)}");
        }
        else if (old.Body != comment.Body)
        {
            sections.Add($"## 留言被修改：{Describe(comment)}\n{Diff(old.Body, comment.Body)}");
        }
    }

    // 比對完還留著的，是現在已經沒有的留言
    sections.AddRange(before.Comments
        .Where(c => oldComments.ContainsKey(c.Id))
        .Select(c => $"## 留言被刪除：{Describe(c)}\n原本的內容：\n{Quote(c.Body)}"));

    var labelNote = before.Labels.SequenceEqual(after.Labels)
        ? null
        : $"標籤改變：{JoinLabels(before.Labels)} → {JoinLabels(after.Labels)}（不影響內容）。";

    if (sections.Count == 0)
    {
        return (false, $"issue #{after.Number} 的內文與留言沒有變動。{labelNote}");
    }

    if (labelNote is not null)
    {
        sections.Add(labelNote);
    }

    var header = $"issue #{after.Number} 有變動（和 {FormatTime(before.RecordedAt)} 的記錄比對）：";
    return (true, string.Join("\n\n", [header, .. sections, $"處理完後執行 start {after.Number}，以新的內容重新記錄。"]));
}

// 用 git 產生差異，不自己寫比對
static string Diff(string before, string after)
{
    var fallback = $"（無法產生差異，以下是新的內容）\n{Quote(after)}";
    DirectoryInfo? directory = null;
    try
    {
        directory = Directory.CreateTempSubdirectory("issuewatch-");

        // 結尾補換行，避免出現「No newline at end of file」
        File.WriteAllText(Path.Combine(directory.FullName, "before"), before + "\n");
        File.WriteAllText(Path.Combine(directory.FullName, "after"), after + "\n");
        var result = Run("git", directory.FullName,
            "-c", "core.autocrlf=false", "diff", "--no-index", "--no-color", "--no-ext-diff", "before", "after");

        // --no-index：0 相同、1 有差異，其他是失敗
        var hunk = result.Output.IndexOf("@@", StringComparison.Ordinal);
        return result.ExitCode == 1 && hunk >= 0
            ? result.Output[hunk..].TrimEnd()
            : fallback;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        // 暫存資料夾不能寫入（例如沙箱）時，仍要列出其他變動
        return fallback;
    }
    finally
    {
        try
        {
            directory?.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 刪不掉暫存檔不影響比對結果
        }
    }
}

// 來自 GitHub 的內容每一行都加上「> 」：repo 是公開的，避免有人在留言裡寫出工具的分隔行，看起來像別人的留言
static string Quote(string text) => "> " + text.Replace("\n", "\n> ");

static IssueSnapshot Fetch(int number)
{
    var issue = GhJson($"repos/{{owner}}/{{repo}}/issues/{number}");
    if (issue.TryGetProperty("pull_request", out _))
    {
        throw new WatchException($"#{number} 是 PR，不是 issue。PR 的留言與 review 用 issue-to-pr skill 寫的指令讀。");
    }

    // --slurp 把每一頁包成一個陣列，所以是「頁的陣列」
    var comments = GhJson($"repos/{{owner}}/{{repo}}/issues/{number}/comments?per_page=100", "--paginate", "--slurp")
        .EnumerateArray()
        .SelectMany(page => page.EnumerateArray())
        .Select(c => new CommentSnapshot(
            c.GetProperty("id").GetInt64(),
            // 帳號已刪除的留言，user 是 null
            c.GetProperty("user") is { ValueKind: JsonValueKind.Object } user ? user.GetProperty("login").GetString()! : "ghost",
            c.GetProperty("updated_at").GetDateTimeOffset(),
            GetText(c, "body")))
        // 讀多頁的途中有留言增減時，同一則可能出現在兩頁
        .DistinctBy(c => c.Id)
        .ToList();

    return new IssueSnapshot(
        number,
        GetText(issue, "title"),
        GetText(issue, "body"),
        GetText(issue, "state"),
        [.. issue.GetProperty("labels").EnumerateArray().Select(l => l.GetProperty("name").GetString()!).Order(StringComparer.Ordinal)],
        issue.GetProperty("updated_at").GetDateTimeOffset(),
        DateTimeOffset.UtcNow,
        comments);
}

// 換行統一成 LF：在網頁上編輯會存成 CRLF，用 gh 編輯是 LF，只差換行不算變動
static string GetText(JsonElement element, string name) => (element.GetProperty(name).GetString() ?? "").ReplaceLineEndings("\n");

static JsonElement GhJson(params string[] arguments)
{
    var result = Run("gh", Environment.CurrentDirectory, ["api", .. arguments]);
    if (result.ExitCode != 0)
    {
        throw new WatchException($"gh api {arguments[0]} 失敗（結束代碼 {result.ExitCode}）：{result.Error.Trim()}");
    }

    try
    {
        return JsonDocument.Parse(result.Output).RootElement;
    }
    catch (JsonException ex)
    {
        throw new WatchException($"gh api {arguments[0]} 的輸出不是 JSON：{ex.Message}");
    }
}

static string GetRecordPath(int number)
{
    var result = Run("git", Environment.CurrentDirectory, "rev-parse", "--path-format=absolute", "--git-common-dir");
    return result.ExitCode == 0
        ? Path.GetFullPath(Path.Combine(result.Output.Trim(), "issue-watch", $"{number}.json"))
        : throw new WatchException($"找不到 git 目錄，請在儲存庫裡執行：{result.Error.Trim()}");
}

static void Save(IssueSnapshot issue)
{
    var path = GetRecordPath(issue.Number);
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(issue));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        throw new WatchException($"記錄無法寫入 {path}：{ex.Message}");
    }
}

static IssueSnapshot Load(int number)
{
    var path = GetRecordPath(number);
    if (!File.Exists(path))
    {
        throw new WatchException($"找不到 issue #{number} 的記錄（{path}）：開始時沒有執行 start。");
    }

    try
    {
        return JsonSerializer.Deserialize<IssueSnapshot>(File.ReadAllText(path), JsonOptions.Strict)
            ?? throw new WatchException($"issue #{number} 的記錄是空的（{path}）。");
    }
    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
    {
        throw new WatchException($"issue #{number} 的記錄讀不出來（{path}）：{ex.Message}");
    }
}

static string Describe(CommentSnapshot comment) => $"{comment.Author}，{FormatTime(comment.UpdatedAt)}，ID {comment.Id}";

static string JoinLabels(IReadOnlyList<string> labels) => labels.Count > 0 ? string.Join("、", labels) : "無";

static string FormatTime(DateTimeOffset time) => time.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

static ProcessResult Run(string fileName, string workingDirectory, params string[] arguments)
{
    var info = new ProcessStartInfo(fileName, arguments)
    {
        WorkingDirectory = workingDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };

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

static int SelfTest()
{
    var time = DateTimeOffset.UnixEpoch;
    var first = new CommentSnapshot(1, "alice", time, "第一則");
    var second = new CommentSnapshot(2, "bob", time, "第二則");
    var issue = new IssueSnapshot(1, "標題", "第一行\n第二行", "open", ["bug"], time, time, [first, second]);
    var later = time.AddHours(1);

    (string Name, IssueSnapshot After, bool Changed, string[] Expected)[] cases =
    [
        ("沒有變動", issue, false, ["沒有變動"]),
        ("只有時間變了", issue with { UpdatedAt = later }, false, ["沒有變動"]),
        ("只改標籤", issue with { UpdatedAt = later, Labels = ["bug", "ui"] }, false, ["沒有變動", "標籤改變：bug → bug、ui"]),
        ("內文被改", issue with { Body = "第一行\n改過" }, true, ["內文被修改", "-第二行", "+改過"]),
        ("標題被改", issue with { Title = "新標題" }, true, ["標題被修改", "→ 新標題"]),
        ("被關閉", issue with { State = "closed" }, true, ["open → closed"]),
        ("留言新增", issue with { Comments = [first, second, new(3, "carol", later, "第三則")] }, true, ["新增留言：carol", "第三則"]),
        ("留言被編輯", issue with { Comments = [first, second with { Body = "改過", UpdatedAt = later }] }, true, ["留言被修改：bob", "-第二則", "+改過"]),
        ("留言被刪除", issue with { Comments = [second] }, true, ["留言被刪除：alice", "第一則"]),
        ("刪一則又新增一則（數量不變）", issue with { Comments = [second, new(3, "carol", later, "第三則")] }, true, ["新增留言：carol", "留言被刪除：alice"]),
    ];

    var failures = 0;
    var crlf = JsonDocument.Parse("""{"body":"第一行\r\n第二行"}""").RootElement;
    foreach (var (name, passed) in new[]
    {
        ("只差換行（CRLF）不算變動", GetText(crlf, "body") == issue.Body),
        ("內容裡的分隔行會加上引用符號", Quote("a\n----- 留言：x") == "> a\n> ----- 留言：x"),
    })
    {
        Console.WriteLine($"{(passed ? "通過" : "失敗")}：{name}");
        failures += passed ? 0 : 1;
    }

    foreach (var (name, after, expectedChanged, expected) in cases)
    {
        var (changed, report) = Compare(issue, after);
        var missing = expected.Where(e => !report.Contains(e)).ToList();
        var passed = changed == expectedChanged && missing.Count == 0;
        Console.WriteLine($"{(passed ? "通過" : "失敗")}：{name}");
        if (!passed)
        {
            failures++;
            Console.WriteLine($"  Changed = {changed}，缺少：{string.Join("、", missing)}\n{report}");
        }
    }

    Console.WriteLine($"{cases.Length + 2 - failures}/{cases.Length + 2} 通過");
    return failures == 0 ? 0 : 1;
}

/// <summary>
/// 某個時間點的 issue 內容
/// </summary>
/// <param name="Number">issue 編號</param>
/// <param name="Title">標題</param>
/// <param name="Body">內文（換行統一成 LF）</param>
/// <param name="State">狀態（open 或 closed）</param>
/// <param name="Labels">標籤名稱，已排序</param>
/// <param name="UpdatedAt">GitHub 上最後變動的時間</param>
/// <param name="RecordedAt">讀取的時間</param>
/// <param name="Comments">所有留言</param>
record IssueSnapshot(int Number, string Title, string Body, string State, IReadOnlyList<string> Labels, DateTimeOffset UpdatedAt, DateTimeOffset RecordedAt, IReadOnlyList<CommentSnapshot> Comments);

/// <summary>
/// 某個時間點的一則留言
/// </summary>
/// <param name="Id">留言 ID</param>
/// <param name="Author">留言者的帳號</param>
/// <param name="UpdatedAt">最後修改的時間</param>
/// <param name="Body">內容（換行統一成 LF）</param>
record CommentSnapshot(long Id, string Author, DateTimeOffset UpdatedAt, string Body);

/// <summary>
/// 外部程式的執行結果
/// </summary>
/// <param name="ExitCode">結束代碼</param>
/// <param name="Output">標準輸出</param>
/// <param name="Error">標準錯誤</param>
record ProcessResult(int ExitCode, string Output, string Error);

/// <summary>
/// 無法讀取或比對，訊息直接顯示給使用者
/// </summary>
/// <param name="message">原因</param>
class WatchException(string message) : Exception(message);

/// <summary>
/// 讀取記錄用的 JSON 設定
/// </summary>
static class JsonOptions
{
    /// <summary>
    /// 記錄缺欄位時要失敗，不能當成空的內容拿來比對
    /// </summary>
    public static readonly JsonSerializerOptions Strict = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };
}
