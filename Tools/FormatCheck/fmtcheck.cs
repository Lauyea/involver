#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property TargetFramework=net10.0
#:property PublishAot=false

// C# 格式與命名檢查：只看這個分支改到的 C# 行。舊程式碼有不少既有的問題，所以只回報改到的那幾行，不會要求整份檔案重排。
//   WHITESPACE  空白格式（dotnet format whitespace）
//   IDE1006     命名規則（.editorconfig）
//   CA2016      有 CancellationToken 卻沒有傳給呼叫的非同步方法（dotnet format analyzers）
//   XMLDOC      新增的類別、介面、列舉、委派、方法、建構函式、屬性沒有 XML 註解（/// <summary> 或 /// <inheritdoc />）。
//               不分 public／internal／private；不含欄位與列舉值。override、明確介面實作、測試方法（[Test]、[TestCase]、[SetUp] 等）不需要。
//               「新增」是指成員名稱那一行在改到的行裡，而且比較基準的同一個檔案沒有同名的成員（改簽章或內容不算新增）。
//   ASYNCTOKEN  新增或修改的非同步方法（名稱以 Async 結尾、回傳 Task／ValueTask）沒有 CancellationToken 參數（ViewComponent 的 InvokeAsync 除外，改用 HttpContext.RequestAborted）。
//               方法的任何一行改到就算修改。override、明確介面實作、有 /// <inheritdoc /> 的方法（簽章由介面或基底類別決定）
//               與測試專案（InvolverTest）不檢查。
//
// 用法（在儲存庫任一位置執行，需要 .NET 10 SDK）：
//   dotnet run fmtcheck.cs                    檢查目前分支（相對於 origin/master 的 merge-base，含未提交與未追蹤的檔案）
//   dotnet run fmtcheck.cs -- --base <ref>    指定比較基準（CI 用 origin/master）
//   dotnet run fmtcheck.cs -- --all           檢查所有 C# 檔案的所有行（排程的 master 健康檢查用，會列出既有的問題）。
//                                             XMLDOC 與 ASYNCTOKEN 只看新增或修改的成員，--all 不檢查
//   dotnet run fmtcheck.cs -- --help          顯示說明
//
// 不檢查：DataAccess/Migrations（EF 產生）、*.Designer.cs、Tools/（單檔程式不在方案裡）。
// 檔尾換行（FINALNEWLINE）不檢查：既有檔案有一半有、一半沒有，.editorconfig 的設定和實際不一致。
// 結束代碼：0 通過；1 有問題；2 用法錯誤或 dotnet format 無法執行。

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;


Console.OutputEncoding = Encoding.UTF8;

if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("用法：dotnet run fmtcheck.cs -- [--base <ref> | --all]");
    return 0;
}

var root = FindRepoRoot();
if (root is null)
{
    Console.Error.WriteLine("找不到 Involver.sln，請在儲存庫內執行。");
    return 2;
}

