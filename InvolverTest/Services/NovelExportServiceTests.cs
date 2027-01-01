using System;
using System.Linq;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Services;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>
/// <see cref="NovelExportService"/> 的測試
/// </summary>
[TestFixture]
public class NovelExportServiceTests
{
    private const string AuthorId = "author";
    private const string PlayerId = "player";
    private const int NovelId = 1;

    private SqliteTestDatabase _database = null!;

    [SetUp]
    public void SetUp()
    {
        _database = new SqliteTestDatabase();
        using var context = _database.CreateContext();
        context.Users.Add(new InvolverUser { Id = AuthorId, UserName = AuthorId });
        context.Users.Add(new InvolverUser { Id = PlayerId, UserName = PlayerId });
        context.Profiles.Add(new Profile { ProfileID = AuthorId, UserName = AuthorId, SeqNo = 1 });
        context.Profiles.Add(new Profile { ProfileID = PlayerId, UserName = PlayerId, SeqNo = 2 });
        context.Novels.Add(new Novel { NovelID = NovelId, Title = "測試小說", Introduction = "作品介紹", ProfileID = AuthorId, Visibility = NovelVisibility.MembersOnly });
        context.Novels.Add(new Novel { NovelID = 2, Title = "別的小說", Introduction = "別的介紹", ProfileID = AuthorId });
        context.SaveChanges();
    }

    [TearDown]
    public void TearDown()
    {
        _database.Dispose();
    }

