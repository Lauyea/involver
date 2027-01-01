using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.CharacterModel;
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
    /// 角色募集與投稿（Issue #340）：只有核心讀者能投稿、內容消毒、作者採用或退回、出場標記與通知
    /// </summary>
    [TestFixture]
    public class CharacterRecruitmentServiceTests
    {
        private const string AuthorId = "author";
        private const string CoreId = "core";
        private const string OtherId = "other";

        /// <summary>主線小說，章節 11</summary>
        private const int MainLineId = 1;

        /// <summary>支線小說，章節 21</summary>
        private const int SideId = 2;

        /// <summary>別的系列的小說，章節 31</summary>
        private const int OtherSeriesNovelId = 3;

        private SqliteTestDatabase _database = null!;
        private INotificationSetter _notifications = null!;
        private int _seriesId;

        [SetUp]
        public async Task SetUp()
        {
            _database = new SqliteTestDatabase();
            _notifications = Substitute.For<INotificationSetter>();
            using var context = _database.CreateContext();
            AddProfile(context, AuthorId, 1);
            AddProfile(context, CoreId, 2);
            AddProfile(context, OtherId, 3);
            var series = new Series { ProfileId = AuthorId, Title = "中土世界", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            var otherSeries = new Series { ProfileId = AuthorId, Title = "另一個世界", CreateTime = DateTime.Now, UpdateTime = DateTime.Now };
            context.Series.AddRange(series, otherSeries);
            await context.SaveChangesAsync();
            _seriesId = series.SeriesId;

            AddNovel(context, MainLineId, series.SeriesId, NovelSeriesRole.MainLine);
            AddNovel(context, SideId, series.SeriesId, NovelSeriesRole.CanonSideStory);
            AddNovel(context, OtherSeriesNovelId, otherSeries.SeriesId, NovelSeriesRole.MainLine);
            AddEpisode(context, 11, MainLineId);
            AddEpisode(context, 21, SideId);
            AddEpisode(context, 31, OtherSeriesNovelId);
            context.CoreReaders.Add(new CoreReader { SeriesId = series.SeriesId, ProfileId = CoreId, CreatedAt = DateTime.UtcNow });
            await context.SaveChangesAsync();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [Test]
        public async Task SaveAsync_ForMainLine_ReturnsError()
        {
            using var context = _database.CreateContext();

            var result = await CreateService(context).SaveAsync(AuthorId, MainLineId, Input());

            Assert.That(result.Succeeded, Is.False);
            Assert.That(await context.CharacterRecruitments.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task SaveAsync_WhenNotOwner_ReturnsError()
        {
            using var context = _database.CreateContext();

            var result = await CreateService(context).SaveAsync(OtherId, SideId, Input());

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task SubmitAsync_WithFeaturedField_StoresFeaturedFlag()
        {
            using (var context = _database.CreateContext())
            {
                var fields = CardFields();
                fields[0].Featured = true;
                var service = CreateService(context);
                Assert.That((await service.SaveCardAsync(AuthorId, _seriesId, fields)).Succeeded, Is.True);
                Assert.That((await service.SaveAsync(AuthorId, SideId, Input())).Succeeded, Is.True);
                var version = (await service.GetPublicAsync(SideId, CoreId))!.FieldsVersion;
                Assert.That((await service.SubmitAsync(SideId, CoreId, version, "嚮導", ["二十歲", "在山裡長大"])).Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var view = await CreateService(check).GetPublicAsync(SideId, CoreId);
            Assert.That(view!.Fields.Select(f => f.Featured), Is.EqualTo(new[] { true, false }));
            Assert.That(view.MySubmissions.Single().Values.Select(v => v.Featured), Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public async Task GetPublicAsync_WithDefaultCard_HasSevenFeaturedFields()
        {
            using (var context = _database.CreateContext())
            {
                Assert.That((await CreateService(context).SaveAsync(AuthorId, SideId, Input())).Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var view = await CreateService(check).GetPublicAsync(SideId, CoreId);
            Assert.That(view!.Fields.Count(f => f.Featured), Is.EqualTo(7));
            Assert.That(view.Fields, Has.Count.LessThanOrEqualTo(CharacterCard.MaxFields));
            Assert.That(view.CanUseCard, Is.True);
        }

        [Test]
        public void ParseFields_WithOldJsonWithoutFeatured_ReadsFalse()
        {
            var fields = CharacterCard.ParseFields("[{\"group\":\"基本資訊\",\"label\":\"年齡\",\"long\":false,\"hint\":\"\"}]");

            Assert.That(fields.Single().Featured, Is.False);
        }

        [Test]
        public async Task SaveCardAsync_WithFields_DropsBlankAndRemovedFields()
        {
            using (var context = _database.CreateContext())
            {
                var fields = CardFields();
                fields.Add(new CharacterFieldInput { Group = "額外", Label = "  " });
                fields.Add(new CharacterFieldInput { Group = "額外", Label = "要刪掉", Remove = true });
                var service = CreateService(context);
                Assert.That((await service.SaveCardAsync(AuthorId, _seriesId, fields)).Succeeded, Is.True);
                Assert.That((await service.SaveAsync(AuthorId, SideId, Input())).Succeeded, Is.True);
            }

            using var check = _database.CreateContext();
            var view = await CreateService(check).GetPublicAsync(SideId, null);
            Assert.That(view!.Fields.Select(f => f.Label), Is.EqualTo(new[] { "年齡", "過去" }));
            Assert.That(view.Fields[1].Long, Is.True);
            Assert.That(view.FieldsVersion, Is.Not.Zero);
        }

        [Test]
        public async Task SaveCardAsync_WhenNotOwnerOrEmpty_ReturnsError()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);

            Assert.That((await service.SaveCardAsync(OtherId, _seriesId, CardFields())).Succeeded, Is.False, "不是作者");
            Assert.That((await service.SaveCardAsync(AuthorId, _seriesId, [new CharacterFieldInput { Label = " " }])).Succeeded, Is.False, "沒有欄位");
            Assert.That(await service.GetCardEditorAsync(OtherId, _seriesId), Is.Null);
        }

        [Test]
        public async Task GetPublicAsync_WithoutSeriesCard_UsesDefaultTemplate()
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.SaveAsync(AuthorId, SideId, Input());

            var view = await service.GetPublicAsync(SideId, CoreId);
            var editor = await service.GetEditorAsync(AuthorId, SideId);

            Assert.That(view!.Fields, Is.EqualTo(CharacterCard.Default));
            Assert.That(view.FieldsVersion, Is.Zero);
            Assert.That(editor!.CardIsCustom, Is.False);
        }

        [Test]
        public async Task SaveCardAsync_AfterSubmission_KeepsSubmittedFieldNames()
        {
            await CreateSubmissionAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);

            await service.SaveCardAsync(AuthorId, _seriesId, [new CharacterFieldInput { Group = "新分組", Label = "身高" }]);

            var submission = (await service.GetEditorAsync(AuthorId, SideId))!.Submissions.Single();
            Assert.That(submission.Values.Select(v => v.Label), Is.EqualTo(new[] { "年齡", "過去" }));
            Assert.That((await service.GetPublicAsync(SideId, CoreId))!.Fields.Select(f => f.Label), Is.EqualTo(new[] { "身高" }));
        }

        [Test]
        public void Default_TemplateFields_HaveNoWorldSpecificExamples()
        {
            var text = string.Join("|", CharacterCard.Default.Select(f => f.Group + f.Label + f.Hint));

            Assert.That(CharacterCard.Default.Count, Is.LessThanOrEqualTo(CharacterCard.MaxFields));
            Assert.That(text, Does.Not.Contain("學園都市").And.Not.Contain("騎士團").And.Not.Contain("金星"));
            Assert.That(CharacterCard.Default.Select(f => f.Group).Distinct(), Is.EqualTo(new[]
            {
                "基本資訊", "外貌特徵", "個人背景", "性格與動機", "人際關係", "所屬地區與陣營歷程", "能力與技能", "額外備註",
            }));
        }

        [Test]
        public async Task SubmitAsync_ByCoreReader_SanitizesAndNotifiesAuthor()
        {
            var version = await CreateRecruitmentAsync();

            using (var context = _database.CreateContext())
            {
                var result = await CreateService(context).SubmitAsync(SideId, CoreId, version, " 嚮導 ", ["二十歲", "<script>alert(1)</script>在山裡長大"]);
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            }

            using var check = _database.CreateContext();
            var submission = await check.CharacterSubmissions.SingleAsync();
            Assert.That(submission.CharacterName, Is.EqualTo("嚮導"));
            Assert.That(submission.Status, Is.EqualTo(CharacterSubmissionStatus.Pending));
            Assert.That(submission.ValuesJson, Does.Not.Contain("script"));
            Assert.That(submission.ValuesJson, Does.Contain("在山裡長大"));
            await _notifications.Received(1).ForCharacterSubmittedAsync(AuthorId, CoreId, SideId, "小說2", "嚮導", Arg.Any<CancellationToken>());
        }

        /// <summary>
        /// 輸入框的字數上限把換行算成一個字，表單送出的是 CRLF：照上限填滿時結尾不能被截掉
        /// </summary>
        [Test]
        public void Truncate_WithLineBreaksAtLimit_KeepsEnding()
        {
            var lines = string.Join("\r\n", Enumerable.Repeat("一二三四", 20));
            var typedLength = lines.Replace("\r\n", "\n").Length;

            var result = CharacterCard.Truncate(lines, typedLength);

            Assert.That(result, Has.Length.EqualTo(typedLength));
            Assert.That(result, Does.EndWith("一二三四").And.Not.Contain("\r"));
        }

        [Test]
        public async Task SubmitAsync_WhenSanitizedValueIsTooLong_ReturnsErrorWithoutSaving()
        {
            var version = await CreateRecruitmentAsync();
            using var context = _database.CreateContext();

            var result = await CreateService(context).SubmitAsync(SideId, CoreId, version, "嚮導", ["二十歲", new string('&', CharacterCard.LongValueLength)]);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("太複雜"));
            Assert.That(await context.CharacterSubmissions.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task SubmitAsync_ByNonCoreReader_ReturnsError()
        {
            var version = await CreateRecruitmentAsync();
            using var context = _database.CreateContext();

            var result = await CreateService(context).SubmitAsync(SideId, OtherId, version, "嚮導", []);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(await context.CharacterSubmissions.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task SubmitAsync_WithStaleFieldsVersion_ReturnsError()
        {
            var version = await CreateRecruitmentAsync();
            using var context = _database.CreateContext();

            var result = await CreateService(context).SubmitAsync(SideId, CoreId, version - 1, "嚮導", []);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task SubmitAsync_OverPendingLimit_ReturnsError()
        {
            var version = await CreateRecruitmentAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);
            for (var i = 0; i < CharacterCard.MaxPendingPerReader; i++)
            {
                Assert.That((await service.SubmitAsync(SideId, CoreId, version, $"角色{i}", [])).Succeeded, Is.True);
            }

            var result = await service.SubmitAsync(SideId, CoreId, version, "再一個", []);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task SubmitAsync_WhenClosed_ReturnsError()
        {
            var version = await CreateRecruitmentAsync(isOpen: false);
            using var context = _database.CreateContext();

            var result = await CreateService(context).SubmitAsync(SideId, CoreId, version, "嚮導", []);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task ReviewAsync_Adopt_SetsStatusAndNotifiesReader()
        {
            var submissionId = await CreateSubmissionAsync();

            using (var context = _database.CreateContext())
            {
                var result = await CreateService(context).ReviewAsync(AuthorId, submissionId, adopt: true, " 很適合第二部 ");
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            }

            using var check = _database.CreateContext();
            var submission = await check.CharacterSubmissions.SingleAsync();
            Assert.That(submission.Status, Is.EqualTo(CharacterSubmissionStatus.Adopted));
            Assert.That(submission.ReviewNote, Is.EqualTo("很適合第二部"));
            await _notifications.Received(1).ForCharacterReviewedAsync(CoreId, AuthorId, SideId, "小說2", "嚮導", true, "很適合第二部", Arg.Any<CancellationToken>());

            var again = await CreateService(check).ReviewAsync(AuthorId, submissionId, adopt: false, null);
            Assert.That(again.Succeeded, Is.False);
        }

        [Test]
        public async Task ReviewAsync_WhenNotOwner_ReturnsError()
        {
            var submissionId = await CreateSubmissionAsync();
            using var context = _database.CreateContext();

            var result = await CreateService(context).ReviewAsync(CoreId, submissionId, adopt: true, null);

            Assert.That(result.Succeeded, Is.False);
        }

        [Test]
        public async Task ReviewAsync_AfterCoreReaderRevoked_StillReviewable()
        {
            var submissionId = await CreateSubmissionAsync();
            using (var context = _database.CreateContext())
            {
                await context.CoreReaders.ExecuteDeleteAsync();
            }

            using var check = _database.CreateContext();
            var result = await CreateService(check).ReviewAsync(AuthorId, submissionId, adopt: false, null);

            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            await _notifications.Received(1).ForCharacterReviewedAsync(CoreId, AuthorId, SideId, "小說2", "嚮導", false, null, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task AddAppearanceAsync_ForAdoptedCharacter_AddsCreditAndNotifies()
        {
            var submissionId = await CreateSubmissionAsync();
            using (var context = _database.CreateContext())
            {
                var service = CreateService(context);
                Assert.That((await service.AddAppearanceAsync(AuthorId, submissionId, 11)).Succeeded, Is.False, "還沒採用時不能標記");
                await service.ReviewAsync(AuthorId, submissionId, adopt: true, null);
                Assert.That((await service.AddAppearanceAsync(AuthorId, submissionId, 31)).Succeeded, Is.False, "別的系列的章節不能標記");
                var result = await service.AddAppearanceAsync(AuthorId, submissionId, 11);
                Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            }

            using var check = _database.CreateContext();
            var credits = await CreateService(check).GetEpisodeCreditsAsync(11);
            Assert.That(credits.Select(c => (c.CharacterName, c.CreatorId, c.CreatorName)), Is.EqualTo(new[] { ("嚮導", CoreId, CoreId) }));
            await _notifications.Received(1).ForCharacterAppearedAsync(CoreId, AuthorId, 11, "第11集", "嚮導", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task GetEpisodeCharacterOptionsAsync_InSameSeries_ListsAdoptedCharacters()
        {
            var submissionId = await CreateSubmissionAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);
            Assert.That(await service.GetEpisodeCharacterOptionsAsync(SideId, null), Is.Empty, "還沒採用的不列出");
            await service.ReviewAsync(AuthorId, submissionId, adopt: true, null);
            await service.AddAppearanceAsync(AuthorId, submissionId, 11);

            var marked = await service.GetEpisodeCharacterOptionsAsync(MainLineId, 11);
            var unmarked = await service.GetEpisodeCharacterOptionsAsync(SideId, 21);

            Assert.That(marked, Is.EqualTo(new[] { new EpisodeCharacterOption(submissionId, "嚮導", CoreId, SideId, "小說2", true) }), "主線也能選支線募集的角色");
            Assert.That(unmarked.Single().IsMarked, Is.False);
            Assert.That(await service.GetEpisodeCharacterOptionsAsync(OtherSeriesNovelId, null), Is.Empty, "別的系列看不到");
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_ForPublishedEpisode_MarksAndNotifiesOnce()
        {
            var submissionId = await CreateAdoptedAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);

            await service.UpdateEpisodeCharactersAsync(11, [], [submissionId, 9999]);
            // 重複送出同一份表單，不會重複標記或通知
            await service.UpdateEpisodeCharactersAsync(11, [], [submissionId]);

            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.EqualTo(1));
            await _notifications.Received(1).ForCharacterAppearedAsync(CoreId, AuthorId, 11, "第11集", "嚮導", Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_WhenMarkedConcurrently_DoesNotFail()
        {
            var submissionId = await CreateAdoptedAsync();
            using var context = _database.CreateContext();
            // 查詢之後、寫入之前，另一個分頁先標記了同一個角色
            var isFirst = true;
            context.SavingChanges += (_, _) =>
            {
                if (!isFirst)
                {
                    return;
                }

                isFirst = false;
                using var other = _database.CreateContext();
                other.EpisodeCharacters.Add(new EpisodeCharacter { EpisodeId = 11, CharacterSubmissionId = submissionId, CreatedAt = DateTime.UtcNow });
                other.SaveChanges();
            };

            await CreateService(context).UpdateEpisodeCharactersAsync(11, [], [submissionId]);

            Assert.That(isFirst, Is.False);
            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.EqualTo(1));
            await _notifications.DidNotReceiveWithAnyArgs().ForCharacterAppearedAsync(default, default, default, default, default, default);
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_WhenNotAllowed_DoesNotMark()
        {
            var pendingId = await CreateSubmissionAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);

            await service.UpdateEpisodeCharactersAsync(11, [], [pendingId]);
            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.Zero, "還沒採用");

            await service.ReviewAsync(AuthorId, pendingId, adopt: true, null);
            await service.UpdateEpisodeCharactersAsync(31, [], [pendingId]);
            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.Zero, "別的系列的章節");
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_WhenUnchecked_RemovesOnlyChangedMarks()
        {
            var submissionId = await CreateAdoptedAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);
            await service.AddAppearanceAsync(AuthorId, submissionId, 11);

            // 開啟表單後才在管理頁標記的，表單沒有這個角色，不能刪掉
            await service.UpdateEpisodeCharactersAsync(11, [], []);
            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.EqualTo(1));

            await service.UpdateEpisodeCharactersAsync(11, [submissionId], []);
            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.Zero);
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_ForScheduledEpisode_HidesFromCreatorAndDoesNotNotify()
        {
            var submissionId = await CreateAdoptedAsync();
            using var context = _database.CreateContext();
            await context.Episodes
                .Where(e => e.EpisodeID == 11)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.PublishAt, DateTime.UtcNow.AddDays(1)));
            var service = CreateService(context);

            await service.UpdateEpisodeCharactersAsync(11, [], [submissionId]);

            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.EqualTo(1));
            await _notifications.DidNotReceiveWithAnyArgs().ForCharacterAppearedAsync(default, default, default, default, default, default);
            var mine = (await service.GetPublicAsync(SideId, CoreId))!.MySubmissions.Single();
            Assert.That(mine.Appearances, Is.Empty, "投稿人不能提前看到還沒發布的章節");
            var editor = (await service.GetEditorAsync(AuthorId, SideId))!.Submissions.Single();
            Assert.That(editor.Appearances, Has.Count.EqualTo(1), "作者看得到");
        }

        [Test]
        public async Task UpdateEpisodeCharactersAsync_WhenNovelIsBlocked_MarksWithoutNotifying()
        {
            var submissionId = await CreateAdoptedAsync();
            using var context = _database.CreateContext();
            await context.Novels
                .Where(n => n.NovelID == MainLineId)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.Block, true));

            await CreateService(context).UpdateEpisodeCharactersAsync(11, [], [submissionId]);

            Assert.That(await context.EpisodeCharacters.CountAsync(), Is.EqualTo(1));
            await _notifications.DidNotReceiveWithAnyArgs().ForCharacterAppearedAsync(default, default, default, default, default, default);
        }

        [Test]
        public async Task GetPublicAsync_ForReader_ListsOnlyOwnSubmissions()
        {
            await CreateSubmissionAsync();
            using var context = _database.CreateContext();
            var service = CreateService(context);

            var mine = await service.GetPublicAsync(SideId, CoreId);
            var others = await service.GetPublicAsync(SideId, OtherId);

            Assert.That(mine!.MySubmissions, Has.Count.EqualTo(1));
            Assert.That(mine.IsCoreReader, Is.True);
            Assert.That(others!.MySubmissions, Is.Empty);
            Assert.That(others.CanSubmit, Is.False);
        }

        /// <summary>
        /// 建立一則已採用的投稿
        /// </summary>
        /// <returns>投稿 ID</returns>
        private async Task<int> CreateAdoptedAsync()
        {
            var submissionId = await CreateSubmissionAsync();
            using var context = _database.CreateContext();
            var result = await CreateService(context).ReviewAsync(AuthorId, submissionId, adopt: true, null);
            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            return submissionId;
        }

        /// <summary>
        /// 建立服務：核心讀者用真的服務，通知用替身記錄
        /// </summary>
        private CharacterRecruitmentService CreateService(ApplicationDbContext context)
            => new(context, new CoreReaderService(context, _notifications), _notifications);

        /// <summary>
        /// 募集表單
        /// </summary>
        private static RecruitmentInput Input(bool isOpen = true) => new()
        {
            Needs = "一位熟悉山路的嚮導",
            IsOpen = isOpen,
        };

        /// <summary>
        /// 兩個欄位的角色卡格式：短文字「年齡」、長文字「過去」
        /// </summary>
        private static List<CharacterFieldInput> CardFields() =>
        [
            new CharacterFieldInput { Group = "基本資訊", Label = "年齡", Hint = "角色年齡" },
            new CharacterFieldInput { Group = "背景", Label = "過去", Long = true, Hint = "成長經歷" },
        ];

        /// <summary>
        /// 設定系列的角色卡格式（兩個欄位），在支線建立募集
        /// </summary>
        /// <returns>角色卡的版本</returns>
        private async Task<long> CreateRecruitmentAsync(bool isOpen = true)
        {
            using var context = _database.CreateContext();
            var service = CreateService(context);
            Assert.That((await service.SaveCardAsync(AuthorId, _seriesId, CardFields())).Succeeded, Is.True);
            var result = await service.SaveAsync(AuthorId, SideId, Input(isOpen));
            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            return (await service.GetPublicAsync(SideId, CoreId))!.FieldsVersion;
        }

        /// <summary>
        /// 建立募集並由核心讀者投稿一個「嚮導」
        /// </summary>
        /// <returns>投稿 ID</returns>
        private async Task<int> CreateSubmissionAsync()
        {
            var version = await CreateRecruitmentAsync();
            using var context = _database.CreateContext();
            var result = await CreateService(context).SubmitAsync(SideId, CoreId, version, "嚮導", ["二十歲", "在山裡長大"]);
            Assert.That(result.Succeeded, Is.True, result.ErrorMessage);
            return await context.CharacterSubmissions.Select(s => s.CharacterSubmissionId).SingleAsync();
        }

        /// <summary>
        /// 建立使用者與 Profile
        /// </summary>
        private static void AddProfile(ApplicationDbContext context, string id, int seqNo)
        {
            context.Users.Add(new InvolverUser { Id = id, UserName = id });
            context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo });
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
        /// 建立已發布的章節
        /// </summary>
        private static void AddEpisode(ApplicationDbContext context, int id, int novelId)
        {
            context.Episodes.Add(new Episode
            {
                EpisodeID = id,
                NovelID = novelId,
                Title = $"第{id}集",
                Content = "內容",
                OwnerID = AuthorId,
                UpdateTime = DateTime.Now,
            });
        }
    }
}
