using System.ComponentModel.DataAnnotations;

namespace DataAccess.Models.AchievementModel
{
    /// <summary>
    /// 成就分類。資料庫以名稱字串儲存，調整順序不影響既有資料
    /// </summary>
    public enum AchievementCategory
    {
        /// <summary>新手</summary>
        [Display(Name = "新手")]
        Starter,

        /// <summary>讀者</summary>
        [Display(Name = "讀者")]
        Reader,

        /// <summary>創作者</summary>
        [Display(Name = "創作者")]
        Creator,

        /// <summary>人氣</summary>
        [Display(Name = "人氣")]
        Popularity,

        /// <summary>社群</summary>
        [Display(Name = "社群")]
        Community,

        /// <summary>支持者</summary>
        [Display(Name = "支持者")]
        Supporter,

        /// <summary>年資</summary>
        [Display(Name = "年資")]
        Seniority,

        /// <summary>特殊與活動</summary>
        [Display(Name = "特殊與活動")]
        Special,
    }

    /// <summary>
    /// 成就等級，決定預設獎勵與顯示顏色
    /// </summary>
    public enum AchievementTier
    {
        /// <summary>銅</summary>
        [Display(Name = "銅")]
        Bronze,

        /// <summary>銀</summary>
        [Display(Name = "銀")]
        Silver,

        /// <summary>金</summary>
        [Display(Name = "金")]
        Gold,

        /// <summary>白金</summary>
        [Display(Name = "白金")]
        Platinum,
    }

    /// <summary>
    /// 成就的解鎖條件種類。每個指標對應一個數值，數值 ≥ 成就的門檻時解鎖。
    /// 資料庫以名稱字串儲存；新增指標要在 AchievementMetricCalculator 實作計算方式。
    /// </summary>
    public enum AchievementMetric
    {
        /// <summary>只能由管理員頒發</summary>
        Manual,

        /// <summary>已填寫自我介紹為 1</summary>
        ProfileIntroduction,

        /// <summary>打開過的創作數</summary>
        NovelsOpened,

        /// <summary>讀過的文章數</summary>
        ArticlesRead,

        /// <summary>讀到結尾的章節數</summary>
        EpisodesReadToEnd,

        /// <summary>已完結且全部章節都讀到結尾的作品數</summary>
        CompletedNovelsRead,

        /// <summary>讀過的作品分類數</summary>
        CategoriesRead,

        /// <summary>在章節發布後短時間內讀到結尾的次數</summary>
        EpisodeReadSoonAfterPublish,

        /// <summary>在台灣時間凌晨讀到結尾的次數</summary>
        EpisodeReadLateNight,

        /// <summary>投票次數</summary>
        VotesCast,

        /// <summary>用 In 幣投票的累計金額</summary>
        CoinsSpentOnVotes,

        /// <summary>留言數</summary>
        CommentsPosted,

        /// <summary>給別人的讚數</summary>
        AgreesGiven,

        /// <summary>自己的留言與回覆被別人讚的數量</summary>
        AgreesReceived,

        /// <summary>單則留言或回覆得到別人讚的最多數量</summary>
        MaxAgreesOnComment,

        /// <summary>成為章節第一則留言的次數</summary>
        FirstCommentOnEpisode,

        /// <summary>追蹤的作者數</summary>
        CreatorsFollowed,

        /// <summary>書櫃裡的作品數</summary>
        NovelsFollowed,

        /// <summary>擲骰次數</summary>
        DiceRolled,

        /// <summary>擲 20 面骰得到 20 的次數</summary>
        DiceCritical,

        /// <summary>擲 20 面骰得到 1 的次數</summary>
        DiceFumble,

        /// <summary>發表的創作數</summary>
        NovelsPublished,

        /// <summary>已發布的章節數</summary>
        EpisodesPublished,

        /// <summary>發表的一般文章數</summary>
        ArticlesPublished,

        /// <summary>已發布章節的累計字數</summary>
        WordsPublished,

        /// <summary>完結的作品數</summary>
        NovelsCompleted,

        /// <summary>建立的系列數</summary>
        SeriesCreated,

        /// <summary>排程發布的章節數</summary>
        EpisodesScheduled,

        /// <summary>用過標籤的作品與文章數</summary>
        TagsUsed,

        /// <summary>舉辦的投票數</summary>
        VotingsHosted,

        /// <summary>連續每週都有發表章節的最長週數</summary>
        WeeklyPublishStreak,

        /// <summary>在台灣時間凌晨發表章節的次數</summary>
        EpisodePublishedLateNight,

        /// <summary>讀到自己章節結尾的不同讀者數</summary>
        UniqueReaders,

        /// <summary>追隨者數</summary>
        Followers,

        /// <summary>發表的意見數</summary>
        FeedbacksPosted,

        /// <summary>被採納的意見數</summary>
        FeedbacksAccepted,

        /// <summary>贊助過的不同作者數</summary>
        CreatorsSponsored,

        /// <summary>曾經是每月贊助者為 1</summary>
        MonthlySponsor,

        /// <summary>收到的贊助筆數</summary>
        SponsorshipsReceived,

        /// <summary>註冊滿幾年</summary>
        MembershipYears,

        /// <summary>已成為專業作家（Profile.Professional）為 1</summary>
        Professional,

        /// <summary>在 beta 期間登入為 1（只在登入或造訪首頁時評估）</summary>
        BetaLogin,

        /// <summary>在台灣時間農曆除夕發表章節或留言的次數</summary>
        LunarNewYearEve,

        /// <summary>台灣時間今天是 4 月 1 日為 1（只在登入或造訪首頁時評估）</summary>
        AprilFools,

        /// <summary>已取得的新手類成就數（不含以此指標解鎖的成就）</summary>
        StarterSet,
    }
}
