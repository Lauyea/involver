using System;
using System.Collections.Generic;
using System.Linq;

using DataAccess.Services.Recommendations;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// Issue #241：推薦以續作串為單位、同系列只是小的加分。
    /// 以〈中土世界〉為例：精靈寶鑽、哈比人歷險記各自獨立，魔戒 1 → 2 → 3 是一串續作
    /// </summary>
    [TestFixture]
    public class WeightedRecommendationScorerSequelTests
    {
        private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0);

        private const string Reader = "reader";
        private const string Tolkien = "tolkien";
        private const string OtherAuthor = "other";
        private const int MiddleEarth = 1;
        private const int FantasyTag = 1;
        private const int RomanceTag = 2;

        private static readonly ContentKey Silmarillion = ContentKey.Novel(10);
        private static readonly ContentKey Hobbit = ContentKey.Novel(11);
        private static readonly ContentKey Romance = ContentKey.Novel(12);
        private static readonly ContentKey Rings1 = ContentKey.Novel(20);
        private static readonly ContentKey Rings2 = ContentKey.Novel(21);
        private static readonly ContentKey Rings3 = ContentKey.Novel(22);
        private static readonly ContentKey OtherFantasy = ContentKey.Novel(30);

        private readonly WeightedRecommendationScorer _scorer = new();

        [Test]
        public void Recommend_WhenReaderReadFirstPart_RecommendsNextPartOnly()
        {
            var result = Recommend(BuildInput([Rings1]));

            Assert.That(result.Select(r => r.Content), Does.Contain(Rings2));
            Assert.That(result.Select(r => r.Content), Does.Not.Contain(Rings3));
            Assert.That(result.Single(r => r.Content == Rings2).Reason, Is.EqualTo("接續你讀過的《魔戒首部曲》"));
        }

        [Test]
        public void Recommend_WhenReaderReadNoPart_RecommendsFirstPartOnly()
        {
            var result = Recommend(BuildInput([OtherFantasy])).Select(r => r.Content).ToList();

            Assert.That(result, Does.Contain(Rings1));
            Assert.That(result, Does.Not.Contain(Rings2));
            Assert.That(result, Does.Not.Contain(Rings3));
        }

        [Test]
        public void Recommend_WhenReaderReadFirstPart_KeepsOtherSeriesWorksSeparate()
        {
            var result = Recommend(BuildInput([Rings1])).Select(r => r.Content).ToList();

            Assert.That(result, Does.Contain(Silmarillion));
            Assert.That(result, Does.Contain(Hobbit));
        }

        [Test]
        public void Recommend_WhenPartIsMarkedNotInterested_ExcludesWholeChain()
        {
            var result = Recommend(BuildInput([OtherFantasy], notInterested: [(Reader, Rings1)])).Select(r => r.Content).ToList();

            Assert.That(result, Does.Not.Contain(Rings1));
            Assert.That(result, Does.Not.Contain(Rings2));
            Assert.That(result, Does.Not.Contain(Rings3));
        }

        [Test]
        public void Recommend_WithSameSeriesButUnrelatedContent_DoesNotUseSeriesReason()
        {
            var result = Recommend(BuildInput([Rings1]));

            Assert.That(result.Any(r => r.Content == Romance && r.Reason.Contains("同系列")), Is.False);
        }

        [Test]
        public void Recommend_WithSameSeriesAndRelatedContent_ScoresHigherThanWithoutSeries()
        {
            var withSeries = Recommend(BuildInput([Rings1])).Single(r => r.Content == Hobbit).Score;
            var withoutSeries = Recommend(BuildInput([Rings1], withSeries: false)).Single(r => r.Content == Hobbit).Score;

            Assert.That(withSeries, Is.GreaterThan(withoutSeries));
        }

        /// <summary>
        /// 為 reader 計算推薦
        /// </summary>
        private IReadOnlyList<ScoredRecommendation> Recommend(RecommendationInput input)
        {
            // 同一位作者的作品很多，放寬同作者上限才看得出續作串的效果
            var settings = new RecommendationSettings { MaxPerAuthor = 10, ExplorationSlots = 0 };
            return _scorer.Recommend(new RecommendationCorpus(input, settings), Reader);
        }

        /// <summary>
        /// 〈中土世界〉的作品、每部都有讀者；reader 看過 <paramref name="readerViewed"/>
        /// </summary>
        private static RecommendationInput BuildInput(
            IReadOnlyList<ContentKey> readerViewed,
            IReadOnlyList<(string, ContentKey)>? notInterested = null,
            bool withSeries = true)
        {
            int? series = withSeries ? MiddleEarth : null;
            var contents = new List<ContentItem>
            {
                new(Silmarillion, "精靈寶鑽", Tolkien, Tolkien, [FantasyTag], Now.AddDays(-300), Now.AddDays(-300), series),
                new(Hobbit, "哈比人歷險記", Tolkien, Tolkien, [FantasyTag], Now.AddDays(-280), Now.AddDays(-280), series),
                new(Romance, "精靈的戀愛", Tolkien, Tolkien, [RomanceTag], Now.AddDays(-260), Now.AddDays(-260), series),
                new(Rings1, "魔戒首部曲", Tolkien, Tolkien, [FantasyTag], Now.AddDays(-240), Now.AddDays(-240), series),
                new(Rings2, "魔戒二部曲", Tolkien, Tolkien, [FantasyTag], Now.AddDays(-220), Now.AddDays(-220), series),
                new(Rings3, "魔戒三部曲", Tolkien, Tolkien, [FantasyTag], Now.AddDays(-200), Now.AddDays(-200), series),
                new(OtherFantasy, "別的奇幻", OtherAuthor, OtherAuthor, [FantasyTag], Now.AddDays(-100), Now.AddDays(-100)),
            };

            var accounts = new List<ReaderAccount>
            {
                new(Reader, Now.AddYears(-1), false, false),
                new(Tolkien, Now.AddYears(-2), false, false),
                new(OtherAuthor, Now.AddYears(-2), false, false),
            };

            // 每部作品都有一些讀者，讓熱門候選有東西
            var interactions = new List<Interaction>();
            for (var i = 0; i < 5; i++)
            {
                var fan = $"fan{i}";
                accounts.Add(new ReaderAccount(fan, Now.AddYears(-1), false, false));
                foreach (var content in contents)
                {
                    interactions.Add(new Interaction(fan, content.Key, InteractionKind.View, Now.AddDays(-1)));
                }
            }

            interactions.AddRange(readerViewed.Select(k => new Interaction(Reader, k, InteractionKind.View, Now.AddDays(-1))));

            return new RecommendationInput
            {
                Now = Now,
                Contents = contents,
                TagNames = new Dictionary<int, string> { [FantasyTag] = "奇幻", [RomanceTag] = "戀愛" },
                CategoryTagIds = new HashSet<int>(),
                Accounts = accounts,
                Interactions = interactions,
                NotInterested = notInterested ?? [],
                SequelChains = [new List<ContentKey> { Rings1, Rings2, Rings3 }],
            };
        }
    }
}
