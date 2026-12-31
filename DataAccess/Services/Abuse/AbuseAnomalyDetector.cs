using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.StatisticalData;
using DataAccess.Services.Recommendations;

using Microsoft.EntityFrameworkCore;

namespace DataAccess.Services.Abuse
{
    /// <summary>
    /// 名單上的帳號
    /// </summary>
    /// <param name="ProfileId">用戶 ID</param>
    /// <param name="UserName">用戶名</param>
    /// <param name="EnrolledAt">註冊時間（伺服器本地時間）</param>
    /// <param name="Banned">是否已封鎖</param>
    public sealed record SuspectAccount(string ProfileId, string? UserName, DateTime EnrolledAt, bool Banned);

    /// <summary>
    /// 短時間內大量領成就獎勵的帳號
    /// </summary>
    /// <param name="Account">帳號</param>
    /// <param name="Rewards">觀察時間內的獎勵筆數</param>
    /// <param name="Coins">觀察時間內的獎勵 In 幣</param>
    public sealed record RewardBurst(SuspectAccount Account, int Rewards, decimal Coins);

    /// <summary>
    /// 註冊時間集中、都完成了入門類成就的一群帳號
    /// </summary>
    /// <param name="From">第一個帳號的註冊時間（伺服器本地時間）</param>
    /// <param name="To">最後一個帳號的註冊時間（伺服器本地時間）</param>
    /// <param name="Accounts">帳號</param>
    public sealed record RegistrationCluster(DateTime From, DateTime To, IReadOnlyList<SuspectAccount> Accounts);

    /// <summary>
    /// 新帳號集中投給同一個選項。付費的票與免費的票分開判斷：付費的票看 In 幣占比，免費的票（票價 0）看票數占比
    /// </summary>
    /// <param name="VotingId">投票 ID</param>
    /// <param name="VotingTitle">投票標題</param>
    /// <param name="OptionContent">選項內容</param>
    /// <param name="EpisodeId">章節 ID</param>
    /// <param name="NovelTitle">作品標題</param>
    /// <param name="Accounts">投票的新帳號</param>
    /// <param name="IsFree">是否為免費的票</param>
    /// <param name="NewAccountCoins">這些新帳號投入的虛擬 In 幣；免費的票是 0</param>
    /// <param name="OptionCoins">選項目前的 In 幣</param>
    /// <param name="NewAccountVotes">這些新帳號的票數（只算同一類的票）</param>
    /// <param name="OptionVotes">選項目前的有效票數（付費與免費都算）</param>
    public sealed record VoteConcentration(
        int VotingId,
        string VotingTitle,
        string OptionContent,
        int EpisodeId,
        string NovelTitle,
        IReadOnlyList<SuspectAccount> Accounts,
        bool IsFree,
        decimal NewAccountCoins,
        decimal OptionCoins,
        int NewAccountVotes,
        int OptionVotes)
    {
        /// <summary>
        /// 新帳號占選項的比例：免費的票算票數，付費的票算 In 幣
        /// </summary>
        public double Share => IsFree
            ? AbuseAnomalyDetector.ShareOf(NewAccountVotes, OptionVotes)
            : AbuseAnomalyDetector.ShareOf(NewAccountCoins, OptionCoins);
    }

    /// <summary>
    /// 選項目前的總數，用來計算新帳號的占比
    /// </summary>
    /// <param name="Coins">In 幣</param>
    /// <param name="Votes">有效票數（付費與免費都算）</param>
    public sealed record OptionTotals(decimal Coins, int Votes);

    /// <summary>
    /// 新帳號集中投票的選項（還沒有載入投票與帳號的資料）
    /// </summary>
    /// <param name="OptionId">選項 ID</param>
    /// <param name="IsFree">是否為免費的票</param>
    /// <param name="ProfileIds">投票的新帳號</param>
    /// <param name="Votes">這些新帳號的票數</param>
    /// <param name="Coins">這些新帳號投入的虛擬 In 幣</param>
    public sealed record ConcentratedOption(int OptionId, bool IsFree, IReadOnlyList<string> ProfileIds, int Votes, decimal Coins);

