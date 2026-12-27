#:package Microsoft.CodeAnalysis.CSharp@5.0.0
#:property TargetFramework=net10.0
#:property PublishAot=false

// API 清單：靜態解析 Involver 的 controller，列出每個 endpoint 的路由、HTTP 方法、驗證、anti-forgery、
// rate limit、參數，以及方法裡有沒有用到目前使用者，並標出必須處理與要人工確認的地方。
// 安全檢查時當作攻擊面清單（Razor Pages 用 Tools/PageInventory）；--check 可以擋下漏掉 anti-forgery 的 API。
//
// 用法（在這個資料夾或 repo 根目錄執行，需要 .NET 10 SDK 以上）：
//   dotnet run apis.cs                        列出所有 endpoint（Markdown 表格，依路由排序）
//   dotnet run apis.cs -- --filter comments   只列路由、controller 或檔案路徑包含指定文字的 endpoint（不分大小寫）
//   dotnet run apis.cs -- --json              改以 JSON 陣列輸出（可與 --filter 一起用）
//   dotnet run apis.cs -- --check             有「必須處理」的項目時回傳 1
//   dotnet run apis.cs -- --self-test         用內建的範例驗證解析規則
//   dotnet run apis.cs -- --help              顯示說明
//
// 只讀取原始碼，不建置網站、不連資料庫、不寫入任何檔案。
// 判斷規則（用 Roslyn 解析語法，不是實際執行 ASP.NET Core 的管線，所以繼承來的屬性、自訂 filter 與 convention 看不到）：
//   - Controller：Involver/ 底下標了 [ApiController]，或名稱以 Controller 結尾且繼承 ControllerBase／Controller 的非抽象類別。
//   - 路由：類別的 [Route] 加上方法的 [HttpGet("...")] 等；方法的範本以 / 開頭時取代類別的；[controller]、[action] 換成實際名稱。
//   - 驗證：Program.cs 的 AddControllers 有全域 AuthorizeFilter 時預設需登入；類別或方法有 [AllowAnonymous] 就是匿名
//     （它會蓋過任何 [Authorize]，包含方法上的）。
//   - Anti-forgery：方法的屬性優先於類別的。[ValidateAntiForgeryToken] 所有方法都驗證；[AutoValidateAntiforgeryToken]
//     只驗證 POST、PUT、PATCH、DELETE；[IgnoreAntiforgeryToken] 不驗證。
//   - 目前使用者：方法本體（含同一個類別裡被它呼叫的方法）有沒有出現 AuthorizeAsync、GetUserId、GetUserAsync 或 User。
//     沒有出現不代表一定有問題（檢查可能在 service 裡），所以只列為「要確認」。

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

Console.OutputEncoding = Encoding.UTF8;

string? filter = null;
var asJson = false;
var check = false;
var selfTest = false;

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
        case "--check":
            check = true;
            break;
        case "--self-test":
            selfTest = true;
            break;
        case "--filter":
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                Console.Error.WriteLine("--filter 後面要接要搜尋的文字，例如：--filter comments");
                return 2;
            }
            filter = args[++i];
            break;
        default:
            Console.Error.WriteLine($"不認得的參數「{args[i]}」。");
            PrintUsage(Console.Error);
            return 2;
    }
}

if (selfTest)
{
    return SelfTest.Run();
}

