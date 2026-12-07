using DataAccess.Models.AchievementModel;

namespace Involver.Services;

/// <summary>
/// 常用的成就評估組合：同一個動作會影響好幾個指標時，呼叫端用這裡的組合，避免各處漏掉某個指標
/// </summary>
public static class AchievementTriggers
{
    /// <summary>
    /// 造訪首頁或自己的個人頁：只放計算很便宜的指標，因為每次造訪都會評估
    /// </summary>
    public static readonly AchievementMetric[] Visit =
    [
        AchievementMetric.MembershipYears,
        AchievementMetric.BetaLogin,
        AchievementMetric.AprilFools,
    ];

    /// <summary>
    /// 發表章節。排程章節到時間才算發表，所以登入時也會評估一次
    /// </summary>
    public static readonly AchievementMetric[] EpisodePublished =
    [
        AchievementMetric.EpisodesPublished,
        AchievementMetric.EpisodesScheduled,
        AchievementMetric.WordsPublished,
        AchievementMetric.WeeklyPublishStreak,
        AchievementMetric.EpisodePublishedLateNight,
        AchievementMetric.LunarNewYearEve,
    ];

    /// <summary>
    /// 登入：造訪的指標，加上排程章節到時間後的創作指標。
    /// 累計字數要讀出全部章節內容，不在每次登入計算，下次發表章節時再一起算
    /// </summary>
    public static readonly AchievementMetric[] Login =
    [
        .. Visit,
        .. EpisodePublished.Where(m => m != AchievementMetric.WordsPublished),
    ];

    /// <summary>
    /// 發表留言
    /// </summary>
    public static readonly AchievementMetric[] CommentPosted =
    [
        AchievementMetric.CommentsPosted,
        AchievementMetric.FirstCommentOnEpisode,
        AchievementMetric.LunarNewYearEve,
    ];

    /// <summary>
    /// 留言裡擲了骰子
    /// </summary>
    public static readonly AchievementMetric[] DiceRolled =
    [
        AchievementMetric.DiceRolled,
        AchievementMetric.DiceCritical,
        AchievementMetric.DiceFumble,
    ];

    /// <summary>
    /// 留言或回覆被別人按讚（評估的是作者）
    /// </summary>
    public static readonly AchievementMetric[] AgreeReceived =
    [
        AchievementMetric.AgreesReceived,
        AchievementMetric.MaxAgreesOnComment,
    ];

    /// <summary>
    /// 讀到章節結尾（評估的是讀者）
    /// </summary>
    public static readonly AchievementMetric[] EpisodeReadToEnd =
    [
        AchievementMetric.EpisodesReadToEnd,
        AchievementMetric.NovelsOpened,
        AchievementMetric.CompletedNovelsRead,
        AchievementMetric.CategoriesRead,
        AchievementMetric.EpisodeReadSoonAfterPublish,
        AchievementMetric.EpisodeReadLateNight,
    ];

    /// <summary>
    /// 贊助作者或用 In 幣投票（評估的是花費 In 幣的人；收到贊助的作者另外評估 <see cref="AchievementMetric.SponsorshipsReceived"/>）。
    /// 所有呼叫 <c>CoinService.TrySpendAsync</c> 的地方都要評估這一組，<see cref="AchievementMetric.CoinsSpent"/> 才不會漏算
    /// </summary>
    public static readonly AchievementMetric[] Sponsored =
    [
        AchievementMetric.CreatorsSponsored,
        AchievementMetric.MonthlySponsor,
        AchievementMetric.CoinsSpent,
    ];

    /// <summary>
    /// 作品收到贊助或用 In 幣投的票（評估的是作品的作者）
    /// </summary>
    public static readonly AchievementMetric[] NovelSponsorshipReceived =
    [
        AchievementMetric.SponsorshipsReceived,
        AchievementMetric.NovelCoinsReceived,
        AchievementMetric.ShortNovelCoinsReceived,
    ];

    /// <summary>
    /// 只在登入當下才有意義的指標（例如 beta 期間登入、4 月 1 日登入）。補發時不評估，否則所有人都會解鎖
    /// </summary>
    public static readonly AchievementMetric[] LoginMoment =
    [
        AchievementMetric.BetaLogin,
        AchievementMetric.AprilFools,
    ];

    /// <summary>
    /// 補發與改版重新評估時檢查的指標：管理員頒發與登入當下的指標以外，全部都評估
    /// </summary>
    public static readonly AchievementMetric[] Backfill = Enum.GetValues<AchievementMetric>()
        .Where(m => m != AchievementMetric.Manual && !LoginMoment.Contains(m))
        .ToArray();
}