    /// <summary>
    /// 一張用來判斷集中投票的票
    /// </summary>
    /// <param name="OptionId">選項 ID</param>
    /// <param name="ProfileId">投票者</param>
    /// <param name="Value">票價；0 是免費的票</param>
    /// <param name="IsVirtual">是否用虛擬 In 幣（免費的票沒有幣別，是 false）</param>
    /// <param name="IsNewAccount">投票時是否為新帳號</param>
    public sealed record VoteSample(int OptionId, string ProfileId, decimal Value, bool IsVirtual, bool IsNewAccount)
    {
        /// <summary>
        /// 是否為免費的票
        /// </summary>
        public bool IsFree => Value == 0;
    }

    /// <summary>
    /// 觀看集中在未登入、只看過這一部的工作階段的作品
    /// </summary>
    /// <param name="Content">作品或文章</param>
    /// <param name="Title">標題</param>
    /// <param name="SingleViewSessions">觀察期間只有這一筆觀看紀錄的未登入工作階段數</param>
    /// <param name="Views">觀察期間的觀看數（包含會員）</param>
    public sealed record ViewConcentration(ContentKey Content, string Title, int SingleViewSessions, int Views)
    {
        /// <summary>
        /// 這些工作階段占觀看數的比例
        /// </summary>
        public double Share => AbuseAnomalyDetector.ShareOf(SingleViewSessions, Views);
    }

    /// <summary>
    /// 帳號異常名單
    /// </summary>
    /// <param name="RewardBursts">短時間大量領獎</param>
    /// <param name="Clusters">集中註冊</param>
    /// <param name="VoteConcentrations">新帳號集中投票</param>
    /// <param name="ViewConcentrations">未登入觀看集中的作品；沒有對應的帳號，不計入 <see cref="OpenSuspectCount"/></param>
    public sealed record AbuseReport(
        IReadOnlyList<RewardBurst> RewardBursts,
        IReadOnlyList<RegistrationCluster> Clusters,
        IReadOnlyList<VoteConcentration> VoteConcentrations,
        IReadOnlyList<ViewConcentration> ViewConcentrations)
    {
        /// <summary>
        /// 名單上未封鎖的帳號數（同一個帳號只算一次）
        /// </summary>
        public int OpenSuspectCount => RewardBursts.Select(r => r.Account)
            .Concat(Clusters.SelectMany(c => c.Accounts))
            .Concat(VoteConcentrations.SelectMany(v => v.Accounts))
            .Where(a => !a.Banned)
            .Select(a => a.ProfileId)
            .Distinct()
            .Count();

        /// <summary>
        /// 所有訊號都沒有
        /// </summary>
        public bool IsEmpty => RewardBursts.Count == 0 && Clusters.Count == 0 && VoteConcentrations.Count == 0 && ViewConcentrations.Count == 0;
    }

    /// <summary>
    /// 成就與任務發幣的防濫用（Issue #327）：找出可能開分身濫用獎勵或灌票的帳號，以及觀看來源異常的作品，給管理員判斷，
    /// 處理方式是後台的封鎖、撤銷投票與撤回成就。網站後台開啟時計算，每日排程也會檢查並寫進重要事件。
    /// 門檻在推薦設定的「帳號異常警示」群組；新帳號的天數沿用「帳號可信度」的 <c>TrustMinAccountAgeDays</c>
    /// </summary>
    /// <param name="context">資料庫</param>
    public class AbuseAnomalyDetector(ApplicationDbContext context)
    {
        /// <summary>
        /// 集中註冊、集中投票與觀看集中觀察最近幾天
        /// </summary>
        public const int ObservationDays = 7;

        /// <summary>
        /// 觀看集中：觀察期間至少有幾個只看過這一部的未登入工作階段才列出
        /// </summary>
        public const int ViewMinSessions = 100;

