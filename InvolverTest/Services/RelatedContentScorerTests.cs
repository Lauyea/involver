using System;
using System.Collections.Generic;
using System.Linq;

using DataAccess.Services.Recommendations;

using NUnit.Framework;


namespace InvolverTest.Services
{
    /// <summary>
    /// 作品詳細頁的相似作品（純函式，不需要資料庫）
    /// </summary>
    [TestFixture]
    public class RelatedContentScorerTests
    {
        private static readonly DateTime Now = new(2026, 12, 14, 12, 0, 0);

        private const string AuthorA = "authorA";
        private const string AuthorB = "authorB";
        private const string AuthorC = "authorC";
        private const string AuthorD = "authorD";
        private const string AuthorE = "authorE";

        private const int MagicTag = 1;
        private const int RomanceTag = 2;
        private const int FantasyCategory = 11;
        private const int LoveCategory = 12;

        private const int SeriesId = 100;

        private static readonly ContentKey Source = ContentKey.Novel(1);
        private static readonly ContentKey SameTags = ContentKey.Novel(2);
        private static readonly ContentKey CoViewed = ContentKey.Novel(3);
        private static readonly ContentKey SameSeries = ContentKey.Novel(4);
        private static readonly ContentKey Sequel = ContentKey.Novel(5);
        private static readonly ContentKey NoTags = ContentKey.Novel(6);
        private static readonly ContentKey SameAuthorAsSameTags = ContentKey.Novel(7);
        private static readonly ContentKey NewbieCoViewed = ContentKey.Novel(8);
        private static readonly ContentKey Article = ContentKey.Article(1);

        private readonly RelatedContentScorer _scorer = new();

        [Test]
        public void Related_WithSameInput_ReturnsSameOrder()
        {
            var input = BuildInput();
            var settings = new RecommendationSettings();

            var first = _scorer.Related(new RecommendationCorpus(input, settings), Source);
            var second = _scorer.Related(new RecommendationCorpus(input, settings), Source);

            Assert.That(first, Is.Not.Empty);
            Assert.That(second, Is.EqualTo(first));
        }

        [Test]
        public void Related_ExcludesItselfSameSeriesSequelChainAndOtherContentType()
        {
            var result = Keys(_scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), Source));

