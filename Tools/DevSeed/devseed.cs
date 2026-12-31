#:project ../../DataAccess/DataAccess.csproj
#:property TargetFramework=net10.0
#:property PublishAot=false

// 開發用種子資料：在本機資料庫建立各種身分的測試帳號與少量作品，搭配登入頁的「以使用者 ID 登入」（只在 Development 顯示）
// 讓人或 Agent 不用密碼就能用不同身分驗證頁面與權限。
//
// 用法（在這個資料夾執行，需要 .NET 10 SDK 以上）：
//   dotnet run devseed.cs -- seed    清掉舊的種子資料後重新建立帳號、角色、作品、留言與追蹤
//   dotnet run devseed.cs -- list    列出測試帳號的 ID、身分與目前是否存在
//   dotnet run devseed.cs -- clean   刪除所有種子資料（包含用測試帳號登入後產生的成就、任務、通知、金幣紀錄）
//
// 連線字串：環境變數 INVOLVER_DEV_CONNECTION，預設為本機 .\SQLEXPRESS 的 Involver 資料庫。
// 這支工具會新增與刪除資料，只能連本機資料庫；連到其他主機會直接停止。
// 所有種子帳號的 ProfileID 都以 00000000-de00- 開頭，作品標題都以「[DEV]」開頭。
// 另外建立一批「看不到的內容」（被封鎖、已刪除、還沒發布、私人房間），標題與內文都有 VIS- 開頭的代碼，給 Tools/AuthzProbe 檢查有沒有從哪個入口露出來。
// 角色需要的 AspNetRoles 不存在時會自動建立（名稱與 Involver/Authorization/*/*Operations.cs 相同）。

using System.Text;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.ArticleModel;
using DataAccess.Models.CharacterModel;
using DataAccess.Models.ContentListModel;
using DataAccess.Models.NovelModel;
using DataAccess.Models.Recommendation;
using DataAccess.Models.StatisticalData;

using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;


Console.OutputEncoding = Encoding.UTF8;

const string DefaultConnectionString = @"Server=.\SQLEXPRESS;Database=Involver;Trusted_Connection=True;TrustServerCertificate=True";
const string Prefix = "00000000-de00-";
const string TitlePrefix = "[DEV] ";

var connectionString = Environment.GetEnvironmentVariable("INVOLVER_DEV_CONNECTION") ?? DefaultConnectionString;
var server = new SqlConnectionStringBuilder(connectionString).DataSource.Trim().ToLowerInvariant();
var isLocal = server.StartsWith('.') || server.StartsWith("(local") || server.StartsWith("localhost") || server.StartsWith("127.0.0.1")
    || server.StartsWith(Environment.MachineName.ToLowerInvariant());
if (!isLocal)
{
    Console.Error.WriteLine($"只能連本機資料庫，目前的主機是「{server}」。");
    return 1;
}

var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connectionString).Options;
var mode = args.FirstOrDefault() ?? string.Empty;
var now = DateTime.Now;

// ── 角色（與 Involver/Authorization/*/*Operations.cs 相同） ──────────────────────────────

string[] domains = ["Profile", "Payment", "ProfitSharing", "Novel", "Article", "Comment", "Message", "Voting"];
var administratorRoles = domains.Select(d => $"{d}Administrators").ToArray();
var managerRoles = domains.Select(d => $"{d}Managers").ToArray();

// ── 測試帳號 ──────────────────────────────

static string Id(int n) => $"{Prefix}0000-0000-{n:000000000000}";

var reader = Id(1);
var author = Id(2);
var professional = Id(3);
var banned = Id(4);
var administrator = Id(5);
var manager = Id(6);
var newcomer = Id(7);

DevAccount[] accounts =
[
    new(reader, "dev_讀者", "一般會員：有 1000 虛擬 In 幣、追蹤作者、留過言", []),
    new(author, "dev_作者", "創作者：4 部小說（其中一部有 3 章，兩部是同一個系列的主線與支線）、2 篇文章，創作者中心有資料", []),
    new(professional, "dev_特約作家", "Professional = true，1 部小說", []),
    new(banned, "dev_被封鎖", "Banned = true", []),
    new(administrator, "dev_總管理員", "擁有所有 *Administrators 角色（後台全部項目）", administratorRoles),
    new(manager, "dev_管理者", "擁有所有 *Managers 角色（後台部分項目）", managerRoles),
    new(newcomer, "dev_新會員", "今天剛註冊，什麼都沒做", []),
];