        /// <summary>
        /// 觀看集中：這些工作階段至少占作品觀看數的比例（0～1）
        /// </summary>
        public const double ViewMinShare = 0.8;

        /// <summary>
        /// 計算異常名單
        /// </summary>
        /// <param name="settings">門檻</param>
        /// <param name="utcNow">目前的 UTC 時間</param>
        /// <param name="localNow">伺服器本地的現在時間（和 <c>EnrollmentDate</c> 同一時區）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>異常名單</returns>
        public async Task<AbuseReport> DetectAsync(
            RecommendationSettings settings,
            DateTime utcNow,
            DateTime localNow,
            CancellationToken cancellationToken = default)
        {
            var rewardBursts = await FindRewardBurstsAsync(settings, utcNow, cancellationToken);
            var clusters = await FindRegistrationClustersAsync(settings, localNow, cancellationToken);
            // 兩個時間是分別讀取的，相差幾個 tick；時差取到整分鐘
            var localUtcOffset = TimeSpan.FromMinutes(Math.Round((localNow - utcNow).TotalMinutes));
            var concentrations = await FindVoteConcentrationsAsync(settings, utcNow, localUtcOffset, cancellationToken);
            var viewConcentrations = await FindViewConcentrationsAsync(localNow, cancellationToken);
            return new AbuseReport(rewardBursts, clusters, concentrations, viewConcentrations);
        }

        /// <summary>
        /// 從註冊時間排序後的帳號找出集中註冊的群：任一帳號往後指定分鐘內註冊的帳號達到門檻就算一群，重疊的群合併
        /// </summary>
        /// <param name="accounts">完成入門類成就的近期新帳號</param>
        /// <param name="minutes">間隔分鐘</param>
        /// <param name="minAccounts">一群至少幾個帳號</param>
        /// <returns>群，依時間排序</returns>
        public static List<RegistrationCluster> FindClusters(IEnumerable<SuspectAccount> accounts, int minutes, int minAccounts)
        {
            var sorted = accounts.OrderBy(a => a.EnrolledAt).ThenBy(a => a.ProfileId, StringComparer.Ordinal).ToList();
            var window = TimeSpan.FromMinutes(minutes);
            var clusters = new List<RegistrationCluster>();

            int start = -1, end = -1;
            for (int i = 0; i < sorted.Count; i++)
            {
                var j = i;
                while (j + 1 < sorted.Count && sorted[j + 1].EnrolledAt - sorted[i].EnrolledAt <= window)
                {
                    j++;
                }

                if (j - i + 1 < minAccounts)
                {
                    continue;
                }

                if (start >= 0 && i <= end)
                {
                    end = Math.Max(end, j);
                }
                else
                {
                    AddCluster();
                    (start, end) = (i, j);
                }
            }

            AddCluster();
            return clusters;

            void AddCluster()
            {
                if (start < 0)
                {
                    return;
                }

                var members = sorted.GetRange(start, end - start + 1);
                clusters.Add(new RegistrationCluster(members[0].EnrolledAt, members[^1].EnrolledAt, members));
            }
        }

