using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.Dashboard;
using DataAccess.Models.StatisticalData;
using DataAccess.Services;

using Involver.Services.NotificationSetterService;

using InvolverTest.Infrastructure;

using Microsoft.EntityFrameworkCore;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>創作者月報的收件人、月份邊界、重跑與通知入口。</summary>
[TestFixture]
public class CreatorMonthlyReportServiceTests
{
    private static readonly DateOnly Month = new(2026, 1, 1);
    private const string Author = "author";
    private SqliteTestDatabase _database = null!;

    /// <summary>每個測試使用獨立的記憶體資料庫。</summary>
    [SetUp]
    public void SetUp()
    {
        _database = new SqliteTestDatabase();
        using var context = _database.CreateContext();
        context.Users.Add(new InvolverUser { Id = Author, UserName = Author });
        context.Profiles.Add(new Profile { ProfileID = Author, UserName = Author, SeqNo = 1 });
        context.SaveChanges();
    }

    /// <summary>關閉測試資料庫。</summary>
    [TearDown]
    public void TearDown() => _database.Dispose();

    /// <summary>沒有當月收入或瀏覽、其他幣別、已刪除作者的快照都不應產生通知。</summary>
    [Test]
    public async Task SendAsync_NoActivity_SkipsReport()
    {
        await using var context = _database.CreateContext();
        context.CoinMonthlyBalances.AddRange(
            new CoinMonthlyBalance { ProfileId = Author, Month = Month, CoinType = CoinType.Virtual, Credits = 50 },
            new CoinMonthlyBalance { ProfileId = Author, Month = Month, CoinType = CoinType.CreatorIncome, Debits = 30 });
        context.DailyContentStats.AddRange(
            new DailyContentStat { OwnerProfileId = Author, Date = Month.AddDays(-1), Views = 10 },
            new DailyContentStat { OwnerProfileId = Author, Date = Month.AddMonths(1), Views = 20 },
            new DailyContentStat { OwnerProfileId = "deleted", Date = Month, ContentId = 2, Views = 30 });
        await context.SaveChangesAsync();

        int count = await new CreatorMonthlyReportService(context).SendAsync(Month, CancellationToken.None);
        Assert.That(count, Is.Zero);
        Assert.That(await context.Notifications.AnyAsync(), Is.False);
    }

    /// <summary>收入與瀏覽各自都能觸發月報，已讀後重跑也不重複發送。</summary>
    [TestCase(10, 0)]
    [TestCase(0, 10)]
    public async Task SendAsync_OneMetric_RepeatedRunKeepsReadState(int income, int views)
    {
        await using var context = _database.CreateContext();
        if (income > 0)
        {
            context.CoinMonthlyBalances.Add(new CoinMonthlyBalance
            {
                ProfileId = Author,
                Month = Month,
                CoinType = CoinType.CreatorIncome,
                Credits = income,
            });
        }
        if (views > 0)
        {
            context.DailyContentStats.Add(new DailyContentStat { OwnerProfileId = Author, Date = Month, Views = views });
        }
        await context.SaveChangesAsync();

        var service = new CreatorMonthlyReportService(context);
        Assert.That(await service.SendAsync(Month, CancellationToken.None), Is.EqualTo(1));
        var inbox = new NotificationInbox(context);
        var items = await inbox.GetItemsAsync(Author, 0, 10, true, NotificationCategory.System);
        var item = items.Single();
        Assert.That(item.Type, Is.EqualTo(NotificationType.CreatorMonthlyReport));
        Assert.That(item.IconClass, Is.EqualTo("fa-chart-line"));
        Assert.That(await inbox.OpenAsync(Author, item.Id), Is.EqualTo("/Creator/Works"));

        await using var retry = _database.CreateContext();
        Assert.That(await new CreatorMonthlyReportService(retry).SendAsync(Month, CancellationToken.None), Is.Zero);
        Assert.That((await retry.Notifications.SingleAsync()).IsRead, Is.True);
    }

    /// <summary>超過摘要長度時仍保留四個數值，也能辨識已發送的月份。</summary>
    [Test]
    public async Task SendAsync_LargeNumbers_PreservesBothChanges()
    {
        await using var context = _database.CreateContext();
        context.CoinMonthlyBalances.Add(new CoinMonthlyBalance
        {
            ProfileId = Author,
            Month = Month,
            CoinType = CoinType.CreatorIncome,
            Credits = 90000000000.0625m,
        });
        for (int day = 0; day < 10; day++)
        {
            context.DailyContentStats.Add(new DailyContentStat { OwnerProfileId = Author, Date = Month.AddDays(day), Views = int.MaxValue });
        }
        await context.SaveChangesAsync();

        var service = new CreatorMonthlyReportService(context);
        await service.SendAsync(Month, CancellationToken.None);
        Assert.That(await service.SendAsync(Month, CancellationToken.None), Is.Zero);
        var report = await context.Notifications.SingleAsync();
        Assert.That(report.Title, Does.Contain("瀏覽 21474836470 次（較前月 +21474836470）"));
        Assert.That(report.Excerpt, Is.EqualTo("收入 90000000000.0625 In 幣（較前月 +90000000000.0625）"));
    }

    /// <summary>跨年彙整多篇作品，以收入合計而非結餘計算與前月的差異。</summary>
    [Test]
    public async Task SendAsync_January_ComparesWithDecember()
    {
        await using var context = _database.CreateContext();
        context.CoinMonthlyBalances.AddRange(
            new CoinMonthlyBalance { ProfileId = Author, Month = Month.AddMonths(-1), CoinType = CoinType.CreatorIncome, Credits = 14 },
            new CoinMonthlyBalance { ProfileId = Author, Month = Month, CoinType = CoinType.CreatorIncome, Credits = 12.5m, Debits = 14 });
        context.DailyContentStats.AddRange(
            new DailyContentStat { OwnerProfileId = Author, Date = Month.AddDays(-1), Views = 5 },
            new DailyContentStat { OwnerProfileId = Author, Date = Month, Views = 7, ContentType = ContentStatType.Novel },
            new DailyContentStat { OwnerProfileId = Author, Date = Month.AddDays(30), Views = 4, ContentType = ContentStatType.Article });
        await context.SaveChangesAsync();

        var service = new CreatorMonthlyReportService(context);
        await service.SendAsync(Month.AddMonths(-1), CancellationToken.None);
        await service.SendAsync(Month, CancellationToken.None);
        var reports = await context.Notifications.OrderBy(n => n.Id).ToListAsync();
        Assert.That(reports, Has.Count.EqualTo(2));
        Assert.That(reports[1].Title, Is.EqualTo("2026/01 創作者月報"));
        Assert.That(reports[1].Excerpt, Is.EqualTo("收入 12.5 In 幣（較前月 -1.5），瀏覽 11 次（較前月 +6）"));
    }
}