try
{
    var repoRoot = FindRepoRoot();
    if (repoRoot is null)
    {
        Console.Error.WriteLine("找不到 repo 根目錄（從目前資料夾往上找不到 Involver.sln）。");
        return 1;
    }

    var webRoot = Path.Combine(repoRoot, "Involver");
    var programPath = Path.Combine(webRoot, "Program.cs");
    if (!File.Exists(programPath))
    {
        Console.Error.WriteLine($"找不到 {programPath}。");
        return 1;
    }

    var global = GlobalConfig.Parse(File.ReadAllText(programPath));
    var endpoints = new List<Endpoint>();
    foreach (var file in Directory.EnumerateFiles(webRoot, "*.cs", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
        if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
        {
            continue;
        }

        var text = File.ReadAllText(file);
        if (!text.Contains("Controller", StringComparison.Ordinal))
        {
            continue;
        }

        endpoints.AddRange(ControllerParser.Parse(text, relative, global));
    }

    endpoints = endpoints
        .OrderBy(e => e.Route, StringComparer.OrdinalIgnoreCase)
        .ThenBy(e => e.Verb, StringComparer.Ordinal)
        .ToList();

    if (filter is not null)
    {
        endpoints = endpoints
            .Where(e => e.Route.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || e.Controller.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || e.File.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    if (asJson)
    {
        WriteJson(endpoints);
    }
    else
    {
        WriteMarkdown(endpoints, global, filter);
    }

    var mustCount = endpoints.Sum(e => e.Must.Count);
    if (check && mustCount > 0)
    {
        Console.Error.WriteLine($"有 {mustCount} 個必須處理的項目。");
        return 1;
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"掃描失敗：{ex.Message}");
    return 1;
}

// ── 輸出 ──────────────────────────────

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("API 清單：列出每個 endpoint 的路由、驗證、anti-forgery、rate limit 與參數（只讀取原始碼）。");
    writer.WriteLine();
    writer.WriteLine("用法：");
    writer.WriteLine("  dotnet run apis.cs                        列出所有 endpoint（Markdown 表格，依路由排序）");
    writer.WriteLine("  dotnet run apis.cs -- --filter comments   只列路由、controller 或檔案路徑包含指定文字的 endpoint");
    writer.WriteLine("  dotnet run apis.cs -- --json              改以 JSON 陣列輸出（可與 --filter 一起用）");
    writer.WriteLine("  dotnet run apis.cs -- --check             有「必須處理」的項目時回傳 1");
    writer.WriteLine("  dotnet run apis.cs -- --self-test         用內建的範例驗證解析規則");
    writer.WriteLine("  dotnet run apis.cs -- --help              顯示說明");
}

static void WriteJson(List<Endpoint> endpoints)
{
    var options = new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
    Console.WriteLine(JsonSerializer.Serialize(endpoints, options));
}

static void WriteMarkdown(List<Endpoint> endpoints, GlobalConfig global, string? filter)
{
    Console.WriteLine("# API 清單");
    Console.WriteLine();
    Console.WriteLine(global.RequiresLogin
        ? "Controller 預設需登入（Program.cs 的全域 AuthorizeFilter）；標了 [AllowAnonymous] 的才開放匿名。"
        : "Controller 沒有預設授權；沒有 [Authorize] 的 endpoint 都可以匿名呼叫。");
    Console.WriteLine(global.AutoValidateAntiforgery
        ? "Anti-forgery：全域自動驗證會改資料的方法。"
        : "Anti-forgery：沒有全域設定，每個 controller 要自己標 [AutoValidateAntiforgeryToken]。");
    Console.WriteLine(global.HasGlobalRateLimiter
        ? "Rate limit：有全域限流（規則見 Program.cs 的 GlobalLimiter）；表格只列另外指定的 policy。"
        : "Rate limit：沒有全域限流。");
    if (filter is not null)
    {
        Console.WriteLine($"篩選：路由、controller 或檔案包含「{filter}」。");
    }

    Console.WriteLine();
    Console.WriteLine("| 方法 | 路由 | 驗證 | Anti-forgery | Rate limit | 參數 | 目前使用者 | 位置 | 備註 |");
    Console.WriteLine("|---|---|---|---|---|---|---|---|---|");
    foreach (var e in endpoints)
    {
        var notes = e.Must.Select(m => "**必須處理：" + m + "**").Concat(e.Review.Select(r => "確認：" + r));
        Console.WriteLine(string.Join(" | ",
            "| " + e.Verb,
            "`" + Cell(e.Route) + "`",
            Cell(e.Authorization),
            Cell(AntiforgeryText(e)),
            Cell(e.RateLimit),
            Cell(string.Join(", ", e.Parameters.Select(p => $"{p.Name}:{p.Type}（{p.Source}）"))),
            Cell(CurrentUserText(e.CurrentUser)),
            Cell($"{e.Controller}.{e.Action}（{e.File}:{e.Line}）"),
            Cell(string.Join("；", notes))) + " |");
    }

    var anonymous = endpoints.Count(e => e.Access == "anonymous");
    var writes = endpoints.Where(e => e.IsUnsafeVerb).ToList();
    var unlimitedWrites = writes.Count(e => e.Access != "anonymous" && e.RateLimitPolicy is null);
    Console.WriteLine();
    Console.WriteLine($"共 {endpoints.Count} 個 endpoint：匿名 {anonymous}、需登入 {endpoints.Count - anonymous}；會改資料的方法（POST、PUT、PATCH、DELETE）{writes.Count} 個。");
    Console.WriteLine($"登入後才能呼叫、會改資料、而且沒有專屬 rate limit policy 的有 {unlimitedWrites} 個（全域限流怎麼對待登入的使用者，要看 Program.cs）。");

    WriteList("必須處理", endpoints.SelectMany(e => e.Must.Select(m => (e, m))).ToList());
    WriteList("要人工確認", endpoints.SelectMany(e => e.Review.Select(r => (e, r))).ToList());
}

static void WriteList(string title, List<(Endpoint Endpoint, string Text)> items)
{
    Console.WriteLine();
    Console.WriteLine($"## {title}（{items.Count}）");
    Console.WriteLine();
    if (items.Count == 0)
    {
        Console.WriteLine("沒有。");
        return;
    }

    foreach (var group in items.GroupBy(i => i.Text).OrderByDescending(g => g.Count()))
    {
        Console.WriteLine($"- {group.Key}");
        foreach (var (endpoint, _) in group)
        {
            Console.WriteLine($"  - {endpoint.Verb} `{endpoint.Route}`（{endpoint.File}:{endpoint.Line}）");
        }
    }
}

static string AntiforgeryText(Endpoint e) => e.Antiforgery switch
{
    "validate" => "驗證",
    "auto" => e.AntiforgeryValidated ? "驗證" : "不驗證（唯讀方法）",
    "ignore" => "明確略過",
    _ => "沒有設定",
};

static string CurrentUserText(string value) => value switch
{
    "handler" => "AuthorizeAsync",
    "current-user" => "有用到",
    _ => "沒有用到",
};

static string Cell(string value) => value.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

static string? FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "Involver.sln")))
        {
            return dir.FullName;
        }

        dir = dir.Parent;
    }

    return null;
}