        /// <summary>
        /// 找出新帳號用虛擬 In 幣或免費的票集中投票的選項：新帳號數與占比都達到門檻。
        /// 兩類的票分開判斷，占比的算法見 <see cref="VoteConcentration.Share"/>；用實體 In 幣投的票不算
        /// </summary>
        /// <param name="votes">觀察期間的有效票</param>
        /// <param name="optionTotals">選項目前的 In 幣與票數</param>
        /// <param name="minAccounts">至少幾個新帳號</param>
        /// <param name="minShare">新帳號至少占選項的比例</param>
        /// <returns>選項，依新帳號數排序</returns>
        public static List<ConcentratedOption> FindConcentratedOptions(
            IEnumerable<VoteSample> votes,
            IReadOnlyDictionary<int, OptionTotals> optionTotals,
            int minAccounts,
            double minShare)
        {
            return votes
                .Where(v => v.IsNewAccount && (v.IsFree || v.IsVirtual))
                .GroupBy(v => (v.OptionId, v.IsFree))
                .Select(g => new ConcentratedOption(
                    g.Key.OptionId,
                    g.Key.IsFree,
                    g.Select(v => v.ProfileId).Distinct(StringComparer.Ordinal).ToList(),
                    g.Count(),
                    g.Sum(v => v.Value)))
                .Where(o => o.ProfileIds.Count >= minAccounts)
                .Where(o =>
                {
                    var totals = optionTotals.GetValueOrDefault(o.OptionId);
                    var share = o.IsFree ? ShareOf(o.Votes, totals?.Votes ?? 0) : ShareOf(o.Coins, totals?.Coins ?? 0);
                    return share >= minShare;
                })
                .OrderByDescending(o => o.ProfileIds.Count)
                .ThenBy(o => o.OptionId)
                .ThenBy(o => o.IsFree)
                .ToList();
        }

        /// <summary>
        /// 占總數的比例；總數是 0 時視為全部
        /// </summary>
        /// <param name="part">部分</param>
        /// <param name="total">總數</param>
        /// <returns>比例（0～1）</returns>
        internal static double ShareOf(decimal part, decimal total) => total <= 0 ? 1 : (double)(part / total);

        /// <summary>
        /// 找出觀察時間內自己解鎖的成就獎勵達到筆數的帳號
        /// </summary>
        /// <param name="settings">門檻</param>
        /// <param name="utcNow">目前的 UTC 時間</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>依筆數排序</returns>
        private async Task<List<RewardBurst>> FindRewardBurstsAsync(RecommendationSettings settings, DateTime utcNow, CancellationToken cancellationToken)
        {
            // 只看使用者自己解鎖的成就獎勵；管理員補發、大放送記成 AchievementGrantReward，不在這裡
            var since = utcNow.AddHours(-settings.AbuseRewardWindowHours);
            // 在資料庫端分組，只帶回達到筆數的帳號（後台總覽每次開啟都會計算）
            var minCount = settings.AbuseRewardMinCount;
            var bursts = (await context.CoinTransactions
                    .Where(t => t.TransactionType == CoinTransactionType.AchievementReward && t.CreatedAt >= since)
                    .GroupBy(t => t.ProfileId)
                    .Where(g => g.Count() >= minCount)
                    .Select(g => new { ProfileId = g.Key, Count = g.Count(), Coins = g.Sum(t => t.Amount) })
                    .ToListAsync(cancellationToken))
                .Select(b => (b.ProfileId, b.Count, b.Coins))
                .ToList();
            if (bursts.Count == 0)
            {
                return [];
            }

            var accounts = await LoadAccountsAsync(bursts.Select(b => b.ProfileId).ToList(), cancellationToken);
            return bursts
                .Where(b => accounts.ContainsKey(b.ProfileId))
                .Select(b => new RewardBurst(accounts[b.ProfileId], b.Count, b.Coins))
                .OrderByDescending(b => b.Rewards)
                .ToList();
        }

        /// <summary>
        /// 找出最近註冊、完成入門類成就的帳號中，註冊時間集中的群
        /// </summary>
        /// <param name="settings">門檻</param>
        /// <param name="localNow">伺服器本地的現在時間</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>群</returns>
        private async Task<List<RegistrationCluster>> FindRegistrationClustersAsync(RecommendationSettings settings, DateTime localNow, CancellationToken cancellationToken)
        {
            var since = localNow.AddDays(-ObservationDays);
            var accounts = await context.Profiles
                .Where(p => p.EnrollmentDate >= since)
                .Where(p => context.Set<ProfileAchievement>()
                    .Any(pa => pa.ProfileID == p.ProfileID && pa.Achievement!.Category == AchievementCategory.Starter))
                .Select(p => new SuspectAccount(p.ProfileID, p.UserName, p.EnrollmentDate, p.Banned))
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return FindClusters(accounts, settings.AbuseClusterMinutes, settings.AbuseClusterMinAccounts);
        }

