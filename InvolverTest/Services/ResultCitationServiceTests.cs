using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services;
using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NSubstitute;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 影響回流（Issue #340）：主線章節引用正典支線的投票或整條支線，通知選了被選中選項的讀者與 Involve 過支線的讀者
    /// </summary>
    [TestFixture]
    public class ResultCitationServiceTests
    {
        private const string AuthorId = "author";
        private const string ChosenA = "chosen-a";
        private const string ChosenB = "chosen-b";
        private const string OtherVoter = "other-voter";
        private const string Funder = "funder";

        /// <summary>主線，章節 101（已發布）、102（排定中）</summary>
        private const int MainLineId = 10;

        /// <summary>正典支線，章節 201；投票 1 已結束、投票 2 進行中</summary>
        private const int CanonId = 20;

        /// <summary>IF／番外，章節 301；投票 3 已結束</summary>
        private const int IfId = 30;

        private SqliteTestDatabase _database = null!;
        private INotificationSetter _notifications = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _notifications = Substitute.For<INotificationSetter>();
            using var context = _database.CreateContext();
            var seqNo = 0;
            foreach (var id in new[] { AuthorId, ChosenA, ChosenB, OtherVoter, Funder })
            {
                context.Users.Add(new InvolverUser { Id = id, UserName = id });
                context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = ++seqNo });
            }

            var series = new Series { ProfileId = AuthorId, Title = "系列", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.Add(series);
            await context.SaveChangesAsync();

            AddNovel(context, MainLineId, series.SeriesId, NovelSeriesRole.MainLine);
            AddNovel(context, CanonId, series.SeriesId, NovelSeriesRole.CanonSideStory);
            AddNovel(context, IfId, series.SeriesId, NovelSeriesRole.IfStory);
            var past = DateTime.UtcNow.AddDays(-1);
            AddEpisode(context, 101, MainLineId, past);
            AddEpisode(context, 102, MainLineId, DateTime.UtcNow.AddDays(3));
            AddEpisode(context, 201, CanonId, past);
            AddEpisode(context, 301, IfId, past);
            AddVoting(context, 1, 201, end: true, ("北方", [ChosenA, ChosenB, AuthorId]), ("南方", [OtherVoter]));
            AddVoting(context, 2, 201, end: false, ("留下", [ChosenA]));
            AddVoting(context, 3, 301, end: true, ("如果", [ChosenA]));
            context.Involvings.Add(new Involving { InvolverID = Funder, NovelID = CanonId, Value = 10, TotalValue = 10, LastTime = DateTime.Now });
            context.Involvings.Add(new Involving { InvolverID = ChosenA, NovelID = CanonId, Value = 10, TotalValue = 10, LastTime = DateTime.Now });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task GetEditorAsync_ForMainLineEpisode_ListsCanonSideStoryEndedVotings()
        {
            using var context = _database.CreateContext();

            var editor = await CreateService(context).GetEditorAsync(AuthorId, 101);

            var story = editor!.SideStories.Single();
            Assert.That(story.NovelId, Is.EqualTo(CanonId));
            Assert.That(story.Options.Select(o => o.Value), Is.EqualTo(new[] { "n:20", "v:1" }), "IF 與進行中的投票不能引用");
            Assert.That(story.Options[1].Label, Is.EqualTo("第 1 集〈投票1〉：被選中的是「北方」"));
        }

        [Test]
        public async Task GetEditorAsync_AfterCiting_ListsCitationAndHidesItFromOptions()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");

            var editor = await service.GetEditorAsync(AuthorId, 101);

            Assert.That(editor!.Citations.Single().Option.Value, Is.EqualTo("v:1"));
            Assert.That(editor.SideStories.Single().Options.Select(o => o.Value), Is.EqualTo(new[] { "n:20" }));
        }

        /// <summary>
        /// 標記之後支線改了定位或投票沒有有效票：仍然列出引用讓作者取消，但不能再引用
        /// </summary>
        [TestCase("role")]
        [TestCase("votes-revoked")]
        public async Task GetEditorAsync_WhenCitationIsOutdated_StillListsItForRemoval(string change)
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");
            if (change == "role")
            {
                await context.Novels.Where(n => n.NovelID == CanonId).ExecuteUpdateAsync(s => s.SetProperty(n => n.SeriesRole, NovelSeriesRole.IfStory));
            }
            else
            {
                await context.Votes.ExecuteUpdateAsync(s => s.SetProperty(v => v.RevokedAt, DateTime.UtcNow));
            }

            var editor = await service.GetEditorAsync(AuthorId, 101);

            var citation = editor!.Citations.Single();
            Assert.That(citation.IsOutdated, Is.True);
            Assert.That((citation.SideStoryTitle, citation.Option.Label), Is.EqualTo(("小說20", "〈投票1〉的結果")));
            Assert.That(editor.SideStories.SelectMany(s => s.Options).Select(o => o.Value), Does.Not.Contain("v:1"));
            Assert.That((await service.RemoveAsync(AuthorId, citation.CitationId)).Succeeded, Is.True);
        }

        /// <summary>
        /// 小說不再是主線或離開系列：有引用的章節還能打開頁面取消，取消後就和一般章節一樣；不能標記新的引用
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public async Task GetEditorAsync_WhenNovelIsNoLongerMainLine_OnlyAllowsRemoval(bool leavesSeries)
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");
            await context.Novels.Where(n => n.NovelID == MainLineId).ExecuteUpdateAsync(s => s
                .SetProperty(n => n.SeriesRole, NovelSeriesRole.IfStory)
                .SetProperty(n => n.SeriesId, n => leavesSeries ? null : n.SeriesId));

            var editor = await service.GetEditorAsync(AuthorId, 101);

            Assert.That(editor!.CanCite, Is.False);
            Assert.That(editor.SeriesId == null, Is.EqualTo(leavesSeries));
            Assert.That(editor.SideStories, Is.Empty);
            Assert.That((await service.AddAsync(AuthorId, 101, "n:20")).Succeeded, Is.False);
            Assert.That((await service.RemoveAsync(AuthorId, editor.Citations.Single().CitationId)).Succeeded, Is.True);
            Assert.That(await service.GetEditorAsync(AuthorId, 101), Is.Null);
        }

        [Test]
        public async Task GetEditorAsync_ForScheduledOrSideStoryEpisode_ReturnsNull()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That(await service.GetEditorAsync(AuthorId, 102), Is.Null, "排定中的章節");
            Assert.That(await service.GetEditorAsync(AuthorId, 201), Is.Null, "支線的章節");
            Assert.That(await service.GetEditorAsync(ChosenA, 101), Is.Null, "不是作者");
        }

        [Test]
        public async Task AddAsync_CitingVoting_NotifiesVotersOfChosenOptionOnly()
        {
            var notices = CaptureNotices();
            using (var context = _database.CreateContext())
            {
                var result = await CreateService(context).AddAsync(AuthorId, 101, "v:1");
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
                Assert.That(result.NotifiedCount, Is.EqualTo(2));
            }

            Assert.That(notices.Select(n => (n.ReaderId, n.OptionContent)), Is.EquivalentTo(new[] { (ChosenA, "北方"), (ChosenB, "北方"), (AuthorId, "北方") }));
            using var check = _database.CreateContext();
            var citation = await check.EpisodeCitations.SingleAsync();
            Assert.That((citation.EpisodeId, citation.VotingId, citation.NovelId), Is.EqualTo((101, (int?)1, (int?)null)));
        }

        [Test]
        public async Task AddAsync_CitingWholeSideStory_AlsoNotifiesFundersOnce()
        {
            var notices = CaptureNotices();
            using var context = _database.CreateContext();

            var result = await CreateService(context).AddAsync(AuthorId, 101, "n:20");

            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            Assert.That(notices.Single(n => n.ReaderId == Funder).OptionContent, Is.Null);
            Assert.That(notices.Count(n => n.ReaderId == ChosenA), Is.EqualTo(1), "投過票又 Involve 的讀者只收一則");
            Assert.That(notices.Any(n => n.ReaderId == OtherVoter), Is.False);
        }

        [Test]
        public async Task AddAsync_Twice_ReturnsErrorWithoutNotifyingAgain()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");

            var again = await service.AddAsync(AuthorId, 101, "v:1");

            Assert.That(again.Succeeded, Is.False);
            await _notifications.Received(1).ForResultCitedAsync(Arg.Any<IReadOnlyCollection<CitationNotice>>(), AuthorId, 101, "第101集", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task AddAsync_AfterRemovingAndCitingAgain_DoesNotNotifySameReadersTwice()
        {
            using var context = _database.CreateContext();
            var service = new ResultCitationService(context, new NotificationSetter(context));
            await service.AddAsync(AuthorId, 101, "v:1");
            var citationId = await context.EpisodeCitations.Select(c => c.EpisodeCitationId).SingleAsync();
            await service.RemoveAsync(AuthorId, citationId);

            var again = await service.AddAsync(AuthorId, 101, "v:1");

            Assert.That(again.Succeeded, Is.True, again.ErrorMessage);
            Assert.That(again.NotifiedCount, Is.Zero);
            var notified = await context.Notifications.Where(n => n.Type == NotificationType.ResultCited).Select(n => n.ProfileID).ToListAsync();
            Assert.That(notified, Is.EquivalentTo(new[] { ChosenA, ChosenB }), "作者不收通知，讀者各一則");
        }

        [Test]
        public async Task AddAsync_WithIfStoryOrInProgressVoting_ReturnsError()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That((await service.AddAsync(AuthorId, 101, "v:3")).Succeeded, Is.False, "IF 的投票");
            Assert.That((await service.AddAsync(AuthorId, 101, "v:2")).Succeeded, Is.False, "進行中的投票");
            Assert.That((await service.AddAsync(AuthorId, 101, "n:30")).Succeeded, Is.False, "整條 IF");
            Assert.That(await context.EpisodeCitations.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task GetEpisodeCitationsAsync_AfterAddAndRemove_ReflectsCitations()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");
            await service.AddAsync(AuthorId, 101, "n:20");

            var links = await service.GetEpisodeCitationsAsync(101);

            Assert.That(links.Select(l => (l.SideStoryTitle, l.Label, l.Url)), Is.EqualTo(new[]
            {
                ("小說20", "〈投票1〉的結果", "/Episodes/Details?id=201#voting-1"),
                ("小說20", (string)null!, "/Novels/Details/20"),
            }));

            var citationId = await context.EpisodeCitations.Where(c => c.VotingId == 1).Select(c => c.EpisodeCitationId).SingleAsync();
            Assert.That((await service.RemoveAsync(ChosenA, citationId)).Succeeded, Is.False, "不是作者不能取消");
            Assert.That((await service.RemoveAsync(AuthorId, citationId)).Succeeded, Is.True);
            Assert.That(await service.GetEpisodeCitationsAsync(101), Has.Count.EqualTo(1));
        }

        [Test]
        public async Task GetEpisodeCitationsAsync_WhenVotingCommentIsBlocked_HidesVotingEverywhere()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAsync(AuthorId, 101, "v:1");
            await service.AddAsync(AuthorId, 101, "n:20");
            (await context.Votings.SingleAsync(v => v.VotingID == 1)).Comment = new Comment { Content = "第一回合", ProfileID = AuthorId, EpisodeID = 201, Block = true };
            await context.SaveChangesAsync();

            var links = await service.GetEpisodeCitationsAsync(101);
            var editor = await service.GetEditorAsync(AuthorId, 101);

            Assert.That(links.Select(l => l.Url), Is.EqualTo(new[] { "/Novels/Details/20" }));
            Assert.That(editor!.SideStories, Is.Empty, "已封鎖的投票不能再引用，整條支線已經引用過");
        }

        /// <summary>
        /// 建立服務，通知用替身記錄
        /// </summary>
        private ResultCitationService CreateService(ApplicationDbContext context) => new(context, _notifications);

        /// <summary>
        /// 記下送給通知服務的讀者清單
        /// </summary>
        private List<CitationNotice> CaptureNotices()
        {
            var notices = new List<CitationNotice>();
            _notifications
                .ForResultCitedAsync(Arg.Do<IReadOnlyCollection<CitationNotice>>(notices.AddRange), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => Task.FromResult(ci.Arg<IReadOnlyCollection<CitationNotice>>().Count(n => n.ReaderId != AuthorId)));
            return notices;
        }

        /// <summary>
        /// 建立作者的小說
        /// </summary>
        private static void AddNovel(ApplicationDbContext context, int id, int seriesId, NovelSeriesRole role)
        {
            context.Novels.Add(new Novel
            {
                NovelID = id,
                Title = $"小說{id}",
                Introduction = "介紹介紹介紹",
                ProfileID = AuthorId,
                SeriesId = seriesId,
                SeriesRole = role,
                CreateTime = DateTime.Now,
                UpdateTime = DateTime.Now,
            });
        }

        /// <summary>
        /// 建立章節
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId, DateTime publishAt)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                NovelID = novelId,
                Title = $"第{id}集",
                Content = "內容",
                OwnerID = AuthorId,
                PublishAt = publishAt,
                UpdateTime = DateTime.Now,
            });
        }

        /// <summary>
        /// 新增平等模式的投票，每個選項列出投給它的人
        /// </summary>
        private static void AddVoting(ApplicationDbContext context, int votingId, int episodeId, bool end, params (string Content, string[] Voters)[] options)
        {
            context.Votings.Add(new Voting
            {
                VotingID = votingId,
                Title = $"投票{votingId}",
                EpisodeID = episodeId,
                End = end,
                CreateTime = DateTime.Now,
                Policy = PolicyType.Equality,
                NormalOptions = options
                    .Select(o => new NormalOption
                    {
                        Content = o.Content,
                        Votes = o.Voters.Select(v => new Vote { OwnerID = v, Value = 0, CreatedAt = DateTime.UtcNow }).ToList(),
                    })
                    .ToList(),
            });
        }
    }
}