// --all：所有已追蹤的 C# 檔案，每一行都算（行號集合留空，比對時不看行號）
var all = args.Contains("--all");
var changedLines = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
var mergeBase = "";
string scopeNote;
if (all)
{
    foreach (var file in Run("git", "ls-files -- *.cs").Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
    {
        changedLines[file] = [];
    }

    scopeNote = "檢查範圍：所有 C# 檔案";
}
else
{
    var baseIndex = Array.IndexOf(args, "--base");
    var baseRef = baseIndex >= 0 && baseIndex + 1 < args.Length
        ? args[baseIndex + 1]
        : Run("git", "rev-parse --verify --quiet origin/master").ExitCode == 0 ? "origin/master" : "master";
    mergeBase = Run("git", $"merge-base HEAD {baseRef}").Output.Trim();
    if (mergeBase.Length == 0)
    {
        Console.Error.WriteLine($"找不到 HEAD 與 {baseRef} 的 merge-base。");
        return 2;
    }

    // ── 改到的行 ──────────────────────────────

    string? current = null;
    foreach (var line in Run("git", $"diff -U0 --no-color --diff-filter=AMR {mergeBase} -- *.cs").Output.Split('\n'))
    {
        if (line.StartsWith("+++ "))
        {
            current = line.StartsWith("+++ b/") ? line[6..].Trim() : null;
            if (current is not null)
            {
                changedLines.TryAdd(current, []);
            }
        }
        else if (current is not null && line.StartsWith("@@"))
        {
            var hunk = Regex.Match(line, @"\+(\d+)(?:,(\d+))?");
            var start = int.Parse(hunk.Groups[1].Value);
            var count = hunk.Groups[2].Success ? int.Parse(hunk.Groups[2].Value) : 1;
            for (var i = 0; i < count; i++)
            {
                changedLines[current].Add(start + i);
            }
        }
    }

    foreach (var file in Run("git", "ls-files --others --exclude-standard -- *.cs").Output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
    {
        changedLines[file] = [.. Enumerable.Range(1, File.ReadAllLines(Path.Combine(root, file)).Length)];
    }

    scopeNote = $"比較基準：{baseRef}（{mergeBase[..10]}）";
}

var targets = changedLines
    .Where(kv => all || kv.Value.Count > 0)
    .Where(kv => !kv.Key.StartsWith("Tools/", StringComparison.OrdinalIgnoreCase)
        && !kv.Key.Contains("/Migrations/", StringComparison.OrdinalIgnoreCase)
        && !kv.Key.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

Console.WriteLine(scopeNote);
if (targets.Count == 0)
{
    Console.WriteLine("沒有改到需要檢查的 C# 檔案。");
    return 0;
}

Console.WriteLine(all ? $"檢查 {targets.Count} 個 C# 檔案的所有行" : $"檢查 {targets.Count} 個 C# 檔案改到的行");

// ── dotnet format ──────────────────────────────

var findings = new List<string>();
foreach (var group in targets.Keys.GroupBy(f => f.Split('/')[0]))
{
    var project = Path.Combine(root, group.Key, $"{group.Key}.csproj");
    if (!File.Exists(project))
    {
        continue;
    }

    // --include 的路徑是相對於目前目錄（儲存庫根目錄），不是相對於專案。--all 檢查整個專案，不需要 --include（檔案太多會超過命令列長度）
    var include = all ? "" : $" --include {string.Join(' ', group.Select(f => $"\"{f}\""))}";
    foreach (var mode in new[] { "whitespace", "style --severity info --diagnostics IDE1006", "analyzers --severity info --diagnostics CA2016" })
    {
        var result = Run("dotnet", $"format \"{project}\" {mode} --verify-no-changes --no-restore{include}");
        foreach (var line in result.Output.Split('\n').Select(l => l.Trim()))
        {
            var match = Regex.Match(line, @"^(?<file>.+?\.cs)\((?<line>\d+),(?<col>\d+)\): (?:error|warning|info) (?<id>[A-Z0-9]+): (?<message>.*?)(?: \[.*\])?$");
            if (!match.Success || match.Groups["id"].Value == "FINALNEWLINE")
            {
                continue;
            }

            var relative = Path.GetRelativePath(root, match.Groups["file"].Value).Replace('\\', '/');
            var lineNumber = int.Parse(match.Groups["line"].Value);
            if (targets.TryGetValue(relative, out var lines) && (all || lines.Contains(lineNumber)))
            {
                findings.Add($"{relative}:{lineNumber}  {match.Groups["id"].Value}  {match.Groups["message"].Value}");
            }
        }

        if (result.ExitCode != 0 && !result.Output.Contains(".cs("))
        {
            Console.Error.WriteLine($"dotnet format 執行失敗（{group.Key}）：{Environment.NewLine}{result.Output}");
            return 2;
        }
    }
}

// ── XML 註解與 CancellationToken（Roslyn 語法樹，只看新增或修改的成員）──────────────────────────────