switch (mode)
{
    case "seed":
        await CleanAsync();
        await SeedAsync();
        await ListAsync();
        break;
    case "list":
        await ListAsync();
        break;
    case "clean":
        await CleanAsync();
        break;
    default:
        Console.WriteLine("用法：dotnet run devseed.cs -- seed | list | clean");
        return 2;
}

return 0;

// ── 建立 ──────────────────────────────

async Task SeedAsync()
{
    await using var context = new ApplicationDbContext(options);

    foreach (var account in accounts)
    {
        var isNew = account.Id == newcomer;
        context.Users.Add(new InvolverUser
        {
            Id = account.Id,
            UserName = account.Name,
            NormalizedUserName = account.Name.ToUpperInvariant(),
            Email = $"{account.Id}@example.test",
            NormalizedEmail = $"{account.Id}@EXAMPLE.TEST",
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString(),
        });
        context.Profiles.Add(new Profile
        {
            ProfileID = account.Id,
            UserName = account.Name,
            Introduction = $"【測試帳號】{account.Note}",
            EnrollmentDate = isNew ? now : now.AddDays(-120),
            LastTimeLogin = isNew ? now : now.AddDays(-1),
            Professional = account.Id == professional,
            Banned = account.Id == banned,
        });
        context.Missions.Add(new Missions { ProfileID = account.Id });
    }

    await context.SaveChangesAsync();

    // 角色：不存在就建立
    var roleNames = accounts.SelectMany(a => a.Roles).Distinct().ToList();
    var existingRoles = await context.Roles.Where(r => roleNames.Contains(r.Name!)).ToDictionaryAsync(r => r.Name!);
    foreach (var name in roleNames.Where(n => !existingRoles.ContainsKey(n)))
    {
        var role = new IdentityRole(name) { NormalizedName = name.ToUpperInvariant(), ConcurrencyStamp = Guid.NewGuid().ToString() };
        context.Roles.Add(role);
        existingRoles[name] = role;
    }

    foreach (var account in accounts)
    {
        foreach (var roleName in account.Roles)
        {
            context.UserRoles.Add(new IdentityUserRole<string> { UserId = account.Id, RoleId = existingRoles[roleName].Id });
        }
    }

    // 讀者的虛擬 In 幣：餘額與流水帳一致
    const decimal readerCoins = 1000;
    await context.SaveChangesAsync();
    await context.Profiles.Where(p => p.ProfileID == reader).ExecuteUpdateAsync(s => s.SetProperty(p => p.VirtualCoins, readerCoins));
    context.CoinTransactions.Add(new CoinTransaction
    {
        ProfileId = reader,
        CoinType = CoinType.Virtual,
        TransactionType = CoinTransactionType.AdminAdjust,
        Amount = readerCoins,
        BalanceAfter = readerCoins,
        CorrelationId = Guid.NewGuid(),
        Note = "devseed 測試帳號初始金幣",
        CreatedAt = DateTime.UtcNow,
    });

    // 作品：沿用 migration 建立的分類標籤（沒有就不掛）
    var category = await context.Tags.FirstOrDefaultAsync(t => t.IsCategory && t.Name == "奇幻")
        ?? await context.Tags.FirstOrDefaultAsync(t => t.IsCategory);

    Novel AddNovel(string ownerId, string title, int episodeCount, int ageDays)
    {
        var created = now.AddDays(-ageDays);
        var novel = new Novel
        {
            Title = $"{TitlePrefix}{title}",
            Introduction = $"【測試資料】{title}的故事簡介。",
            ProfileID = ownerId,
            CreateTime = created,
            UpdateTime = created.AddDays(episodeCount),
            Tags = category is null ? [] : [category],
            Episodes = Enumerable.Range(1, episodeCount).Select(e => new Episode
            {
                Title = $"第 {e} 章",
                Content = $"<p>【測試資料】{title} 第 {e} 章。</p>",
                OwnerID = ownerId,
                UpdateTime = created.AddDays(e),
            }).ToList(),
        };
        context.Novels.Add(novel);
        return novel;
    }

    Article AddArticle(string ownerId, string title, string body, int ageDays)
    {
        var article = new Article
        {
            Title = $"{TitlePrefix}{title}",
            Content = $"<p>{body}</p><p>【測試資料】</p>",
            ProfileID = ownerId,
            CreateTime = now.AddDays(-ageDays),
            UpdateTime = now.AddDays(-ageDays),
            Type = ArticleType.General,
        };
        context.Articles.Add(article);
        return article;
    }

    var novel = AddNovel(author, "測試小說：有三章", 3, 30);
    AddNovel(author, "測試小說：剛建立還沒有章節", 0, 1);
    AddNovel(professional, "特約作家的測試小說", 2, 60);
    var article = AddArticle(author, "測試文章：一般內容", "這是一篇用來驗證文章頁、留言與 Involve 的測試文章。", 5);
    AddArticle(author, "測試文章：長標題，當標題長到需要換行時列表應該只顯示兩行並以省略號結尾", "測試長標題與內文預覽。", 2);

    context.Comments.Add(new Comment { Content = "<p>【測試留言】小說寫得很好！</p>", ProfileID = reader, Novel = novel, UpdateTime = now.AddDays(-3) });
    context.Comments.Add(new Comment { Content = "<p>【測試留言】謝謝分享。</p>", ProfileID = reader, Article = article, UpdateTime = now.AddDays(-1) });
    context.Follows.Add(new Follow { FollowerID = reader, ProfileID = author, UpdateTime = now.AddDays(-10) });
    context.Follows.Add(new Follow { FollowerID = reader, Novel = novel, UpdateTime = now.AddDays(-10) });

    // 其他有擁有者的資源：讓 Tools/AuthzProbe 與人工測試可以驗證「別人不能改」
    var series = new Series
    {
        ProfileId = author,
        Title = $"{TitlePrefix}測試系列",
        Description = "【測試資料】有一部主線與一部支線的系列。",
        CreateTime = now.AddDays(-20),
        UpdateTime = now.AddDays(-20),
    };
    var mainLine = AddNovel(author, "測試主線：可以引用支線的結果", 1, 25);
    mainLine.Series = series;
    mainLine.SeriesRole = NovelSeriesRole.MainLine;
    var sideStory = AddNovel(author, "測試支線：開放角色募集", 1, 20);
    sideStory.Series = series;
    sideStory.SeriesRole = NovelSeriesRole.CanonSideStory;
    context.CharacterRecruitments.Add(new CharacterRecruitment
    {
        Novel = sideStory,
        Needs = "【測試資料】需要一位嚮導。",
        IsOpen = true,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow,
        Submissions =
        [
            new CharacterSubmission
            {
                ProfileId = reader,
                CharacterName = "測試嚮導",
                ValuesJson = "[]",
                Status = CharacterSubmissionStatus.Adopted,
                CreatedAt = DateTime.UtcNow,
                ReviewedAt = DateTime.UtcNow,
            },
        ],
    });
    context.CoreReaders.Add(new CoreReader { Series = series, ProfileId = reader, CreatedAt = DateTime.UtcNow });

    AddHiddenContent(context, category, series);

    var feedback = AddArticle(reader, "測試意見回饋", "這是一則測試用的意見回饋。", 4);
    feedback.Type = ArticleType.Feedback;

    // 作者在章節開放的安價，與讀者的回覆
    var ankaComment = new Comment
    {
        Content = "<p>【測試留言】接下來往哪裡走？</p>",
        ProfileID = author,
        Episode = novel.Episodes!.First(),
        UpdateTime = now.AddHours(-1),
        AnkaDeadline = now.AddDays(30),
    };
    context.Comments.Add(ankaComment);
    context.Messages.Add(new Message { Content = "<p>【測試回覆】往北走。</p>", ProfileID = reader, Comment = ankaComment, UpdateTime = now });
    context.Messages.Add(new Message { Content = "<p>【測試回覆】謝謝，還有別的想法嗎？</p>", ProfileID = author, Comment = ankaComment, UpdateTime = now });

    // 讀者的清單：稍後觀看，以及公開、私人、已刪除（還在復原期限內）的自訂清單各一份
    void AddList(string title, ContentListKind kind, ContentListVisibility visibility, bool isDeleted)
    {
        context.ContentLists.Add(new ContentList
        {
            ProfileId = reader,
            Kind = kind,
            Visibility = visibility,
            Title = title,
            CreateTime = now.AddDays(-2),
            UpdateTime = now,
            IsDeleted = isDeleted,
            Items = [new ContentListItem { Novel = novel, SortOrder = 1, AddedTime = now }],
        });
    }

    AddList("稍後觀看", ContentListKind.WatchLater, ContentListVisibility.Private, isDeleted: false);
    AddList($"{TitlePrefix}公開清單", ContentListKind.Custom, ContentListVisibility.Public, isDeleted: false);
    AddList($"{TitlePrefix}私人清單", ContentListKind.Custom, ContentListVisibility.Private, isDeleted: false);
    AddList($"{TitlePrefix}已刪除的清單", ContentListKind.Custom, ContentListVisibility.Private, isDeleted: true);

    await context.SaveChangesAsync();
    Console.WriteLine($"已建立 {accounts.Length} 個測試帳號、5 部小說、2 篇文章、1 則意見回饋、1 個系列、4 份清單，以及 AuthzProbe 用的看不到的內容。");
}