// ── 型別 ──────────────────────────────

/// <summary>
/// Program.cs 裡會影響所有 controller 的設定。
/// </summary>
/// <param name="RequiresLogin">AddControllers 是否加了全域的 AuthorizeFilter</param>
/// <param name="AutoValidateAntiforgery">是否加了全域的 AutoValidateAntiforgeryTokenAttribute</param>
/// <param name="HasGlobalRateLimiter">AddRateLimiter 是否設定了 GlobalLimiter</param>
sealed record GlobalConfig(bool RequiresLogin, bool AutoValidateAntiforgery, bool HasGlobalRateLimiter)
{
    /// <summary>
    /// 從 Program.cs 的內容找出全域設定。
    /// </summary>
    /// <param name="programText">Program.cs 的內容</param>
    /// <returns>全域設定</returns>
    public static GlobalConfig Parse(string programText)
    {
        // 只看程式碼的 token：註解掉的設定不算數
        var code = string.Join(' ', CSharpSyntaxTree.ParseText(programText).GetRoot().DescendantTokens().Select(t => t.Text));
        return new(
            Regex.IsMatch(code, @"Filters \. Add \( new AuthorizeFilter\b"),
            Regex.IsMatch(code, @"Filters \. Add \( new AutoValidateAntiforgeryTokenAttribute\b"),
            Regex.IsMatch(code, @"\bGlobalLimiter ="));
    }
}

/// <summary>
/// 一個參數：名稱、型別與來源（route、query、body、form、header）。
/// </summary>
/// <param name="Name">參數名稱</param>
/// <param name="Type">型別（原始碼上的寫法）</param>
/// <param name="Source">來源</param>
sealed record ParameterInfo(string Name, string Type, string Source);

/// <summary>
/// 一個 endpoint（一個 HTTP 方法加一條路由）。
/// </summary>
sealed class Endpoint
{
    /// <summary>HTTP 方法；沒有標 HTTP 方法屬性時是 ANY。</summary>
    public required string Verb { get; init; }

    /// <summary>完整路由，以 / 開頭。</summary>
    public required string Route { get; init; }

    /// <summary>Controller 類別名稱。</summary>
    public required string Controller { get; init; }

    /// <summary>方法名稱。</summary>
    public required string Action { get; init; }

    /// <summary>檔案的 repo 相對路徑。</summary>
    public required string File { get; init; }

    /// <summary>方法所在的行號（從 1 起算）。</summary>
    public required int Line { get; init; }

    /// <summary>存取類型：anonymous、login、policy、roles。</summary>
    public required string Access { get; init; }

    /// <summary>驗證需求的說明文字。</summary>
    public required string Authorization { get; init; }

    /// <summary>Anti-forgery 的設定：validate、auto、ignore、none。</summary>
    public required string Antiforgery { get; init; }

    /// <summary>這個 HTTP 方法實際上會不會驗證 anti-forgery token。</summary>
    public required bool AntiforgeryValidated { get; init; }

    /// <summary>Rate limit 的說明文字。</summary>
    public required string RateLimit { get; init; }