if (!all)
{
    foreach (var (file, lines) in targets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
    {
        var project = file.Split('/')[0];
        var path = Path.Combine(root, file);
        if (!File.Exists(path) || !File.Exists(Path.Combine(root, project, $"{project}.csproj")))
        {
            continue;
        }

        var current = ParseCSharp(File.ReadAllText(path));

        // 比較基準的同一個檔案（新檔案或改名的檔案沒有，裡面的成員都算新增）
        var original = Run("git", $"show {mergeBase}:\"{file}\"");
        var baseCounts = original.ExitCode == 0
            ? DocumentedMembers(ParseCSharp(original.Output)).GroupBy(MemberKey).ToDictionary(g => g.Key, g => g.Count())
            : [];

        foreach (var group in DocumentedMembers(current).GroupBy(MemberKey))
        {
            // 同名的成員比基準多幾個，就最多回報幾個（新增多載）；數量一樣表示只是修改
            var added = group.Count() - baseCounts.GetValueOrDefault(group.Key);
            foreach (var member in group
                .Where(m => lines.Contains(LineOf(IdentifierOf(m))) && !IsDocExempt(m) && !HasDocComment(m))
                .Take(Math.Max(added, 0)))
            {
                findings.Add($"{file}:{LineOf(IdentifierOf(member))}  XMLDOC  {KindName(member)} '{IdentifierOf(member).Text}' 缺少 XML 註解（/// <summary>）");
            }
        }

        if (project.Equals("InvolverTest", StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        foreach (var method in current.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var span = method.GetLocation().GetLineSpan();
            if (!method.Identifier.Text.EndsWith("Async", StringComparison.Ordinal)
                || SimpleName(method.ReturnType) is not ("Task" or "ValueTask")
                || IsSignatureInherited(method)
                || IsViewComponentInvoke(method)
                || method.ParameterList.Parameters.Any(p => p.Type is not null && SimpleName(p.Type) == "CancellationToken")
                || !Enumerable.Range(span.StartLinePosition.Line + 1, span.EndLinePosition.Line - span.StartLinePosition.Line + 1).Any(lines.Contains))
            {
                continue;
            }

            findings.Add($"{file}:{LineOf(method.Identifier)}  ASYNCTOKEN  非同步方法 '{method.Identifier.Text}' 沒有 CancellationToken 參數");
        }
    }
}

foreach (var finding in findings.Distinct()
    .OrderBy(f => f[..f.IndexOf(':')], StringComparer.Ordinal)
    .ThenBy(f => int.Parse(f[(f.IndexOf(':') + 1)..f.IndexOf(' ')])))
{
    Console.WriteLine(finding);
}

Console.WriteLine(findings.Count == 0
    ? (all ? "通過：沒有格式或命名問題。" : "通過：改到的行沒有格式或命名問題。")
    : $"共 {findings.Distinct().Count()} 個問題。WHITESPACE 可以用 IDE 的格式化文件修正；IDE1006 是命名規則（私有欄位 _camelCase、非同步方法以 Async 結尾等，見 .editorconfig）；"
        + "CA2016 請把 CancellationToken 傳下去；XMLDOC 請加上 /// <summary>；ASYNCTOKEN 請加上 CancellationToken cancellationToken 參數，"
        + "簽章由介面決定時加上 /// <inheritdoc />（AGENTS.md 第 2、4 節）。");
return findings.Count == 0 ? 0 : 1;

// ── 共用 ──────────────────────────────

// 解析 C# 原始碼；文件註解要用 Parse 模式才會變成結構化的 trivia
static SyntaxNode ParseCSharp(string text) =>
    CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Parse)).GetRoot();

// 需要 XML 註解的成員：型別、委派、方法、建構函式、屬性。不進入方法本體（區域函式不算）、列舉（列舉值不算）與最上層陳述式
static IEnumerable<MemberDeclarationSyntax> DocumentedMembers(SyntaxNode node) =>
    node.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
        .OfType<MemberDeclarationSyntax>()
        .Where(m => m is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or MethodDeclarationSyntax
            or ConstructorDeclarationSyntax or PropertyDeclarationSyntax);

// 和比較基準對照用的鍵：外層型別＋種類＋名稱（不含參數，改簽章不算新增）
static string MemberKey(MemberDeclarationSyntax member)
{
    var containers = string.Join('.', member.Ancestors().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(t => t.Identifier.Text));
    return $"{containers}/{member.Kind()}/{IdentifierOf(member).Text}";
}

static SyntaxToken IdentifierOf(MemberDeclarationSyntax member) => member switch
{
    BaseTypeDeclarationSyntax type => type.Identifier,
    DelegateDeclarationSyntax @delegate => @delegate.Identifier,
    MethodDeclarationSyntax method => method.Identifier,
    ConstructorDeclarationSyntax constructor => constructor.Identifier,
    PropertyDeclarationSyntax property => property.Identifier,
    _ => default,
};

static int LineOf(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

static string KindName(MemberDeclarationSyntax member) => member switch
{
    InterfaceDeclarationSyntax => "介面",
    EnumDeclarationSyntax => "列舉",
    StructDeclarationSyntax => "結構",
    RecordDeclarationSyntax => "記錄",
    BaseTypeDeclarationSyntax => "類別",
    DelegateDeclarationSyntax => "委派",
    ConstructorDeclarationSyntax => "建構函式",
    PropertyDeclarationSyntax => "屬性",
    _ => "方法",
};

// 有 /// <summary> 或 /// <inheritdoc />（文件註解掛在宣告第一個 token 的前置 trivia；有屬性 [..] 時在屬性前面）
static bool HasDocComment(SyntaxNode member) => member.GetLeadingTrivia()
    .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
    .Select(t => t.ToFullString())
    .Any(doc => doc.Contains("<summary", StringComparison.Ordinal) || doc.Contains("<inheritdoc", StringComparison.Ordinal));

// override 或明確介面實作：簽章與說明都來自介面或基底類別
static bool IsOverrideOrExplicit(MemberDeclarationSyntax member) =>
    member.Modifiers.Any(SyntaxKind.OverrideKeyword)
    || member is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: not null } or PropertyDeclarationSyntax { ExplicitInterfaceSpecifier: not null };

// 簽章由介面或基底類別決定：override、明確介面實作、有 /// <inheritdoc />（隱含的介面實作）
static bool IsSignatureInherited(MemberDeclarationSyntax member) =>
    IsOverrideOrExplicit(member)
    || member.GetLeadingTrivia().Any(t => t.HasStructure && t.ToFullString().Contains("<inheritdoc", StringComparison.Ordinal));

// ViewComponent 的 InvokeAsync：參數由頁面傳入的匿名物件繫結，無法加 CancellationToken，改用 HttpContext.RequestAborted
static bool IsViewComponentInvoke(MethodDeclarationSyntax method) =>
    method.Identifier.Text == "InvokeAsync"
    && method.Parent is ClassDeclarationSyntax { BaseList: { } baseList }
    && baseList.Types.Any(t => SimpleName(t.Type) == "ViewComponent");

// 不需要 XML 註解：override、明確介面實作，以及測試方法（名稱已經依 [方法]_[情境]_[預期結果] 說明用途）
static bool IsDocExempt(MemberDeclarationSyntax member) =>
    IsOverrideOrExplicit(member)
    || (member is MethodDeclarationSyntax && member.AttributeLists.SelectMany(l => l.Attributes).Any(a => SimpleName(a.Name).Replace("Attribute", "") is
        "Test" or "TestCase" or "TestCaseSource" or "Theory" or "SetUp" or "TearDown" or "OneTimeSetUp" or "OneTimeTearDown"));

// 型別名稱最右邊的識別字：System.Threading.Tasks.Task<int> → Task、CancellationToken? → CancellationToken
static string SimpleName(TypeSyntax type) => type switch
{
    NullableTypeSyntax nullable => SimpleName(nullable.ElementType),
    QualifiedNameSyntax qualified => SimpleName(qualified.Right),
    AliasQualifiedNameSyntax alias => SimpleName(alias.Name),
    SimpleNameSyntax simple => simple.Identifier.Text,
    _ => type.ToString(),
};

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

(int ExitCode, string Output) Run(string fileName, string arguments)
{
    var info = new ProcessStartInfo(fileName, arguments)
    {
        WorkingDirectory = root ?? Environment.CurrentDirectory,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    };
    using var process = Process.Start(info)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    return (process.ExitCode, stdout.Result + stderr.Result);
}