            Assert.That(result, Does.Not.Contain(Source));
            Assert.That(result, Does.Not.Contain(SameSeries));
            Assert.That(result, Does.Not.Contain(Sequel));
            Assert.That(result, Does.Not.Contain(Article));
        }

        [Test]
        public void Related_WhenCoViewedByTrustedReaders_RanksAboveTagOnlyMatch()
        {
            var result = _scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), Source);

            // 沒有共同標籤，但兩位讀者都讀過兩部
            Assert.That(result[0].Content, Is.EqualTo(CoViewed));
            Assert.That(result[0].Reason, Is.EqualTo(RelatedContentScorer.CollaborativeReason));
            Assert.That(Keys(result).IndexOf(SameTags), Is.GreaterThan(0));
        }

        [Test]
        public void Related_WhenOnlyTagsMatch_UsesTagAsReason()
        {
            var result = _scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), Source);
            var sameTags = result.Single(r => r.Content == SameTags);

            Assert.That(sameTags.Reason, Is.EqualTo("同樣有 #魔法").Or.EqualTo("同樣是奇幻類作品"));
        }

        [Test]
        public void Related_WhenCoViewedOnlyByNewAccounts_IgnoresCoView()
        {
            var result = Keys(_scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), Source));

            // 註冊未滿天數的帳號可信度為 0，共同觀看不算；作品也沒有共同標籤
            Assert.That(result, Does.Not.Contain(NewbieCoViewed));
        }

        [Test]
        public void Related_RespectsMaxPerAuthor()
        {
            var settings = new RecommendationSettings { MaxPerAuthor = 1 };

            var result = Keys(_scorer.Related(new RecommendationCorpus(BuildInput(), settings), Source));

            Assert.That(result, Does.Contain(SameTags));
            Assert.That(result, Does.Not.Contain(SameAuthorAsSameTags));
        }

        [Test]
        public void Related_RespectsRelatedCount()
        {
            var settings = new RecommendationSettings { RelatedCount = 1 };

            var result = Keys(_scorer.Related(new RecommendationCorpus(BuildInput(), settings), Source));

            Assert.That(result, Is.EqualTo(new[] { CoViewed }));
        }

        [Test]
        public void Related_WithoutTagsOrCoViews_FallsBackToPopular()
        {
            var result = _scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), NoTags);

            Assert.That(Keys(result), Is.EquivalentTo(new[] { Source, CoViewed }));
            Assert.That(result.Select(r => r.Reason), Is.All.Not.Empty);
        }

        [Test]
        public void Related_WhenSourceIsNotRecommendable_ReturnsEmpty()
        {
            var result = _scorer.Related(new RecommendationCorpus(BuildInput(), new RecommendationSettings()), ContentKey.Novel(999));

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void Related_WhenAuthorHasManyWorks_ComparesLimitedWorksAndKeepsPopularOnes()
        {
            const int firstId = 1000;
            const int count = RecommendationCorpus.MaxRelatedCandidatesPerAuthor * 2;
            var popular = ContentKey.Novel(firstId + count - 1);
            var many = Enumerable.Range(firstId, count)
                .Select(id => new ContentItem(ContentKey.Novel(id), "很多作品", AuthorE, AuthorE, [FantasyCategory, MagicTag], Now.AddDays(-30), Now.AddDays(-30)));
            var input = BuildInput(many, [new Interaction("fan1", popular, InteractionKind.View, Now)]);
            var corpus = new RecommendationCorpus(input, new RecommendationSettings());

            var candidates = corpus.RelatedCandidatesOf(MagicTag);
            var result = Keys(_scorer.Related(corpus, Source));

            Assert.That(candidates.Count(k => corpus.Contents[k].AuthorId == AuthorE), Is.EqualTo(RecommendationCorpus.MaxRelatedCandidatesPerAuthor));
            Assert.That(candidates, Does.Contain(SameTags), "其他作者的作品不受影響");
            Assert.That(result, Does.Contain(popular));
            Assert.That(result, Does.Contain(SameTags));
        }

        /// <summary>
        /// 只取結果的內容識別
        /// </summary>
        private static List<ContentKey> Keys(IEnumerable<ScoredRecommendation> results) => results.Select(r => r.Content).ToList();

        /// <summary>
        /// 測試資料：來源作品、相同標籤、共同觀看、同系列、續作、沒有標籤、新帳號灌的共同觀看與文章
        /// </summary>
        private static RecommendationInput BuildInput(IEnumerable<ContentItem>? moreContents = null, IEnumerable<Interaction>? moreInteractions = null)
        {
            var contents = new List<ContentItem>
            {
                new(Source, "來源", AuthorA, AuthorA, [FantasyCategory, MagicTag], Now.AddDays(-100), Now.AddDays(-2), SeriesId),
                new(SameTags, "相同標籤", AuthorB, AuthorB, [FantasyCategory, MagicTag], Now.AddDays(-90), Now.AddDays(-3)),
                new(CoViewed, "共同觀看", AuthorC, AuthorC, [LoveCategory, RomanceTag], Now.AddDays(-80), Now.AddDays(-5)),
                new(SameSeries, "同系列", AuthorA, AuthorA, [FantasyCategory, MagicTag], Now.AddDays(-70), Now.AddDays(-5), SeriesId),
                new(Sequel, "續作", AuthorA, AuthorA, [FantasyCategory, MagicTag], Now.AddDays(-10), Now.AddDays(-1)),
                new(NoTags, "沒有標籤", AuthorD, AuthorD, [], Now.AddDays(-60), Now.AddDays(-30)),
                new(SameAuthorAsSameTags, "同作者的奇幻", AuthorB, AuthorB, [FantasyCategory], Now.AddDays(-50), Now.AddDays(-20)),
                new(NewbieCoViewed, "新帳號灌的", AuthorE, AuthorE, [LoveCategory], Now.AddDays(-5), Now.AddDays(-1)),
                new(Article, "魔法設定集", AuthorB, AuthorB, [MagicTag], Now.AddDays(-40), Now.AddDays(-40)),
            };

            var accounts = new List<ReaderAccount>
            {
                new("fan1", Now.AddYears(-1), false, false),
                new("fan2", Now.AddYears(-1), false, false),
                new("newbie1", Now.AddDays(-1), false, false),
                new("newbie2", Now.AddDays(-1), false, false),
                new(AuthorA, Now.AddYears(-2), false, false),
                new(AuthorB, Now.AddYears(-2), false, false),
                new(AuthorC, Now.AddYears(-2), false, false),
                new(AuthorD, Now.AddYears(-2), false, false),
                new(AuthorE, Now.AddYears(-2), false, false),
            };

            var interactions = new List<Interaction>
            {
                new("fan1", Source, InteractionKind.View, Now.AddDays(-1)),
                new("fan1", CoViewed, InteractionKind.View, Now.AddDays(-1)),
                new("fan2", Source, InteractionKind.View, Now.AddDays(-2)),
                new("fan2", CoViewed, InteractionKind.View, Now.AddDays(-2)),
                new("fan2", Article, InteractionKind.View, Now.AddDays(-2)),
                new("newbie1", Source, InteractionKind.View, Now.AddHours(-1)),
                new("newbie1", NewbieCoViewed, InteractionKind.View, Now.AddHours(-1)),
                new("newbie2", Source, InteractionKind.View, Now.AddHours(-1)),
                new("newbie2", NewbieCoViewed, InteractionKind.View, Now.AddHours(-1)),
            };

            contents.AddRange(moreContents ?? []);
            interactions.AddRange(moreInteractions ?? []);
            return new RecommendationInput
            {
                Now = Now,
                Contents = contents,
                TagNames = new Dictionary<int, string>
                {
                    [MagicTag] = "魔法",
                    [RomanceTag] = "戀愛",
                    [FantasyCategory] = "奇幻",
                    [LoveCategory] = "愛情",
                },
                CategoryTagIds = new HashSet<int> { FantasyCategory, LoveCategory },
                Accounts = accounts,
                Interactions = interactions,
                Readings = [],
                AuthorFollows = [],
                NotInterested = [],
                PreferredCategories = [],
                SequelChains = [new List<ContentKey> { Source, Sequel }],
            };
        }
    }
}