    /// <summary>另外指定的 rate limit policy；沒有指定時是 null。</summary>
    public required string? RateLimitPolicy { get; init; }

    /// <summary>[RequestSizeLimit] 的參數；沒有標時是 null。</summary>
    public required string? RequestSizeLimit { get; init; }

    /// <summary>參數（不含 CancellationToken 與 [FromServices]）。</summary>
    public required List<ParameterInfo> Parameters { get; init; }

    /// <summary>方法裡怎麼用到目前使用者：handler（AuthorizeAsync）、current-user、none。</summary>
    public required string CurrentUser { get; init; }

    /// <summary>是不是會改資料的 HTTP 方法（POST、PUT、PATCH、DELETE）。</summary>
    public required bool IsUnsafeVerb { get; init; }

    /// <summary>必須處理的問題。</summary>
    public List<string> Must { get; } = [];

    /// <summary>要人工確認的地方。</summary>
    public List<string> Review { get; } = [];
}

/// <summary>
/// 一個屬性（attribute）：名稱與參數。
/// </summary>
/// <param name="Name">名稱，去掉命名空間與 Attribute 字尾</param>
/// <param name="Positional">依位置給的參數；字串常值取內容，其他保留原始寫法</param>
/// <param name="Named">具名的參數（Name = value）</param>
sealed record AttributeInfo(string Name, List<string> Positional, Dictionary<string, string> Named)
{
    /// <summary>
    /// 讀出宣告上的所有屬性。
    /// </summary>
    /// <param name="lists">宣告的 attribute list</param>
    /// <returns>屬性清單</returns>
    public static List<AttributeInfo> From(Microsoft.CodeAnalysis.SyntaxList<AttributeListSyntax> lists)
    {
        var result = new List<AttributeInfo>();
        foreach (var attribute in lists.SelectMany(l => l.Attributes))
        {
            var name = attribute.Name.ToString();
            var dot = name.LastIndexOf('.');
            if (dot >= 0)
            {
                name = name[(dot + 1)..];
            }

            if (name.EndsWith("Attribute", StringComparison.Ordinal) && name.Length > "Attribute".Length)
            {
                name = name[..^"Attribute".Length];
            }

            var positional = new List<string>();
            var named = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var argument in attribute.ArgumentList?.Arguments ?? default)
            {
                var value = ValueText(argument.Expression);
                if (argument.NameEquals is not null)
                {
                    named[argument.NameEquals.Name.Identifier.Text] = value;
                }
                else
                {
                    positional.Add(value);
                }
            }

            result.Add(new AttributeInfo(name, positional, named));
        }

        return result;
    }

    private static string ValueText(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : expression.ToString();
}