    [Test]
    public async Task ExportAsync_WithSeveralEpisodes_ListsPublishedEpisodesInOrder()
    {
        AddEpisode(1, "第一章");
        AddEpisode(2, "刪除的章節", e => e.IsDeleted = true);
        AddEpisode(3, "排定的章節", e => e.PublishAt = DateTime.UtcNow.AddDays(1));
        AddEpisode(4, "第二章", e => e.PublishAt = DateTime.UtcNow.AddDays(-1));
        AddEpisode(5, "別的章節", e => e.NovelID = 2);

        var markdown = await ExportAsync();

        var headings = markdown.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('#'));
        Assert.That(headings, Is.EqualTo(new[] { "# 測試小說", "## 第一章", "## 第二章" }));
        Assert.That(markdown, Does.Contain("作品介紹").And.Contain("第一章的正文"));
        Assert.That(markdown, Does.Not.Contain("刪除的章節").And.Not.Contain("排定的章節").And.Not.Contain("別的"));
    }

    [Test]
    public async Task ExportAsync_WithPlayerComment_IncludesNameDiceAndReplies()
    {
        AddEpisode(1, "第一章");
        AddComment(new Comment
        {
            Content = "<p>我要撬開門鎖</p>",
            ProfileID = PlayerId,
            EpisodeID = 1,
            Dices = [new Dice { Sides = 20, Value = 3 }, new Dice { Sides = 20, Value = 15 }, new Dice { Sides = 0, Value = 0 }],
            Messages =
            [
                // 後來編輯過的回覆仍然照發表的順序
                new Message { Content = "門開了", ProfileID = AuthorId, UpdateTime = DateTime.Now },
                new Message { Content = "帳號刪除前的回覆", ProfileID = null, UpdateTime = DateTime.Now.AddHours(-1) },
            ],
        });

        var markdown = await ExportAsync();

        AssertInOrder(markdown, "### 評論", "#### player", "我要撬開門鎖", "🎲 2D20：3、15（合計 18）", "##### 回覆", "- author：門開了", "- 已刪除的帳號：帳號刪除前的回覆");
        Assert.That(markdown, Does.Not.Contain("D0"));
    }

    [Test]
    public async Task ExportAsync_WithEpisodeAndCommentVotings_PutsEachWhereItBelongs()
    {
        AddEpisode(1, "第一章");
        var commentId = AddComment(new Comment { Content = "<p>接下來往哪走？</p>", ProfileID = AuthorId, EpisodeID = 1 });
        // 已經過了期限、排程還沒結束的投票，匯出時要顯示結果
        AddVoting("評論的投票", commentId, DateTime.Now.AddMinutes(-1));
        AddVoting("章節的投票", null, DateTime.Now.AddDays(1));

        var markdown = await ExportAsync();

        AssertInOrder(markdown, "### 投票", "**章節的投票**", "投票中，", "### 評論", "接下來往哪走？", "##### 投票", "**評論的投票**", "- 往北走：1 票（100%），**被選中**");
    }

    [Test]
    public async Task ExportAsync_WithDrawnAnka_ListsAnkaSeparatelyFromReplies()
    {
        AddEpisode(1, "第一章");
        AddComment(new Comment
        {
            Content = "<p>開放安價</p>",
            ProfileID = AuthorId,
            EpisodeID = 1,
            AnkaDeadline = DateTime.Now.AddHours(-1),
            AnkaDrawnAt = DateTime.Now,
            Messages =
            [
                new Message { Content = "往北走", ProfileID = PlayerId, IsAnka = true, IsAnkaAdopted = true, IsAnkaDrawn = true },
                new Message { Content = "期待下一章", ProfileID = PlayerId },
            ],
        });

        var markdown = await ExportAsync();

        AssertInOrder(markdown, "##### 安價", "- **#1 抽中** player：往北走", "##### 回覆", "- player：期待下一章");
    }

    [Test]
    public async Task ExportAsync_WithBlockedCommentAndReply_HidesContent()
    {
        AddEpisode(1, "第一章");
        var commentId = AddComment(new Comment
        {
            Content = "<p>違規評論</p>",
            ProfileID = PlayerId,
            EpisodeID = 1,
            Block = true,
            AnkaDeadline = DateTime.Now.AddHours(-1),
            Dices = [new Dice { Sides = 20, Value = 3 }],
            Messages =
            [
                new Message { Content = "違規回覆", ProfileID = PlayerId, Block = true },
                new Message { Content = "正常的安價", ProfileID = AuthorId, IsAnka = true },
            ],
        });
        AddVoting("違規投票", commentId, DateTime.Now.AddDays(1));

        var markdown = await ExportAsync();

        AssertInOrder(markdown, "#### player", "（已封鎖）", "##### 回覆", "- player：（已封鎖）", "- author：正常的安價");
        Assert.That(markdown, Does.Not.Contain("違規").And.Not.Contain("🎲").And.Not.Contain("##### 安價"));
    }

    [Test]
    public async Task ExportAsync_WithCommentsOnNovelPage_PutsThemAtTheEnd()
    {
        AddComment(new Comment { Content = "<p>我的角色卡</p>", ProfileID = PlayerId, NovelID = NovelId });
        AddComment(new Comment { Content = "<p>別部作品的評論</p>", ProfileID = PlayerId, NovelID = 2 });
        AddEpisode(1, "第一章");

        var markdown = await ExportAsync();

        AssertInOrder(markdown, "## 第一章", "## 作品頁的評論", "### player", "我的角色卡");
        Assert.That(markdown, Does.Not.Contain("別部作品的評論"));
    }

    /// <summary>
    /// 匯出測試小說
    /// </summary>
    /// <returns>Markdown</returns>
    private async Task<string> ExportAsync()
    {
        using var context = _database.CreateContext();
        var service = new NovelExportService(
            context,
            new AnkaService(context, TimeProvider.System),
            new VotingEndService(context, TimeZoneInfo.Local),
            TimeProvider.System);
        return await service.ExportAsync(await context.Novels.AsNoTracking().SingleAsync(n => n.NovelID == NovelId));
    }

    /// <summary>
    /// 新增一章，正文是「標題＋的正文」
    /// </summary>
    /// <param name="id">章節 ID</param>
    /// <param name="title">標題</param>
    /// <param name="configure">修改其他欄位</param>
    private void AddEpisode(int id, string title, Action<Episode>? configure = null)
    {
        using var context = _database.CreateContext();
        var episode = new Episode { EpisodeID = id, Title = title, Content = $"<p>{title}的正文</p>", OwnerID = AuthorId, NovelID = NovelId };
        configure?.Invoke(episode);
        context.Episodes.Add(episode);
        context.SaveChanges();
    }

    /// <summary>
    /// 新增一則評論
    /// </summary>
    /// <param name="comment">評論</param>
    /// <returns>評論 ID</returns>
    private int AddComment(Comment comment)
    {
        using var context = _database.CreateContext();
        context.Comments.Add(comment);
        context.SaveChanges();
        return comment.CommentID;
    }

    /// <summary>
    /// 在第 1 章新增限時投票，第一個選項有一票
    /// </summary>
    /// <param name="title">標題</param>
    /// <param name="commentId">投票所在的評論；章節投票為 null</param>
    /// <param name="deadLine">期限</param>
    private void AddVoting(string title, int? commentId, DateTime deadLine)
    {
        using var context = _database.CreateContext();
        context.Votings.Add(new Voting
        {
            Title = title,
            EpisodeID = 1,
            CommentID = commentId,
            OwnerID = AuthorId,
            Policy = PolicyType.Equality,
            Limit = LimitType.Time,
            DeadLine = deadLine,
            CreateTime = DateTime.Now,
            NormalOptions =
            [
                new NormalOption { Content = "往北走", OwnerID = AuthorId, Votes = [new Vote { OwnerID = PlayerId, Value = 0 }] },
                new NormalOption { Content = "往南走", OwnerID = AuthorId },
            ],
        });
        context.SaveChanges();
    }

    /// <summary>
    /// 每段文字都要出現，而且順序相同
    /// </summary>
    /// <param name="markdown">匯出的內容</param>
    /// <param name="parts">依序出現的文字</param>
    private static void AssertInOrder(string markdown, params string[] parts)
    {
        var position = 0;
        foreach (var part in parts)
        {
            var index = markdown.IndexOf(part, position, StringComparison.Ordinal);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), $"找不到「{part}」，或順序不對：\n{markdown}");
            position = index + part.Length;
        }
    }
}
