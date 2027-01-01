using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;
using DataAccess.Models.StatisticalData;

using Involver.Services;

using InvolverTest.Infrastructure;

using Microsoft.Extensions.Caching.Memory;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>
/// <see cref="NovelCoinRanking"/> 的測試：不計不可信帳號的票、名次短暫快取、依名次排序
/// </summary>
[TestFixture]
public class NovelCoinRankingTests
{
    private const int MinAccountAgeDays = 7;

    private SqliteTestDatabase _database = null!;
    private MemoryCache _cache = null!;

    [SetUp]
    public void SetUp()
    {
        _database = new SqliteTestDatabase();
        _cache = new MemoryCache(new MemoryCacheOptions());
        using var context = _database.CreateContext();
        AddUser(context, "author", 1, DateTime.Now.AddYears(-1));
        AddUser(context, "newcomer", 2, DateTime.Now.AddDays(-1));

        // 1 的 In 幣最多，但大部分來自新帳號的虛擬 In 幣票，可信的只剩 10
        AddNovel(context, 1, monthlyCoins: 100, totalCoins: 100);
        AddNovel(context, 2, monthlyCoins: 50, totalCoins: 50);
        AddNovel(context, 3, monthlyCoins: 50, totalCoins: 80);
        AddNovel(context, 4, monthlyCoins: 0, totalCoins: 0);
        context.Votings.Add(new Voting
        {
            Title = "投票",
            EpisodeID = 1,
            OwnerID = "author",
            CreateTime = DateTime.Now,
            NormalOptions =
            [
                new NormalOption
                {
                    Content = "選項",
                    Votes = [new Vote { OwnerID = "newcomer", Value = 90, CoinType = CoinType.Virtual, CreatedAt = DateTime.UtcNow }],
                },
            ],
        });
        context.SaveChanges();
    }

    [TearDown]
    public void TearDown()
    {
        _database.Dispose();
        _cache.Dispose();
    }

    [Test]
    public async Task GetRanksAsync_WithUntrustedVotes_RanksByTrustedCoins()
    {
        var ranks = await GetRanksAsync();

        Assert.That(ranks.OrderBy(r => r.Value).Select(r => r.Key), Is.EqualTo(new[] { 3, 2, 1, 4 }));
    }

    [Test]
    public async Task GetRanksAsync_WithinCacheDuration_ReturnsCachedRanks()
    {
        var first = await GetRanksAsync();
        using (var context = _database.CreateContext())
        {
            context.Novels.Single(n => n.NovelID == 4).MonthlyCoins = 1000;
            context.SaveChanges();
        }

        Assert.That(await GetRanksAsync(), Is.SameAs(first));
    }

    [TestCase(true, new[] { 3, 2, 1, 9, 8 })]
    [TestCase(false, new[] { 8, 9, 1, 2, 3 })]
    public void SortByRank_WithUnrankedNovels_TreatsThemAsFewestCoins(bool descending, int[] expected)
    {
        var ranks = new Dictionary<int, int> { [3] = 0, [2] = 1, [5] = 2, [1] = 3 };

        Assert.That(NovelCoinRanking.SortByRank([1, 2, 3, 8, 9], ranks, descending), Is.EqualTo(expected));
    }

    /// <summary>
    /// 用新的 DbContext 取得名次，快取共用
    /// </summary>
    /// <returns>作品 ID → 名次</returns>
    private async Task<IReadOnlyDictionary<int, int>> GetRanksAsync()
    {
        await using var context = _database.CreateContext();
        return await NovelCoinRanking.GetRanksAsync(context, _cache, MinAccountAgeDays, CancellationToken.None);
    }

    /// <summary>
    /// 建立會員
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="id">會員 ID</param>
    /// <param name="seqNo">流水號</param>
    /// <param name="enrolled">註冊時間</param>
    private static void AddUser(ApplicationDbContext context, string id, int seqNo, DateTime enrolled)
    {
        context.Users.Add(new InvolverUser { Id = id, UserName = id });
        context.Profiles.Add(new Profile { ProfileID = id, UserName = id, SeqNo = seqNo, EnrollmentDate = enrolled });
    }

    /// <summary>
    /// 建立有一章的作品
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="id">作品 ID，也是章節 ID</param>
    /// <param name="monthlyCoins">月累積 In 幣</param>
    /// <param name="totalCoins">總累積 In 幣</param>
    private static void AddNovel(ApplicationDbContext context, int id, int monthlyCoins, int totalCoins)
    {
        context.Novels.Add(new Novel
        {
            NovelID = id,
            Title = $"小說 {id}",
            Introduction = "介紹",
            ProfileID = "author",
            MonthlyCoins = monthlyCoins,
            TotalCoins = totalCoins,
        });
        context.Episodes.Add(new Episode { EpisodeID = id, Title = "第一章", Content = "內容", NovelID = id, OwnerID = "author" });
    }
}