/// <summary>
/// 把 controller 的原始碼解析成 endpoint 清單。
/// </summary>
static class ControllerParser
{
    private static readonly string[] VerbAttributes = ["HttpGet", "HttpPost", "HttpPut", "HttpDelete", "HttpPatch", "HttpHead", "HttpOptions"];
    private static readonly HashSet<string> UnsafeVerbs = new(StringComparer.Ordinal) { "POST", "PUT", "DELETE", "PATCH" };
    private static readonly HashSet<string> SimpleTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "byte", "bool", "string", "double", "float", "decimal", "Guid", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "char",
    };

    /// <summary>
    /// 解析一個 C# 檔案裡的所有 controller。
    /// </summary>
    /// <param name="text">檔案內容</param>
    /// <param name="file">檔案的 repo 相對路徑</param>
    /// <param name="global">Program.cs 的全域設定</param>
    /// <returns>這個檔案裡的 endpoint</returns>
    public static List<Endpoint> Parse(string text, string file, GlobalConfig global)
    {
        var result = new List<Endpoint>();
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var classAttributes = AttributeInfo.From(cls.AttributeLists);
            if (!IsController(cls, classAttributes))
            {
                continue;
            }

            var className = cls.Identifier.Text;
            var controllerToken = className.EndsWith("Controller", StringComparison.Ordinal) ? className[..^"Controller".Length] : className;
            var classRoutes = classAttributes.Where(a => a.Name == "Route").Select(a => a.Positional.FirstOrDefault()).ToList();
            if (classRoutes.Count == 0)
            {
                classRoutes.Add(null);
            }

            var methodsByName = cls.Members.OfType<MethodDeclarationSyntax>().ToLookup(m => m.Identifier.Text, StringComparer.Ordinal);

            foreach (var method in cls.Members.OfType<MethodDeclarationSyntax>())
            {
                if (!method.Modifiers.Any(SyntaxKind.PublicKeyword) || method.Modifiers.Any(SyntaxKind.StaticKeyword))
                {
                    continue;
                }

                var methodAttributes = AttributeInfo.From(method.AttributeLists);
                if (methodAttributes.Any(a => a.Name == "NonAction"))
                {
                    continue;
                }

                var methodRoute = methodAttributes.Where(a => a.Name == "Route").Select(a => a.Positional.FirstOrDefault()).FirstOrDefault();
                var verbs = methodAttributes
                    .Where(a => VerbAttributes.Contains(a.Name))
                    .Select(a => (Verb: a.Name[4..].ToUpperInvariant(), Template: a.Positional.FirstOrDefault() ?? methodRoute))
                    .ToList();
                if (verbs.Count == 0)
                {
                    verbs.Add(("ANY", methodRoute));
                }

                var currentUser = CurrentUserUsage(method, methodsByName);
                var line = method.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                foreach (var classRoute in classRoutes)
                {
                    foreach (var (verb, template) in verbs)
                    {
                        var route = CombineRoute(classRoute, template, controllerToken, method.Identifier.Text);
                        result.Add(BuildEndpoint(verb, route, className, method, file, line, classAttributes, methodAttributes, global, currentUser));
                    }
                }
            }
        }

        return result;
    }

    private static bool IsController(ClassDeclarationSyntax cls, List<AttributeInfo> attributes)
    {
        if (cls.Modifiers.Any(SyntaxKind.AbstractKeyword) || cls.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return false;
        }

        if (attributes.Any(a => a.Name == "NonController"))
        {
            return false;
        }

        if (attributes.Any(a => a.Name == "ApiController"))
        {
            return true;
        }

        var bases = cls.BaseList?.Types.Select(t => t.Type.ToString()) ?? [];
        return cls.Identifier.Text.EndsWith("Controller", StringComparison.Ordinal)
            && bases.Any(b => b is "ControllerBase" or "Controller");
    }

    private static string CombineRoute(string? classTemplate, string? methodTemplate, string controllerToken, string actionName)
    {
        string template;
        if (methodTemplate is not null && (methodTemplate.StartsWith('/') || methodTemplate.StartsWith("~/", StringComparison.Ordinal)))
        {
            template = methodTemplate.TrimStart('~');
        }
        else
        {
            template = string.Join("/", new[] { classTemplate, methodTemplate }
                .Where(s => !string.IsNullOrEmpty(s))
                .Select(s => s!.Trim('/')));
        }

        template = template
            .Replace("[controller]", controllerToken, StringComparison.OrdinalIgnoreCase)
            .Replace("[action]", actionName, StringComparison.OrdinalIgnoreCase);
        return "/" + template.TrimStart('/');
    }

    private static Endpoint BuildEndpoint(
        string verb,
        string route,
        string className,
        MethodDeclarationSyntax method,
        string file,
        int line,
        List<AttributeInfo> classAttributes,
        List<AttributeInfo> methodAttributes,
        GlobalConfig global,
        string currentUser)
    {
        var isUnsafe = UnsafeVerbs.Contains(verb);

        // 驗證
        var classAnonymous = classAttributes.Any(a => a.Name == "AllowAnonymous");
        var methodAnonymous = methodAttributes.Any(a => a.Name == "AllowAnonymous");
        var authorizes = classAttributes.Concat(methodAttributes).Where(a => a.Name == "Authorize").ToList();
        var policies = authorizes
            .Select(a => a.Named.GetValueOrDefault("Policy") ?? a.Positional.FirstOrDefault())
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => p!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var roles = authorizes
            .Select(a => a.Named.GetValueOrDefault("Roles"))
            .Where(r => !string.IsNullOrEmpty(r))
            .Select(r => r!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        string access;
        string authorization;
        if (classAnonymous || methodAnonymous)
        {
            access = "anonymous";
            authorization = "匿名";
        }
        else if (policies.Count > 0)
        {
            access = "policy";
            authorization = "Policy：" + string.Join("、", policies);
        }
        else if (roles.Count > 0)
        {
            access = "roles";
            authorization = "角色：" + string.Join("、", roles);
        }
        else if (global.RequiresLogin || authorizes.Count > 0)
        {
            access = "login";
            authorization = "需登入";
        }
        else
        {
            access = "anonymous";
            authorization = "匿名（沒有任何授權設定）";
        }

        // Anti-forgery：方法的屬性優先於類別的
        var antiforgery = AntiforgeryMode(methodAttributes) ?? AntiforgeryMode(classAttributes) ?? (global.AutoValidateAntiforgery ? "auto" : "none");
        var validated = antiforgery == "validate" || (antiforgery == "auto" && (isUnsafe || verb == "ANY"));

        // Rate limit：方法的屬性優先於類別的
        var rateAttribute = methodAttributes.FirstOrDefault(a => a.Name is "EnableRateLimiting" or "DisableRateLimiting")
            ?? classAttributes.FirstOrDefault(a => a.Name is "EnableRateLimiting" or "DisableRateLimiting");
        string? ratePolicy = null;
        string rateLimit;
        if (rateAttribute is null)
        {
            rateLimit = global.HasGlobalRateLimiter ? "全域" : "無";
        }
        else if (rateAttribute.Name == "DisableRateLimiting")
        {
            rateLimit = "停用";
        }
        else
        {
            var expression = rateAttribute.Positional.FirstOrDefault() ?? "?";
            ratePolicy = expression[(expression.LastIndexOf('.') + 1)..];
            rateLimit = "Policy：" + ratePolicy;
        }

        var parameters = ReadParameters(method, route);
        var hasIdParameter = parameters.Any(p => IsIdName(p.Name));

        var endpoint = new Endpoint
        {
            Verb = verb,
            Route = route,
            Controller = className,
            Action = method.Identifier.Text,
            File = file,
            Line = line,
            Access = access,
            Authorization = authorization,
            Antiforgery = antiforgery,
            AntiforgeryValidated = validated,
            RateLimit = rateLimit,
            RateLimitPolicy = ratePolicy,
            RequestSizeLimit = methodAttributes.Concat(classAttributes).FirstOrDefault(a => a.Name == "RequestSizeLimit")?.Positional.FirstOrDefault(),
            Parameters = parameters,
            CurrentUser = currentUser,
            IsUnsafeVerb = isUnsafe,
        };

        // 必須處理
        if (classAnonymous && methodAttributes.Any(a => a.Name == "Authorize"))
        {
            endpoint.Must.Add("方法的 [Authorize] 沒有作用：類別的 [AllowAnonymous] 會蓋過它");
        }

        if (isUnsafe && !validated && antiforgery != "ignore")
        {
            endpoint.Must.Add("會改資料的方法沒有驗證 anti-forgery token（加 [AutoValidateAntiforgeryToken]；確定唯讀或有其他驗證時標 [IgnoreAntiforgeryToken] 並寫明原因）");
        }

        // 要人工確認
        if (verb == "ANY")
        {
            endpoint.Review.Add("沒有 HTTP 方法屬性，任何方法都能呼叫");
        }

        if (isUnsafe && antiforgery == "ignore")
        {
            endpoint.Review.Add("明確略過 anti-forgery：確認這個方法不會改資料，或有其他驗證（簽章、token）");
        }

        if (access == "anonymous" && isUnsafe)
        {
            endpoint.Review.Add("匿名可以呼叫的寫入：確認有去重與限流");
        }

        if (access == "anonymous" && !isUnsafe && hasIdParameter)
        {
            endpoint.Review.Add("匿名可以用 id 讀取：確認未公開或已刪除的內容不會被讀到");
        }

        if (access != "anonymous" && hasIdParameter && currentUser == "none")
        {
            endpoint.Review.Add("有 id 參數，但方法裡沒有用到目前使用者：確認擁有者檢查在哪裡做");
        }

        var responseCache = methodAttributes.FirstOrDefault(a => a.Name == "ResponseCache") ?? classAttributes.FirstOrDefault(a => a.Name == "ResponseCache");
        if (access != "anonymous" && responseCache is not null && IsSharedCache(responseCache))
        {
            endpoint.Review.Add("需登入的回應標了可共用的 [ResponseCache]：UseResponseCaching 排在 UseAuthorization 之前時，未登入的人會拿到快取的內容");
        }

        if (route.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) && !route.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase))
        {
            endpoint.Review.Add("路由不是 /api/v1/ 開頭（AGENTS.md 第 5 節）");
        }

        return endpoint;
    }

    private static bool IsSharedCache(AttributeInfo responseCache)
    {
        if (responseCache.Named.GetValueOrDefault("NoStore") == "true")
        {
            return false;
        }

        // 沒有寫 Location 時預設是 Any；用 CacheProfileName 的看不到實際設定，當成可共用
        var location = responseCache.Named.GetValueOrDefault("Location") ?? "Any";
        return location.EndsWith("Any", StringComparison.Ordinal);
    }

    private static string? AntiforgeryMode(List<AttributeInfo> attributes)
    {
        // 同一層同時有多個時，IgnoreAntiforgeryToken 的順序最後、會蓋過其他的
        if (attributes.Any(a => a.Name == "IgnoreAntiforgeryToken"))
        {
            return "ignore";
        }

        if (attributes.Any(a => a.Name == "ValidateAntiForgeryToken"))
        {
            return "validate";
        }

        return attributes.Any(a => a.Name == "AutoValidateAntiforgeryToken") ? "auto" : null;
    }

    private static List<ParameterInfo> ReadParameters(MethodDeclarationSyntax method, string route)
    {
        var result = new List<ParameterInfo>();
        foreach (var parameter in method.ParameterList.Parameters)
        {
            var type = parameter.Type?.ToString() ?? "?";
            if (type == "CancellationToken")
            {
                continue;
            }

            var attributes = AttributeInfo.From(parameter.AttributeLists);
            if (attributes.Any(a => a.Name == "FromServices"))
            {
                continue;
            }

            var name = parameter.Identifier.Text;
            var from = attributes.FirstOrDefault(a => a.Name.StartsWith("From", StringComparison.Ordinal))?.Name;
            string source;
            if (from is not null)
            {
                source = from[4..].ToLowerInvariant();
            }
            else if (RouteHasParameter(route, name))
            {
                source = "route";
            }
            else
            {
                // [ApiController] 的推斷：簡單型別來自 query，其他來自 body
                source = SimpleTypes.Contains(type.TrimEnd('?')) ? "query" : "body";
            }

            result.Add(new ParameterInfo(name, type, source));
        }

        return result;
    }

    private static bool RouteHasParameter(string route, string name)
    {
        var index = route.IndexOf("{" + name, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return false;
        }

        var next = index + name.Length + 1;
        return next < route.Length && route[next] is '}' or ':' or '?' or '=';
    }

    private static bool IsIdName(string name) =>
        name.Equals("id", StringComparison.OrdinalIgnoreCase)
        || name.Equals("token", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("Id", StringComparison.Ordinal)
        || name.EndsWith("ID", StringComparison.Ordinal);

    private static string CurrentUserUsage(MethodDeclarationSyntax method, ILookup<string, MethodDeclarationSyntax> methodsByName)
    {
        // 連同一個類別裡被呼叫的方法一起看，例如共用的 private helper
        var visited = new HashSet<MethodDeclarationSyntax>();
        var queue = new Queue<MethodDeclarationSyntax>();
        queue.Enqueue(method);
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            Microsoft.CodeAnalysis.SyntaxNode? body = current.Body ?? (Microsoft.CodeAnalysis.SyntaxNode?)current.ExpressionBody;
            if (body is null)
            {
                continue;
            }

            foreach (var identifier in body.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                var name = identifier.Identifier.Text;
                names.Add(name);
                foreach (var callee in methodsByName[name])
                {
                    queue.Enqueue(callee);
                }
            }
        }

        if (names.Contains("AuthorizeAsync"))
        {
            return "handler";
        }

        return names.Contains("GetUserId") || names.Contains("GetUserAsync") || names.Contains("User") ? "current-user" : "none";
    }
}

