using System;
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
    /// 作品的成員與邀請連結（Issue #396）：加入、人數上限、移除後連結失效、退出，以及只有作者能管理
    /// </summary>
    [TestFixture]
    public class NovelMemberServiceTests
    {
        private const string AuthorId = "author";
        private const string ReaderId = "reader";
        private const string OtherId = "other";
        private const int NovelId = 1;

        private SqliteTestDatabase _database = null!;
        private INotificationSetter _notifications = null!;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _notifications = Substitute.For<INotificationSetter>();
            await using var context = _database.CreateContext();
            AddProfile(context, AuthorId, 1);
            AddProfile(context, ReaderId, 2);
            AddProfile(context, OtherId, 3);
            context.Novels.Add(new Novel { NovelID = NovelId, Title = "私人房間", Introduction = "介紹介紹介紹", ProfileID = AuthorId, Visibility = NovelVisibility.MembersOnly });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task JoinAsync_WithValidLink_AddsMemberFollowsAndNotifiesAuthorOnce()
        {
            var token = await CreateInviteAsync();

            var first = await RunAsync(s => s.JoinAsync(token, ReaderId));
            var second = await RunAsync(s => s.JoinAsync(token, ReaderId));

            Assert.That(first, Is.EqualTo(new JoinResult(NovelId)));
            Assert.That(second, Is.EqualTo(new JoinResult(NovelId)));
            await using var context = _database.CreateContext();
            Assert.That(await context.NovelMembers.Select(m => m.ProfileId).ToListAsync(), Is.EqualTo(new[] { ReaderId }));
            Assert.That(await context.Follows.CountAsync(f => f.NovelID == NovelId && f.FollowerID == ReaderId), Is.EqualTo(1));
            await _notifications.Received(1).ForNovelMemberJoinedAsync(AuthorId, ReaderId, NovelId, "私人房間", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task JoinAsync_ByAuthor_DoesNotAddMember()
        {
            var token = await CreateInviteAsync();

            var result = await RunAsync(s => s.JoinAsync(token, AuthorId));

            Assert.That(result.NovelId, Is.EqualTo(NovelId));
            await using var context = _database.CreateContext();
            Assert.That(await context.NovelMembers.AnyAsync(), Is.False);
        }

        [Test]
        public async Task JoinAsync_WhenFull_RefusesNewMemberUntilSomeoneLeaves()
        {
            var token = await CreateInviteAsync();
            await using (var context = _database.CreateContext())
            {
                for (var i = 0; i < Parameters.MaxNovelMembers; i++)
                {
                    AddProfile(context, $"member{i}", 10 + i);
                    context.NovelMembers.Add(new NovelMember { NovelId = NovelId, ProfileId = $"member{i}", JoinedAt = DateTime.UtcNow });
                }

                await context.SaveChangesAsync();
            }

            var invitation = await RunAsync(s => s.GetInvitationAsync(token, ReaderId));
            var full = await RunAsync(s => s.JoinAsync(token, ReaderId));
            await RunAsync(s => s.LeaveAsync(NovelId, "member0"));
            var joined = await RunAsync(s => s.JoinAsync(token, ReaderId));

            Assert.That(invitation.State, Is.EqualTo(InviteState.Full));
            Assert.That(full, Is.EqualTo(new JoinResult(NovelId, IsFull: true)));
            Assert.That(joined, Is.EqualTo(new JoinResult(NovelId)));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task JoinAsync_WhenNovelBlockedOrDeleted_ReturnsInvalidLink(bool isBlocked, bool isDeleted)
        {
            var token = await CreateInviteAsync();
            await using (var context = _database.CreateContext())
            {
                await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Block, isBlocked).SetProperty(n => n.IsDeleted, isDeleted));
            }

            Assert.That((await RunAsync(s => s.JoinAsync(token, ReaderId))).NovelId, Is.Null);
            Assert.That(await RunAsync(s => s.GetInvitationAsync(token, ReaderId)), Is.Null);
        }

        [Test]
        public async Task ResetInviteAsync_WhenLinkExists_InvalidatesOldLink()
        {
            var oldToken = await CreateInviteAsync();
            var newToken = await CreateInviteAsync();

            Assert.That(newToken, Is.Not.EqualTo(oldToken));
            Assert.That(newToken, Has.Length.EqualTo(Parameters.InviteTokenLength));
            Assert.That((await RunAsync(s => s.JoinAsync(oldToken, ReaderId))).NovelId, Is.Null);
            Assert.That((await RunAsync(s => s.JoinAsync(newToken, ReaderId))).NovelId, Is.EqualTo(NovelId));
        }

        [Test]
        public async Task RemoveAsync_ByAuthor_RemovesMemberAndInvalidatesLink()
        {
            var token = await CreateInviteAsync();
            await RunAsync(s => s.JoinAsync(token, ReaderId));

            var removed = await RunAsync(s => s.RemoveAsync(AuthorId, NovelId, ReaderId));
            var rejoined = await RunAsync(s => s.JoinAsync(token, ReaderId));

            Assert.That(removed, Is.True);
            Assert.That(rejoined.NovelId, Is.Null);
            await using var context = _database.CreateContext();
            Assert.That(await context.NovelMembers.AnyAsync(), Is.False);
            Assert.That(await context.Follows.AnyAsync(), Is.False);
            await _notifications.Received(1).ForNovelMemberRemovedAsync(ReaderId, AuthorId, "私人房間", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task RemoveAsync_WhenAlreadyLeft_KeepsLink()
        {
            var token = await CreateInviteAsync();

            var removed = await RunAsync(s => s.RemoveAsync(AuthorId, NovelId, ReaderId));

            Assert.That(removed, Is.False);
            Assert.That(await RunAsync(s => s.GetInvitationAsync(token, ReaderId)), Is.Not.Null);
        }

        [TestCase(NovelVisibility.MembersOnly, false)]
        [TestCase(NovelVisibility.Public, true)]
        public async Task LeaveAsync_ByMember_KeepsLinkAndUnfollowsOnlyPrivateNovel(NovelVisibility visibility, bool keepsFollow)
        {
            var token = await CreateInviteAsync();
            await RunAsync(s => s.JoinAsync(token, ReaderId));
            await using (var setup = _database.CreateContext())
            {
                await setup.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, visibility));
            }

            var left = await RunAsync(s => s.LeaveAsync(NovelId, ReaderId));

            Assert.That(left, Is.True);
            Assert.That((await RunAsync(s => s.GetInvitationAsync(token, ReaderId))).State, Is.EqualTo(InviteState.Open));
            await using var context = _database.CreateContext();
            Assert.That(await context.Follows.AnyAsync(), Is.EqualTo(keepsFollow));
        }

        [TestCase(AuthorId, true)]
        [TestCase(ReaderId, true)]
        [TestCase(OtherId, false)]
        [TestCase(null, false)]
        public async Task GetRosterAsync_ByViewer_ShowsOnlyToAuthorAndMembers(string? viewerId, bool isShown)
        {
            var token = await CreateInviteAsync();
            await RunAsync(s => s.JoinAsync(token, ReaderId));

            var roster = await RunAsync(s => s.GetRosterAsync(NovelId, viewerId));

            Assert.That(roster != null, Is.EqualTo(isShown));
            if (isShown)
            {
                Assert.That(roster!.Author.ProfileId, Is.EqualTo(AuthorId));
                Assert.That(roster.Members.Select(m => m.ProfileId), Is.EqualTo(new[] { ReaderId }));
                Assert.That(roster.IsAuthor, Is.EqualTo(viewerId == AuthorId));
                Assert.That(roster.LeaveLabel, Is.EqualTo("退出私人房間"));
            }
        }

        [TestCase(NovelVisibility.Public, NovelCommentPolicy.Everyone, false)]
        [TestCase(NovelVisibility.Public, NovelCommentPolicy.MembersOnly, true)]
        [TestCase(NovelVisibility.MembersOnly, NovelCommentPolicy.Everyone, true)]
        public async Task GetRosterAsync_ByAuthorWithoutMembers_ShowsOnlyWhenNovelUsesMembers(NovelVisibility visibility, NovelCommentPolicy commentPolicy, bool isShown)
        {
            await using (var context = _database.CreateContext())
            {
                await context.Novels.ExecuteUpdateAsync(s => s.SetProperty(n => n.Visibility, visibility).SetProperty(n => n.CommentPolicy, commentPolicy));
            }

            Assert.That(await RunAsync(s => s.GetRosterAsync(NovelId, AuthorId)) != null, Is.EqualTo(isShown));
        }

        [Test]
        public async Task HasPrivateSlotAsync_CountsOnlyActivePrivateNovels()
        {
            // 一開始已經有一個；完結、刪除與公開的都不算
            await using (var context = _database.CreateContext())
            {
                context.Novels.AddRange(
                    NewNovel(2, n => n.Visibility = NovelVisibility.MembersOnly),
                    NewNovel(3, n => (n.Visibility, n.End) = (NovelVisibility.MembersOnly, true)),
                    NewNovel(4, n => (n.Visibility, n.IsDeleted) = (NovelVisibility.MembersOnly, true)),
                    NewNovel(5, _ => { }));
                await context.SaveChangesAsync();
            }

            var before = await RunAsync(s => s.HasPrivateSlotAsync(AuthorId));
            await using (var context = _database.CreateContext())
            {
                context.Novels.Add(NewNovel(6, n => n.Visibility = NovelVisibility.MembersOnly));
                await context.SaveChangesAsync();
            }

            Assert.That(before, Is.True);
            Assert.That(await RunAsync(s => s.HasPrivateSlotAsync(AuthorId)), Is.False);

            static Novel NewNovel(int id, Action<Novel> configure)
            {
                var novel = new Novel { NovelID = id, Title = $"小說{id}", Introduction = "介紹介紹介紹", ProfileID = AuthorId };
                configure(novel);
                return novel;
            }
        }

        [Test]
        public async Task ManagementMethods_ByOtherMember_DoNothing()
        {
            var token = await CreateInviteAsync();
            await RunAsync(s => s.JoinAsync(token, ReaderId));

            Assert.That(await RunAsync(s => s.GetPageAsync(OtherId, NovelId)), Is.Null);
            Assert.That(await RunAsync(s => s.ResetInviteAsync(OtherId, NovelId)), Is.False);
            Assert.That(await RunAsync(s => s.RemoveAsync(OtherId, NovelId, ReaderId)), Is.False);
            var page = await RunAsync(s => s.GetPageAsync(AuthorId, NovelId));
            Assert.That(page.InviteToken, Is.EqualTo(token));
            Assert.That(page.Members.Select(m => m.ProfileId), Is.EqualTo(new[] { ReaderId }));
        }

        /// <summary>
        /// 用新的 DbContext 執行，和每個請求一樣
        /// </summary>
        /// <param name="action">要執行的動作</param>
        /// <returns>結果</returns>
        private async Task<T> RunAsync<T>(Func<NovelMemberService, Task<T>> action)
        {
            await using var context = _database.CreateContext();
            return await action(new NovelMemberService(context, _notifications));
        }

        /// <summary>
        /// 作者產生邀請連結
        /// </summary>
        /// <returns>邀請代碼</returns>
        private async Task<string> CreateInviteAsync()
        {
            Assert.That(await RunAsync(s => s.ResetInviteAsync(AuthorId, NovelId)), Is.True);
            return (await RunAsync(s => s.GetPageAsync(AuthorId, NovelId))).InviteToken;
        }

        /// <summary>
        /// 新增一位會員
        /// </summary>
        /// <param name="context">資料庫</param>
        /// <param name="id">會員 ID</param>
        /// <param name="seqNo">流水號</param>
        private static void AddProfile(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
        }
    }
}