// 被封鎖、已刪除、還沒發布的內容與私人房間各一份，底下有讀者的評論、回覆、投票、追蹤、清單等資料：
// 作品看不到時，這些資料的入口（個人頁、清單、系列）也不能露出它。瀏覽數設得很高，條件漏掉時會排在列表最前面
void AddHiddenContent(ApplicationDbContext context, Tag? category, Series series)
{
    const int highViews = 99999;
    var list = new ContentList
    {
        ProfileId = reader,
        Kind = ContentListKind.Custom,
        Visibility = ContentListVisibility.Public,
        Title = $"{TitlePrefix}可見性測試清單",
        CreateTime = now.AddDays(-3),
        UpdateTime = now.AddDays(-3),
        Items = [],
    };
    context.ContentLists.Add(list);

    void AddThread(string code, Action<Comment> attach, bool isBlocked = false)
    {
        var comment = new Comment { Content = $"<p>{code} 評論</p>", ProfileID = reader, UpdateTime = now, Block = isBlocked };
        attach(comment);
        // 只封鎖評論時，底下的回覆本身沒有被封鎖，照常顯示，所以不帶代碼
        var message = new Message { Content = isBlocked ? "<p>【測試回覆】評論被封鎖，這則回覆沒有。</p>" : $"<p>{code} 回覆</p>", ProfileID = reader, Comment = comment, UpdateTime = now };
        context.Messages.Add(message);
        context.Agrees.Add(new Agree { Comment = comment, ProfileID = author, UpdateTime = now });
        context.Agrees.Add(new Agree { Message = message, ProfileID = author, UpdateTime = now });
    }

    Episode AddEpisode(string code, Novel novel, DateTime publishAt, bool isDeleted = false)
    {
        var episode = new Episode
        {
            Title = $"{code} 章節",
            Content = $"<p>【測試資料】{code} 內文。</p>",
            OwnerID = author,
            Novel = novel,
            UpdateTime = now,
            PublishAt = publishAt,
            IsScheduled = publishAt > DateTime.UtcNow,
            IsDeleted = isDeleted,
            NotifiedAt = DateTime.UtcNow,
            HasVoting = true,
        };
        var option = new NormalOption { OwnerID = author, Content = $"{code} 選項一" };
        context.Votings.Add(new Voting
        {
            OwnerID = author,
            Title = $"{code} 投票",
            Episode = episode,
            CreateTime = now,
            DeadLine = now.AddDays(30),
            Limit = LimitType.Time,
            Policy = PolicyType.Equality,
            NormalOptions = [option, new NormalOption { OwnerID = author, Content = $"{code} 選項二" }],
        });
        context.Votes.Add(new Vote { OwnerID = reader, NormalOption = option, CreatedAt = DateTime.UtcNow, CoinType = CoinType.Virtual });
        context.EpisodeReads.Add(new EpisodeRead { ProfileId = reader, Episode = episode, FirstReadAt = DateTime.UtcNow, LastReadAt = DateTime.UtcNow });
        AddThread(code, c => c.Episode = episode);
        return episode;
    }

    Novel AddNovel(string code, bool isBlocked, bool isDeleted, bool isPrivate = false)
    {
        var novel = new Novel
        {
            Title = $"{TitlePrefix}{code} 小說",
            Introduction = $"【測試資料】{code} 簡介。",
            ProfileID = author,
            CreateTime = now,
            UpdateTime = now,
            Block = isBlocked,
            Visibility = isPrivate ? NovelVisibility.MembersOnly : NovelVisibility.Public,
            IsDeleted = isDeleted,
            TotalViews = highViews,
            DailyView = highViews,
            Series = series,
            SeriesRole = NovelSeriesRole.CanonSideStory,
            Tags = category is null ? [] : [category],
        };
        context.Follows.Add(new Follow { FollowerID = reader, Novel = novel, UpdateTime = now });
        context.Involvings.Add(new Involving { InvolverID = reader, Novel = novel, Value = 10, TotalValue = 10, LastTime = now });
        context.ContentLikes.Add(new ContentLike { ProfileId = reader, Novel = novel, CreateTime = now });
        context.Set<NovelViewer>().Add(new NovelViewer { ProfileID = reader, Novel = novel, ViewDate = now });
        list.Items!.Add(new ContentListItem { Novel = novel, SortOrder = list.Items.Count + 1, AddedTime = now });
        AddThread(code, c => c.Novel = novel);
        AddEpisode(code, novel, DateTime.UtcNow.AddHours(-1));
        return novel;
    }

    void AddArticle(string code, ArticleType type, string ownerId, bool isBlocked, bool isDeleted)
    {
        var article = new Article
        {
            Title = $"{TitlePrefix}{code} 文章",
            Content = $"<p>【測試資料】{code} 內文。</p>",
            ProfileID = ownerId,
            CreateTime = now,
            UpdateTime = now,
            Type = type,
            Block = isBlocked,
            IsDeleted = isDeleted,
            TotalViews = highViews,
            DailyView = highViews,
            NotifiedAt = DateTime.UtcNow,
        };
        AddThread(code, c => c.Article = article);
        if (type == ArticleType.General)
        {
            article.Series = series;
            context.Involvings.Add(new Involving { InvolverID = reader, Article = article, Value = 10, TotalValue = 10, LastTime = now });
            context.ContentLikes.Add(new ContentLike { ProfileId = reader, Article = article, CreateTime = now });
            context.Set<ArticleViewer>().Add(new ArticleViewer { ProfileID = reader, Article = article, ViewDate = now });
            list.Items!.Add(new ContentListItem { Article = article, SortOrder = list.Items.Count + 1, AddedTime = now });
        }
    }

    AddNovel("VIS-NOVEL-BLOCKED", isBlocked: true, isDeleted: false);
    AddNovel("VIS-NOVEL-DELETED", isBlocked: false, isDeleted: true);

    // 私人房間（Issue #396）：讀者是成員，其他會員不是
    var privateNovel = AddNovel("VIS-NOVEL-PRIVATE", isBlocked: false, isDeleted: false, isPrivate: true);
    context.NovelMembers.Add(new NovelMember { Novel = privateNovel, ProfileId = reader, JoinedAt = DateTime.UtcNow });

    // 所有人都能看、只有成員能發言的小說：讀者是成員，新會員可以投票但不能評論
    var membersComment = new Novel
    {
        Title = $"{TitlePrefix}只有成員能發言的小說",
        Introduction = "【測試資料】所有人都能閱讀與投票，只有成員能評論。",
        ProfileID = author,
        CreateTime = now.AddDays(-14),
        UpdateTime = now.AddDays(-14),
        CommentPolicy = NovelCommentPolicy.MembersOnly,
        Tags = category is null ? [] : [category],
    };
    context.NovelMembers.Add(new NovelMember { Novel = membersComment, ProfileId = reader, JoinedAt = DateTime.UtcNow });
    var membersEpisode = new Episode { Title = "第 1 章", Content = "<p>【測試資料】公開的跑團過程。</p>", OwnerID = author, Novel = membersComment, UpdateTime = now.AddDays(-14), NotifiedAt = DateTime.UtcNow };
    context.Comments.Add(new Comment { Content = "<p>【測試評論】成員的行動。</p>", ProfileID = reader, Episode = membersEpisode, UpdateTime = now });

    // 公開小說裡看不到的章節與被封鎖的評論；小說本身是公開的，所以不帶代碼
    var open = new Novel
    {
        Title = $"{TitlePrefix}可見性測試：公開的小說",
        Introduction = "【測試資料】裡面有排定中與已刪除的章節。",
        ProfileID = author,
        CreateTime = now.AddDays(-15),
        UpdateTime = now.AddDays(-15),
        Tags = category is null ? [] : [category],
    };
    context.Follows.Add(new Follow { FollowerID = reader, Novel = open, UpdateTime = now });
    var openEpisode = new Episode { Title = "第 1 章", Content = "<p>【測試資料】公開的章節。</p>", OwnerID = author, Novel = open, UpdateTime = now.AddDays(-15), NotifiedAt = DateTime.UtcNow };
    AddThread("VIS-COMMENT-BLOCKED", c => c.Episode = openEpisode, isBlocked: true);
    AddEpisode("VIS-EP-DELETED", open, DateTime.UtcNow.AddHours(-2), isDeleted: true);
    AddEpisode("VIS-EP-SCHEDULED", open, DateTime.UtcNow.AddYears(1));

    foreach (var (name, type, ownerId) in new[] { ("ARTICLE", ArticleType.General, author), ("FEEDBACK", ArticleType.Feedback, author), ("NOTICE", ArticleType.Announcement, administrator) })
    {
        AddArticle($"VIS-{name}-BLOCKED", type, ownerId, isBlocked: true, isDeleted: false);
        AddArticle($"VIS-{name}-DELETED", type, ownerId, isBlocked: false, isDeleted: true);
    }
}