/// <summary>
/// 用內建的範例確認解析規則沒有壞掉。
/// </summary>
static class SelfTest
{
    private const string Sample = """
        [Route("api/v1/things")]
        [ApiController]
        [AutoValidateAntiforgeryToken]
        public class ThingsApiController(UserManager<InvolverUser> userManager) : ControllerBase
        {
            [HttpGet]
            [AllowAnonymous]
            public IActionResult GetThings([FromQuery] int page = 1) => Ok();

            [HttpGet("{id:int}")]
            [AllowAnonymous]
            public IActionResult GetThing(int id) => Ok();

            [HttpPut("{id:int}")]
            public Task<IActionResult> UpdateThingAsync(int id, [FromBody] ThingDto dto, CancellationToken cancellationToken) => SaveAsync(id);

            [HttpDelete("{id:int}")]
            public IActionResult DeleteThing(int id) => NoContent();

            [HttpGet("mine")]
            [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Any)]
            public IActionResult GetMine() => Ok(userManager.GetUserId(User));

            [HttpPost("/hooks/thing")]
            [IgnoreAntiforgeryToken]
            [AllowAnonymous]
            [EnableRateLimiting(RateLimitPolicies.PreviewAuth)]
            public IActionResult CreateHook([FromForm] HookDto dto) => Ok();

            private Task<IActionResult> SaveAsync(int id)
            {
                var userId = userManager.GetUserId(User);
                return Task.FromResult<IActionResult>(Ok(userId));
            }

            public class ThingDto { }
        }

        [AllowAnonymous]
        [Route("api/[controller]")]
        [ApiController]
        public class LegacyController : ControllerBase
        {
            [HttpPost("Save")]
            [Authorize]
            public IActionResult Save([FromBody] int[] ids) => Ok();

            [HttpGet("[action]/{id}")]
            public IActionResult Load(int id) => Ok();
        }
        """;

