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
        [Display(Name = "管理員頒發")]
        Manual,

        /// <summary>已填寫自我介紹為 1</summary>
        [Display(Name = "填寫自我介紹")]
        ProfileIntroduction,

        /// <summary>打開過的創作數</summary>
        [Display(Name = "打開過的創作數")]
        NovelsOpened,

        /// <summary>讀過的文章數</summary>
        [Display(Name = "讀過的文章數")]
        ArticlesRead,

        /// <summary>讀到結尾的章節數</summary>
        [Display(Name = "讀到結尾的章節數")]
        EpisodesReadToEnd,

        /// <summary>已完結且全部章節都讀到結尾的作品數</summary>
        [Display(Name = "讀完的完結作品數")]
        CompletedNovelsRead,

        /// <summary>讀過的作品分類數</summary>
        [Display(Name = "讀過的作品分類數")]
        CategoriesRead,

        /// <summary>在章節發布後短時間內讀到結尾的次數</summary>
        [Display(Name = "章節發布後不久就讀完的次數")]
        EpisodeReadSoonAfterPublish,

        /// <summary>在台灣時間凌晨讀到結尾的次數</summary>
        [Display(Name = "凌晨讀完章節的次數")]
        EpisodeReadLateNight,

        /// <summary>投票次數</summary>
        [Display(Name = "投票次數")]
        VotesCast,

        /// <summary>用 In 幣投票的累計金額</summary>
        [Display(Name = "投票花費的 In 幣")]
        CoinsSpentOnVotes,

        /// <summary>累計使用的 In 幣（投票與贊助，虛擬＋實體），即 <c>Profile.UsedCoins</c></summary>
        [Display(Name = "累計使用的 In 幣")]
        CoinsSpent,

        /// <summary>留言數</summary>
        [Display(Name = "留言數")]
        CommentsPosted,

        /// <summary>給別人的讚數</summary>
        [Display(Name = "給別人的讚數")]
        AgreesGiven,

        /// <summary>自己的留言與回覆被別人讚的數量</summary>
        [Display(Name = "收到的讚數")]
        AgreesReceived,

        /// <summary>單則留言或回覆得到別人讚的最多數量</summary>
        [Display(Name = "單則留言最多的讚數")]
        MaxAgreesOnComment,

        /// <summary>成為章節第一則留言的次數</summary>
        [Display(Name = "章節第一則留言的次數")]
        FirstCommentOnEpisode,

        /// <summary>追蹤的作者數</summary>
        [Display(Name = "追蹤的作者數")]
        CreatorsFollowed,

        /// <summary>書櫃裡的作品數</summary>
        [Display(Name = "書櫃裡的作品數")]
        NovelsFollowed,

        /// <summary>擲骰次數</summary>
        [Display(Name = "擲骰次數")]
        DiceRolled,

        /// <summary>擲 20 面骰得到 20 的次數</summary>
        [Display(Name = "20 面骰擲出 20 的次數")]
        DiceCritical,

        /// <summary>擲 20 面骰得到 1 的次數</summary>
        [Display(Name = "20 面骰擲出 1 的次數")]
        DiceFumble,

        /// <summary>發表的創作數</summary>
        [Display(Name = "發表的創作數")]
        NovelsPublished,

        /// <summary>已發布的章節數</summary>
        [Display(Name = "發表的章節數")]
        EpisodesPublished,

        /// <summary>發表的一般文章數</summary>
        [Display(Name = "發表的文章數")]
        ArticlesPublished,

        /// <summary>已發布章節的累計字數</summary>
        [Display(Name = "發表的字數")]
        WordsPublished,

        /// <summary>完結的作品數</summary>
        [Display(Name = "完結的作品數")]
        NovelsCompleted,

        /// <summary>建立的系列數</summary>
        [Display(Name = "建立的系列數")]
        SeriesCreated,

        /// <summary>排程發布的章節數</summary>
        [Display(Name = "排程發布的章節數")]
        EpisodesScheduled,

        /// <summary>用過標籤的作品與文章數</summary>
        [Display(Name = "用過標籤的作品數")]
        TagsUsed,

        /// <summary>舉辦的投票數</summary>
        [Display(Name = "舉辦的投票數")]
        VotingsHosted,

        /// <summary>連續每週都有發表章節的最長週數</summary>
        [Display(Name = "連續每週發表的週數")]
        WeeklyPublishStreak,

        /// <summary>在台灣時間凌晨發表章節的次數</summary>
        [Display(Name = "凌晨發表章節的次數")]
        EpisodePublishedLateNight,

        /// <summary>讀到自己章節結尾的不同讀者數</summary>
        [Display(Name = "讀完自己章節的讀者數")]
        UniqueReaders,

        /// <summary>追隨者數</summary>
        [Display(Name = "追隨者數")]
        Followers,

        /// <summary>發表的意見數</summary>
        [Display(Name = "發表的意見數")]
        FeedbacksPosted,

        /// <summary>被採納的意見數</summary>
        [Display(Name = "被採納的意見數")]
        FeedbacksAccepted,

        /// <summary>贊助過的不同作者數</summary>
        [Display(Name = "贊助過的作者數")]
        CreatorsSponsored,

        /// <summary>曾經是每月贊助者為 1</summary>
        [Display(Name = "成為每月贊助者")]
        MonthlySponsor,

        /// <summary>收到的贊助筆數</summary>
        [Display(Name = "收到的贊助筆數")]
        SponsorshipsReceived,

        /// <summary>單一作品收到別人（不含作者自己）贊助與投票的 In 幣，取作者所有作品中最多的</summary>
        [Display(Name = "單一作品收到的 In 幣")]
        NovelCoinsReceived,

        /// <summary>
        /// 已發布章節數在 1 到 <c>AchievementMetricCalculator.ShortNovelMaxEpisodes</c> 之間的作品，
        /// 收到別人贊助與投票的 In 幣，取最多的。以現在的章節數判斷
        /// </summary>
        [Display(Name = "短篇作品收到的 In 幣")]
        ShortNovelCoinsReceived,

        /// <summary>註冊滿幾年</summary>
        [Display(Name = "註冊年數")]
        MembershipYears,

        /// <summary>已成為專業作家（Profile.Professional）為 1</summary>
        [Display(Name = "成為專業作家")]
        Professional,

        /// <summary>在 beta 期間登入為 1（只在登入或造訪首頁時評估）</summary>
        [Display(Name = "Beta 期間登入")]
        BetaLogin,

        /// <summary>在台灣時間農曆除夕發表章節或留言的次數</summary>
        [Display(Name = "除夕發表或留言的次數")]
        LunarNewYearEve,

        /// <summary>台灣時間今天是 4 月 1 日為 1（只在登入或造訪首頁時評估）</summary>
        [Display(Name = "4 月 1 日登入")]
        AprilFools,

        /// <summary>已取得的新手類成就數（不含以此指標解鎖的成就）</summary>
        [Display(Name = "取得的新手成就數")]
        StarterSet,
    }
}