// ── 列出 ──────────────────────────────

async Task ListAsync()
{
    await using var context = new ApplicationDbContext(options);
    var existing = await context.Profiles.Where(p => p.ProfileID.StartsWith(Prefix)).Select(p => p.ProfileID).ToListAsync();

    Console.WriteLine();
    Console.WriteLine("登入頁「以使用者 ID 登入」（只在 Development 顯示）貼上 ID 即可登入：");
    Console.WriteLine();
    Console.WriteLine("| 使用者 ID | 名稱 | 身分 | 存在 |");
    Console.WriteLine("|---|---|---|---|");
    foreach (var account in accounts)
    {
        Console.WriteLine($"| `{account.Id}` | {account.Name} | {account.Note} | {(existing.Contains(account.Id) ? "是" : "否")} |");
    }
}

// ── 清除 ──────────────────────────────

async Task CleanAsync()
{
    await using var context = new ApplicationDbContext(options);
    var like = $"{Prefix}%";
    var count = await context.Profiles.CountAsync(p => p.ProfileID.StartsWith(Prefix));

    // 種子作品底下的資料（其他會員對它們的留言、觀看、追蹤等）
    await context.Database.ExecuteSqlRawAsync("""
        DECLARE @novels TABLE (Id int PRIMARY KEY);
        DECLARE @articles TABLE (Id int PRIMARY KEY);
        INSERT INTO @novels SELECT NovelID FROM Novels WHERE ProfileID LIKE {0};
        INSERT INTO @articles SELECT ArticleID FROM Articles WHERE ProfileID LIKE {0};

        -- 評論投票參照評論（外鍵是 NoAction，Issue #426），要先解除才能刪評論；投票本身跟著章節刪除
        UPDATE Votings SET CommentID = NULL WHERE OwnerID LIKE {0};
        -- 按讚參照評論與回覆（外鍵是 NoAction），要先刪，評論才能連同回覆一起刪除
        DECLARE @comments TABLE (Id int PRIMARY KEY);
        INSERT INTO @comments SELECT CommentID FROM Comments WHERE ProfileID LIKE {0}
            OR NovelID IN (SELECT Id FROM @novels)
            OR EpisodeID IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels))
            OR ArticleID IN (SELECT Id FROM @articles);
        DELETE FROM Agrees WHERE CommentID IN (SELECT Id FROM @comments)
            OR MessageID IN (SELECT m.MessageID FROM Messages m WHERE m.ProfileID LIKE {0} OR m.CommentID IN (SELECT Id FROM @comments));
        DELETE FROM Comments WHERE NovelID IN (SELECT Id FROM @novels)
            OR EpisodeID IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels))
            OR ArticleID IN (SELECT Id FROM @articles);
        DELETE FROM Follows WHERE NovelID IN (SELECT Id FROM @novels);
        -- 清單項目參照清單與作品（外鍵都是 NoAction），要在刪清單、作品之前刪；清單與喜歡本身由下面依外鍵刪除
        DELETE FROM ContentListItems WHERE NovelId IN (SELECT Id FROM @novels) OR ArticleId IN (SELECT Id FROM @articles)
            OR ContentListId IN (SELECT ContentListId FROM ContentLists WHERE ProfileId LIKE {0});
        DELETE FROM ContentLikes WHERE NovelId IN (SELECT Id FROM @novels) OR ArticleId IN (SELECT Id FROM @articles);
        DELETE FROM Involvings WHERE NovelID IN (SELECT Id FROM @novels) OR ArticleID IN (SELECT Id FROM @articles);
        DELETE FROM NovelViewer WHERE NovelID IN (SELECT Id FROM @novels);
        DELETE FROM ArticleViewer WHERE ArticleID IN (SELECT Id FROM @articles);
        DELETE FROM Views WHERE NovelId IN (SELECT Id FROM @novels) OR ArticleId IN (SELECT Id FROM @articles);
        DELETE FROM EpisodeReads WHERE EpisodeId IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels));
        DELETE FROM NovelTaggings WHERE NovelID IN (SELECT Id FROM @novels);
        DELETE FROM ArticleTaggings WHERE ArticleID IN (SELECT Id FROM @articles);
        -- 支線指定的主線章節與角色出場紀錄參照章節（外鍵是 NoAction，Issue #340），要在刪章節之前清掉
        UPDATE Novels SET AnchorEpisodeID = NULL
            WHERE AnchorEpisodeID IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels));
        DELETE FROM EpisodeCharacters WHERE EpisodeId IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels));
        DELETE FROM EpisodeCitations WHERE NovelId IN (SELECT Id FROM @novels)
            OR EpisodeId IN (SELECT e.EpisodeID FROM Episodes e WHERE e.NovelID IN (SELECT Id FROM @novels))
            OR VotingId IN (SELECT v.VotingID FROM Votings v JOIN Episodes e ON e.EpisodeID = v.EpisodeID WHERE e.NovelID IN (SELECT Id FROM @novels));
        -- 選票參照投票選項（外鍵是 NoAction），有人投過票時要先刪，章節才能連同投票一起刪除
        DELETE FROM Votes WHERE NormalOptionID IN (SELECT o.NormalOptionID FROM NormalOptions o
            JOIN Votings v ON v.VotingID = o.VotingID JOIN Episodes e ON e.EpisodeID = v.EpisodeID WHERE e.NovelID IN (SELECT Id FROM @novels));
        DELETE FROM Episodes WHERE NovelID IN (SELECT Id FROM @novels);
        DELETE FROM Novels WHERE NovelID IN (SELECT Id FROM @novels);
        DELETE FROM Articles WHERE ArticleID IN (SELECT Id FROM @articles);
        """, like);

    // 其他參照會員的表（登入後產生的成就、任務、通知、金幣紀錄等）：依單欄外鍵逐一刪除
    await context.Database.ExecuteSqlRawAsync("""
        DECLARE @sql nvarchar(max) = N'';
        SELECT @sql += N'DELETE FROM ' + QUOTENAME(OBJECT_SCHEMA_NAME(fk.parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(fk.parent_object_id))
            + N' WHERE ' + QUOTENAME(c.name) + N' LIKE @like;' + CHAR(10)
        FROM sys.foreign_keys fk
        JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
        JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
        WHERE OBJECT_NAME(fk.referenced_object_id) IN ('Profiles', 'AspNetUsers')
          AND OBJECT_NAME(fk.parent_object_id) NOT IN ('Profiles', 'AspNetUsers', 'Novels', 'Articles', 'Tags')
          AND (SELECT COUNT(*) FROM sys.foreign_key_columns x WHERE x.constraint_object_id = fk.object_id) = 1;
        EXEC sp_executesql @sql, N'@like nvarchar(50)', @like = {0};
        """, like);

    await context.Database.ExecuteSqlRawAsync("UPDATE Tags SET CreatorProfileID = NULL WHERE CreatorProfileID LIKE {0}", like);
    await context.Profiles.Where(p => p.ProfileID.StartsWith(Prefix)).ExecuteDeleteAsync();
    await context.Users.Where(u => u.Id.StartsWith(Prefix)).ExecuteDeleteAsync();
    Console.WriteLine($"已清除種子資料：{count} 個測試帳號。");
}

/// <summary>
/// 一個測試帳號
/// </summary>
/// <param name="Id">ProfileID 與 AspNetUsers.Id</param>
/// <param name="Name">使用者名稱</param>
/// <param name="Note">身分說明</param>
/// <param name="Roles">擁有的角色</param>
record DevAccount(string Id, string Name, string Note, string[] Roles);
