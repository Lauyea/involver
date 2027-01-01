namespace DataAccess.Common
{
    public static class Parameters
    {
        public const int EpisodePageSize = 10;

        public const int CommetPageSize = 10;

        public const int PageSize = 10;

        /// <summary>
        /// 評論底下的回覆，一次載入的則數
        /// </summary>
        public const int MessagePageSize = 20;

        /// <summary>
        /// 作者過濾安價時，一次載入的回覆則數：要全部載入才能抽選，分少一點次
        /// </summary>
        public const int AnkaReviewPageSize = 100;

        /// <summary>
        /// 列表頁（/Novels、/Articles、/Announcements、/Feedbacks）一頁的數量。
        /// 12 可以被 2、3、4 整除：卡片版面不論幾欄最後一列都是滿的，列表版面也不會太長
        /// </summary>
        public const int ArticlePageSize = 12;

        /// <summary>
        /// 投票選項最多幾個字：放得下「選了會怎樣」，所以比標題長（Issue #420）
        /// </summary>
        public const int VotingOptionContentLength = 60;

        /// <summary>
        /// 每部小說最多的標籤數
        /// </summary>
        public const int NovelTagSize = 8;

        /// <summary>
        /// 每篇文章最多的標籤數
        /// </summary>
        public const int ArticleTagSize = 5;

        /// <summary>
        /// 每部作品最多的分類數（分類標籤另外計算，不佔 <see cref="NovelTagSize"/>、<see cref="ArticleTagSize"/>）
        /// </summary>
        public const int CategoryMaxPerWork = 3;

        /// <summary>
        /// 標籤名稱（作者輸入的寫法）最多的字數
        /// </summary>
        public const int TagNameMaxLength = 15;

        /// <summary>
        /// 標籤統一格式後的名稱最多的字數。
        /// NFKC 可能把一個字展開成多個字（例如「㍻」→「平成」），所以比 <see cref="TagNameMaxLength"/> 長。
        /// </summary>
        public const int TagNormalizedNameMaxLength = 64;

        /// <summary>
        /// 待審標籤被幾位不同作者使用後自動轉正
        /// </summary>
        public const int TagAutoApproveAuthorCount = 3;

        /// <summary>
        /// 一般作者每天最多可以新增（申請）的標籤數
        /// </summary>
        public const int TagDailyCreateLimit = 5;

        public const int ProfileIntroLength = 256;

        /// <summary>
        /// 系列說明最多的字數
        /// </summary>
        public const int SeriesDescriptionLength = 1000;

        /// <summary>
        /// 支線掛到主線的文字說明最多的字數（Issue #340）
        /// </summary>
        public const int AnchorNoteLength = 200;

        /// <summary>
        /// 核心讀者候選的門檻：在系列裡投過的票數（Issue #340）。四個門檻達到任一個就列入候選
        /// </summary>
        public const int CoreReaderMinVotes = 3;

        /// <summary>
        /// 核心讀者候選的門檻：在系列的小說、章節與文章留過的評論數（Issue #340）
        /// </summary>
        public const int CoreReaderMinComments = 5;

        /// <summary>
        /// 核心讀者候選的門檻：追蹤系列裡任一部小說的天數（Issue #340）
        /// </summary>
        public const int CoreReaderMinFollowDays = 30;

        /// <summary>
        /// 核心讀者候選的門檻：對系列作品 Involve 的 In 幣總額（Issue #340）
        /// </summary>
        public const int CoreReaderMinInvolving = 100;

        /// <summary>
        /// 角色募集的「需要什麼角色」「世界的限制」最多的字數（Issue #340）
        /// </summary>
        public const int RecruitmentTextLength = 2000;

        /// <summary>
        /// 投稿角色名稱最多的字數（Issue #340）
        /// </summary>
        public const int CharacterNameLength = 50;

        /// <summary>
        /// 一部作品最多幾位成員，不含作者（Issue #396）
        /// </summary>
        public const int MaxNovelMembers = 20;

        /// <summary>
        /// 每個人同時最多幾個進行中的私人房間（只有成員能看、沒有完結也沒有刪除的作品，Issue #396）
        /// </summary>
        public const int MaxActivePrivateNovels = 3;

        /// <summary>
        /// 邀請連結代碼的長度：16 個位元組的隨機值，以十六進位表示（Issue #396）
        /// </summary>
        public const int InviteTokenLength = 32;

        /// <summary>
        /// 作者採用或退回投稿時的留言最多的字數（Issue #340）
        /// </summary>
        public const int ReviewNoteLength = 500;

        /// <summary>
        /// 清單說明最多的字數（Issue #286）
        /// </summary>
        public const int ContentListDescriptionLength = 1000;

        /// <summary>
        /// 刪除的清單在幾天內可以復原；超過後清單裡的作品會在下次刪除清單時一併清除
        /// </summary>
        public const int ContentListRestoreDays = 30;

        /// <summary>
        /// 每位會員最多有幾個自訂清單（公開與私人合計，不含稍後觀看與已刪除的）
        /// </summary>
        public const int ContentListMaxPerMember = 100;

        /// <summary>
        /// 每位會員的自訂清單加上還能復原的已刪除清單，最多幾個。只刪除再新增也會累積，所以另外限制；
        /// 是 <see cref="ContentListMaxPerMember"/> 的兩倍，清單全滿的人也能在復原期限內全部換過一輪
        /// </summary>
        public const int ContentListMaxWithDeleted = ContentListMaxPerMember * 2;

        public const int ArticleLength = 65536;

        /// <summary>
        /// 評論最多的字數：畫面上看得到的字，不含 HTML 標籤
        /// </summary>
        public const int CommentLength = 16384;

        /// <summary>
        /// 評論的 HTML 最多的字元數。標籤、樣式與跳脫字元也占長度，所以是 <see cref="CommentLength"/> 的 8 倍：
        /// 純文字跳脫後最多約 5 倍，格式最多的評論約 7.7 倍
        /// </summary>
        public const int CommentHtmlLength = CommentLength * 8;

        /// <summary>
        /// 評論底下的留言最多的字數，和資料庫欄位的長度相同
        /// </summary>
        public const int MessageLength = 1024;

        /// <summary>
        /// 作者過濾安價時寫的話（採用的備註或不採用的理由），最多幾個字（Issue #403、#420）
        /// </summary>
        public const int AnkaReviewNoteLength = 100;

        public const string Novels = "Novels";

        public const string Feedbacks = "Feedbacks";

        public const string Announcements = "Announcements";

        public const string Episodes = "Episodes";

        public const string Articles = "Articles";

        public const int SmallContentLength = 20;

        public const int ContentLength = 20;

        /// <summary>
        /// 通知內容摘要的最大長度（含結尾的「...」）
        /// </summary>
        public const int NotificationExcerptLength = 80;

        public const decimal BronzeBadgeAward = 10;

        public const decimal SilverBadgeAward = 30;

        public const decimal GoldBadgeAward = 100;

        /// <summary>
        /// 白金成就的預設獎勵（虛擬 In 幣）
        /// </summary>
        public const decimal PlatinumBadgeAward = 300;

        /// <summary>
        /// 成就圖示名稱的最大長度
        /// </summary>
        public const int AchievementIconLength = 64;

        /// <summary>
        /// 成就分類、等級、指標以名稱字串儲存時的最大長度
        /// </summary>
        public const int AchievementEnumLength = 32;

        /// <summary>
        /// 成就解鎖時發放的虛擬 In 幣：有個別設定就用個別設定，否則依等級
        /// </summary>
        /// <param name="tier">等級</param>
        /// <param name="reward">個別設定的獎勵</param>
        /// <returns>發放的虛擬 In 幣</returns>
        public static decimal GetAchievementAward(Models.AchievementModel.AchievementTier tier, decimal? reward = null) =>
            reward ?? tier switch
            {
                Models.AchievementModel.AchievementTier.Bronze => BronzeBadgeAward,
                Models.AchievementModel.AchievementTier.Silver => SilverBadgeAward,
                Models.AchievementModel.AchievementTier.Gold => GoldBadgeAward,
                _ => PlatinumBadgeAward,
            };

        public const int ViewRecordDays = -30;

        /// <summary>
        /// 觀看紀錄的工作階段識別碼長度：格式 D 的 GUID（含連字號）
        /// </summary>
        public const int ViewSessionIdLength = 36;

        public const int AchievementCodeLength = 32;

        public const int AchievementContentLength = 128;

        public const int ArticleTitleLength = 50;

        public const int ImageUrlLength = 1024;

        public const int NovelIntroLength = 512;

        public const int UserNameLength = 50;

        /// <summary>
        /// 登入、查詢帳號時，用戶名與 Email 最多的字數，等於 Identity 資料表的欄位長度。
        /// 新的用戶名另外受 <see cref="UserNameLength"/> 限制
        /// </summary>
        public const int AccountLookupMaxLength = 256;

        /// <summary>
        /// 設定新密碼時最多的字數
        /// </summary>
        public const int PasswordMaxLength = 100;

        /// <summary>
        /// 輸入現有密碼（登入、變更密碼、刪除帳號）時最多的字數。比 <see cref="PasswordMaxLength"/> 寬，不擋任何現有的密碼
        /// </summary>
        public const int CurrentPasswordMaxLength = 256;

        /// <summary>
        /// 列表頁搜尋字串最多的字數，超過的部分不搜尋。標題、用戶名（50）與標籤（64）都比這個短
        /// </summary>
        public const int SearchStringMaxLength = 100;

        public const int MissionAwardCoins = 5;

        /// <summary>
        /// 平等模式投票，作者得 80% 分潤（Issue #397）。
        /// 原則是單一付款人能集中的金額越大，平台抽得越多：平等投票每人有金額上限，洗錢風險最低，比例最高
        /// </summary>
        public const decimal EqualityShareRatio = 0.8m;

        /// <summary>
        /// 自由模式投票，作者得 70% 分潤（Issue #397）。金額沒有上限，一個人就能灌大筆金額
        /// </summary>
        public const decimal LibertyShareRatio = 0.7m;

        /// <summary>
        /// 每月贊助（作者、創作），作者得 70% 分潤（Issue #397）。定期收入最能留住作者，但不高於平等投票
        /// </summary>
        public const decimal MonthlyInvolveShareRatio = 0.7m;

        /// <summary>
        /// 直接贊助（作者、創作、文章），作者得 60% 分潤（Issue #397）。
        /// 金額沒有上限、也不需要作者開投票，最容易被拿來自己贊助自己，所以平台抽最多
        /// </summary>
        public const decimal DirectInvolveShareRatio = 0.6m;

        /// <summary>
        /// 提領條件：累積有多少位不同的付款人以實體 In 幣 Involve 或投票（Issue #397）
        /// </summary>
        public const int PayoutMinPayers = 100;

        /// <summary>
        /// 提領條件：可提領（入帳滿 <see cref="PayoutHoldDays"/> 天、還沒撥款）的收入至少多少 In（Issue #397）
        /// </summary>
        public const decimal PayoutMinAmount = 1000m;

        /// <summary>
        /// 提領條件：收入入帳滿幾天才算進可提領金額，等信用卡爭議款的期間過去（Issue #397）。
        /// 撥款以月結的月份為單位，所以一個月份要等到該月最後一天入帳的收入也滿這個天數才可以提領
        /// </summary>
        public const int PayoutHoldDays = 30;

        /// <summary>
        /// 最小的投票限量人數
        /// </summary>
        public const int VotingNumberLimitMin = 5;

        /// <summary>
        /// 最小的投票限值
        /// </summary>
        public const int VotingCoinLimitMin = 0;

        /// <summary>
        /// Feed 曝光與點擊紀錄保留天數（每日排程刪除更早的紀錄）
        /// </summary>
        public const int RecommendationImpressionRetentionDays = 90;

        /// <summary>
        /// 未驗證 Email 的帳號保留天數，超過就由每日排程刪除。
        /// Functions 的設定 <c>UnconfirmedUserRetentionDays</c> 可以覆寫。
        /// </summary>
        public const int UnconfirmedUserRetentionDays = 30;

        /// <summary>
        /// 每日排程單次最多刪除的未驗證帳號數。符合條件的帳號超過這個數量時整次不刪，只寫 Warning。
        /// </summary>
        public const int UnconfirmedUserPurgeMaxPerRun = 1000;

        /// <summary>
        /// 已處理（已確認或已忽略）的重要事件保留天數，依最後發生時間計算，每日排程刪除更早的事件
        /// </summary>
        public const int ImportantEventRetentionDays = 90;

        /// <summary>
        /// 小說試閱的有效期限最長幾天。不用登入就能建立，過期才會由每日排程刪除，期限太長會一直佔用資料庫
        /// </summary>
        public const int PreviewMaxDays = 90;

        /// <summary>
        /// 小說試閱過期或撤銷後保留的天數，每日排程刪除更早失效的試閱
        /// </summary>
        public const int PreviewRetentionDays = 7;

        /// <summary>
        /// 未處理的「站內連結」重要事件上限。每個路徑存一筆，路徑可以被偽造，到上限後不再新增新的路徑（既有的照樣累計次數）
        /// </summary>
        public const int ImportantEventBrokenLinkMaxOpen = 200;

        /// <summary>
        /// 未驗證比例檢查的期間（天）
        /// </summary>
        public const int UnconfirmedRatioWindowDays = 7;

        /// <summary>
        /// 未驗證比例超過這個值就寫 Warning
        /// </summary>
        public const double UnconfirmedRatioThreshold = 0.5;

        /// <summary>
        /// 期間內新帳號少於這個數量時不判斷比例，避免一兩個帳號就觸發警示
        /// </summary>
        public const int UnconfirmedRatioMinUsers = 5;
    }
}