    /// <summary>
    /// 執行自我測試。
    /// </summary>
    /// <returns>全部通過回傳 0，否則回傳 1</returns>
    public static int Run()
    {
        var global = new GlobalConfig(RequiresLogin: true, AutoValidateAntiforgery: false, HasGlobalRateLimiter: true);
        var endpoints = ControllerParser.Parse(Sample, "Sample.cs", global);
        var failures = new List<string>();

        void Expect(bool condition, string description)
        {
            if (!condition)
            {
                failures.Add(description);
            }
        }

        Endpoint? Find(string verb, string route) => endpoints.FirstOrDefault(e => e.Verb == verb && e.Route == route);

        Expect(endpoints.Count == 8, $"應該解析出 8 個 endpoint，實際 {endpoints.Count} 個");

        var mine = Find("GET", "/api/v1/things/mine");
        Expect(mine is { Access: "login" } && mine.Review.Any(r => r.Contains("ResponseCache")), "GET /api/v1/things/mine：需登入卻可共用快取，要確認");

        var list = Find("GET", "/api/v1/things");
        Expect(list is { Access: "anonymous", AntiforgeryValidated: false }, "GET /api/v1/things：匿名、不驗證 anti-forgery");
        Expect(list?.Parameters is [{ Name: "page", Source: "query" }], "GET /api/v1/things：page 來自 query");
        Expect(list is { Review.Count: 0, Must.Count: 0 }, "GET /api/v1/things：沒有任何標記");

        var get = Find("GET", "/api/v1/things/{id:int}");
        Expect(get?.Parameters is [{ Name: "id", Source: "route" }], "GET /api/v1/things/{id:int}：id 來自 route");
        Expect(get?.Review.Any(r => r.Contains("匿名可以用 id 讀取")) == true, "GET /api/v1/things/{id:int}：要確認匿名讀取");

        var put = Find("PUT", "/api/v1/things/{id:int}");
        Expect(put is { Access: "login", AntiforgeryValidated: true, CurrentUser: "current-user" }, "PUT：需登入、驗證 anti-forgery、透過 private 方法用到目前使用者");
        Expect(put?.Parameters.Count == 2, "PUT：CancellationToken 不算參數");
        Expect(put is { Review.Count: 0, Must.Count: 0 }, "PUT：沒有任何標記");

        var delete = Find("DELETE", "/api/v1/things/{id:int}");
        Expect(delete is { CurrentUser: "none" } && delete.Review.Any(r => r.Contains("沒有用到目前使用者")), "DELETE：沒有用到目前使用者，要確認");

        var hook = Find("POST", "/hooks/thing");
        Expect(hook is { Access: "anonymous", Antiforgery: "ignore", RateLimitPolicy: "PreviewAuth" }, "POST /hooks/thing：絕對路由、匿名、略過 anti-forgery、有 rate limit policy");
        Expect(hook is { Must.Count: 0 } && hook.Review.Count == 2, "POST /hooks/thing：兩個要確認的項目，沒有必須處理的");

        var save = Find("POST", "/api/Legacy/Save");
        Expect(save is { Access: "anonymous" } && save.Must.Count == 2, "POST /api/Legacy/Save：[Authorize] 被蓋過、沒有 anti-forgery，共兩個必須處理");
        Expect(save?.Parameters is [{ Source: "body" }], "POST /api/Legacy/Save：陣列來自 body");
        Expect(save?.Review.Any(r => r.Contains("/api/v1/")) == true, "POST /api/Legacy/Save：路由不是 /api/v1/ 開頭");

        var load = Find("GET", "/api/Legacy/Load/{id}");
        Expect(load is not null, "GET /api/Legacy/Load/{id}：[controller] 與 [action] 換成實際名稱");

        if (failures.Count == 0)
        {
            Console.WriteLine("自我測試通過。");
            return 0;
        }

        Console.Error.WriteLine($"自我測試失敗 {failures.Count} 項：");
        foreach (var failure in failures)
        {
            Console.Error.WriteLine("  - " + failure);
        }

        return 1;
    }
}