        /// <summary>
        /// 找出最近新帳號用虛擬 In 幣或免費的票集中投票的選項
        /// </summary>
        /// <param name="settings">門檻</param>
        /// <param name="utcNow">目前的 UTC 時間</param>
        /// <param name="localUtcOffset">伺服器本地時間與 UTC 的時差</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>選項</returns>
        private async Task<List<VoteConcentration>> FindVoteConcentrationsAsync(
            RecommendationSettings settings,
            DateTime utcNow,
            TimeSpan localUtcOffset,
            CancellationToken cancellationToken)
        {
            // TrustMinAccountAgeDays 設成 0 表示不區分新帳號，這個訊號也一併關閉
            if (settings.TrustMinAccountAgeDays <= 0)
            {
                return [];
            }

            var since = utcNow.AddDays(-ObservationDays);
            var rows = await (
                    from vote in context.Votes
                    join profile in context.Profiles on vote.OwnerID equals profile.ProfileID
                    where vote.CreatedAt >= since && vote.RevokedAt == null && vote.NormalOptionID != null
                    select new
                    {
                        OptionId = vote.NormalOptionID!.Value,
                        profile.ProfileID,
                        vote.Value,
                        vote.CoinType,
                        vote.CreatedAt,
                        profile.EnrollmentDate,
                    })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var samples = rows.Select(r => new VoteSample(
                r.OptionId,
                r.ProfileID,
                r.Value,
                r.CoinType == CoinType.Virtual,
                VoteTrust.WasNewAccountWhenVoting(r.CreatedAt, r.EnrollmentDate, settings.TrustMinAccountAgeDays, localUtcOffset)));

            var optionIds = rows.Select(r => r.OptionId).Distinct().ToList();
            var options = await context.NormalOptions
                .Where(o => optionIds.Contains(o.NormalOptionID))
                .Select(o => new
                {
                    o.NormalOptionID,
                    o.Content,
                    o.TotalCoins,
                    Votes = o.Votes!.Count(v => v.RevokedAt == null),
                    o.VotingID,
                    VotingTitle = o.Voting!.Title,
                    o.Voting.EpisodeID,
                    NovelTitle = o.Voting.Episode!.Novel!.Title,
                })
                .AsNoTracking()
                .ToDictionaryAsync(o => o.NormalOptionID, cancellationToken);

            var concentrated = FindConcentratedOptions(
                samples,
                options.ToDictionary(o => o.Key, o => new OptionTotals(o.Value.TotalCoins, o.Value.Votes)),
                settings.AbuseVoteMinAccounts,
                settings.AbuseVoteMinShare);
            if (concentrated.Count == 0)
            {
                return [];
            }

            var accounts = await LoadAccountsAsync(concentrated.SelectMany(c => c.ProfileIds).Distinct().ToList(), cancellationToken);
            return concentrated
                .Where(c => options.ContainsKey(c.OptionId))
                .Select(c =>
                {
                    var option = options[c.OptionId];
                    return new VoteConcentration(
                        option.VotingID,
                        option.VotingTitle,
                        option.Content ?? string.Empty,
                        option.EpisodeID,
                        option.NovelTitle,
                        c.ProfileIds.Where(accounts.ContainsKey).Select(id => accounts[id]).ToList(),
                        c.IsFree,
                        c.Coins,
                        option.TotalCoins,
                        c.Votes,
                        option.Votes);
                })
                .ToList();
        }

        /// <summary>
        /// 找出最近的觀看集中在未登入、只看過這一部的工作階段的作品。公開的作品才列出：被封鎖或刪除的已經處理過。
        /// 通常第一個查詢就沒有符合的作品，只有觀看數達到門檻時才會執行後面的查詢
        /// </summary>
        /// <param name="localNow">伺服器本地的現在時間（和 <c>View.CreateTime</c> 同一時區）</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>作品，依工作階段數排序</returns>
        private async Task<List<ViewConcentration>> FindViewConcentrationsAsync(DateTime localNow, CancellationToken cancellationToken)
        {
            var since = localNow.AddDays(-ObservationDays);
            var recent = context.Views.Where(v => v.CreateTime >= since);
            var candidates = await recent
                .GroupBy(v => new { v.NovelId, v.ArticleId })
                .Where(g => g.Count(v => v.UserId == null) >= ViewMinSessions)
                .Select(g => new { g.Key.NovelId, g.Key.ArticleId, Views = g.Count() })
                .ToListAsync(cancellationToken);
            if (candidates.Count == 0)
            {
                return [];
            }

            // 只有一筆紀錄的群，Max 就是那一筆的對象
            var sessions = (await recent
                    .Where(v => v.UserId == null)
                    .GroupBy(v => v.SessionId)
                    .Where(g => g.Count() == 1)
                    .Select(g => new { NovelId = g.Max(v => v.NovelId), ArticleId = g.Max(v => v.ArticleId) })
                    .GroupBy(s => new { s.NovelId, s.ArticleId })
                    .Select(g => new { g.Key.NovelId, g.Key.ArticleId, Count = g.Count() })
                    .ToListAsync(cancellationToken))
                .ToDictionary(s => (s.NovelId, s.ArticleId), s => s.Count);

            var concentrated = candidates
                .Select(c => (c.NovelId, c.ArticleId, Sessions: sessions.GetValueOrDefault((c.NovelId, c.ArticleId)), c.Views))
                .Where(c => c.Sessions >= ViewMinSessions && ShareOf(c.Sessions, c.Views) >= ViewMinShare)
                .ToList();
            if (concentrated.Count == 0)
            {
                return [];
            }

            var novelIds = concentrated.Where(c => c.NovelId != null).Select(c => c.NovelId!.Value).ToList();
            var novels = await context.Novels
                .WhereReadable(ContentViewer.Anonymous)
                .Where(n => novelIds.Contains(n.NovelID))
                .Select(n => new { n.NovelID, n.Title })
                .ToDictionaryAsync(n => ContentKey.Novel(n.NovelID), n => n.Title, cancellationToken);
            var articleIds = concentrated.Where(c => c.ArticleId != null).Select(c => c.ArticleId!.Value).ToList();
            var articles = await context.Articles
                .WhereReadable(ContentViewer.Anonymous)
                .Where(a => articleIds.Contains(a.ArticleID))
                .Select(a => new { a.ArticleID, a.Title })
                .ToDictionaryAsync(a => ContentKey.Article(a.ArticleID), a => a.Title, cancellationToken);

            var titles = novels.Concat(articles).ToDictionary(t => t.Key, t => t.Value);
            return concentrated
                .Select(c => (Content: c.NovelId is { } novelId ? ContentKey.Novel(novelId) : ContentKey.Article(c.ArticleId ?? 0), c.Sessions, c.Views))
                .Where(c => titles.ContainsKey(c.Content))
                .Select(c => new ViewConcentration(c.Content, titles[c.Content], c.Sessions, c.Views))
                .OrderByDescending(c => c.SingleViewSessions)
                .ThenBy(c => c.Content)
                .ToList();
        }

        /// <summary>
        /// 載入名單上的帳號
        /// </summary>
        /// <param name="profileIds">用戶 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>用戶 ID → 帳號</returns>
        private Task<Dictionary<string, SuspectAccount>> LoadAccountsAsync(List<string> profileIds, CancellationToken cancellationToken)
        {
            return context.Profiles
                .Where(p => profileIds.Contains(p.ProfileID))
                .Select(p => new SuspectAccount(p.ProfileID, p.UserName, p.EnrollmentDate, p.Banned))
                .AsNoTracking()
                .ToDictionaryAsync(a => a.ProfileId, StringComparer.Ordinal, cancellationToken);
        }
    }
}
