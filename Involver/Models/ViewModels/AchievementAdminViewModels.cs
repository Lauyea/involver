#nullable enable

using System.Text.Json.Serialization;

using DataAccess.Models.AchievementModel;

namespace Involver.Models.ViewModels;

/// <summary>
/// 成就的定義：後台表單與 JSON 匯入匯出共用。分類、等級、指標用列舉名稱字串，
/// 匯入時才能逐筆回報「不認得的值」，而不是整個檔案解析失敗
/// </summary>
public class AchievementDefinition
{
    /// <summary>
    /// 代碼（英數字，唯一，建立後不能修改）
    /// </summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// 名稱
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// 說明（對應資料表的 Content）
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// 分類（<see cref="AchievementCategory"/> 的名稱）
    /// </summary>
    public string Category { get; set; } = nameof(AchievementCategory.Special);

    /// <summary>
    /// 等級（<see cref="AchievementTier"/> 的名稱）
    /// </summary>
    public string Tier { get; set; } = nameof(AchievementTier.Bronze);

    /// <summary>
    /// 獎勵；null 時依等級發放
    /// </summary>
    public decimal? Reward { get; set; }

    /// <summary>
    /// Font Awesome 圖示名稱，例如 fa-feather
    /// </summary>
    public string? Icon { get; set; }

    /// <summary>
    /// 指標（<see cref="AchievementMetric"/> 的名稱）
    /// </summary>
    public string Metric { get; set; } = nameof(AchievementMetric.Manual);

    /// <summary>
    /// 門檻；管理員頒發的成就可以省略
    /// </summary>
    public int? Threshold { get; set; }

    /// <summary>
    /// 是否為隱藏成就
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>
    /// 是否發放
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 排序
    /// </summary>
    public int SortOrder { get; set; }

    /// <summary>
    /// 從資料庫的成就建立定義
    /// </summary>
    /// <param name="achievement">成就</param>
    /// <returns>定義</returns>
    public static AchievementDefinition From(Achievement achievement) => new()
    {
        Code = achievement.Code,
        Title = achievement.Title,
        Description = achievement.Content,
        Category = achievement.Category.ToString(),
        Tier = achievement.Tier.ToString(),
        Reward = achievement.Reward,
        Icon = achievement.Icon,
        Metric = achievement.Metric.ToString(),
        Threshold = achievement.Metric == AchievementMetric.Manual ? null : achievement.Threshold,
        IsHidden = achievement.IsHidden,
        IsActive = achievement.IsActive,
        SortOrder = achievement.SortOrder,
    };
}

/// <summary>
/// 驗證通過、已轉成列舉的成就定義
/// </summary>
/// <param name="Code">代碼</param>
/// <param name="Title">名稱</param>
/// <param name="Description">說明；空白時為 null</param>
/// <param name="Category">分類</param>
/// <param name="Tier">等級</param>
/// <param name="Reward">獎勵；null 時依等級</param>
/// <param name="Icon">圖示；空白時為 null</param>
/// <param name="Metric">指標</param>
/// <param name="Threshold">門檻；管理員頒發的成就為 0</param>
/// <param name="IsHidden">是否隱藏</param>
/// <param name="IsActive">是否發放</param>
/// <param name="SortOrder">排序</param>
public sealed record AchievementValues(
    string Code,
    string Title,
    string? Description,
    AchievementCategory Category,
    AchievementTier Tier,
    decimal? Reward,
    string? Icon,
    AchievementMetric Metric,
    int Threshold,
    bool IsHidden,
    bool IsActive,
    int SortOrder)
{
    /// <summary>
    /// 把定義寫進成就（代碼只在新增時寫入）
    /// </summary>
    /// <param name="achievement">要寫入的成就</param>
    public void ApplyTo(Achievement achievement)
    {
        achievement.Title = Title;
        achievement.Content = Description;
        achievement.Category = Category;
        achievement.Tier = Tier;
        achievement.Reward = Reward;
        achievement.Icon = Icon;
        achievement.Metric = Metric;
        achievement.Threshold = Threshold;
        achievement.IsHidden = IsHidden;
        achievement.IsActive = IsActive;
        achievement.SortOrder = SortOrder;
    }
}

/// <summary>
/// 成就 JSON 檔（匯出與匯入）
/// </summary>
public class AchievementFile
{
    /// <summary>
    /// 目前的格式版本
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// 格式版本
    /// </summary>
    [JsonPropertyName("version")]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>
    /// 成就
    /// </summary>
    [JsonPropertyName("achievements")]
    public List<AchievementDefinition> Achievements { get; set; } = [];
}

/// <summary>
/// 後台成就列表的狀態篩選
/// </summary>
public enum AchievementStatusFilter
{
    /// <summary>全部</summary>
    All,

    /// <summary>發放中</summary>
    Active,

    /// <summary>停發</summary>
    Inactive,
}

/// <summary>
/// 後台成就列表的一列
/// </summary>
/// <param name="Achievement">成就</param>
/// <param name="OwnerCount">擁有人數</param>
public sealed record AchievementAdminRow(Achievement Achievement, int OwnerCount);

/// <summary>
/// 擁有某個成就的使用者
/// </summary>
/// <param name="ProfileId">使用者 ID</param>
/// <param name="UserName">用戶名</param>
/// <param name="AchieveDate">取得時間</param>
/// <param name="RewardedCoins">實際發放的虛擬 In 幣</param>
public sealed record AchievementOwnerRow(string ProfileId, string? UserName, DateTime AchieveDate, decimal RewardedCoins);

/// <summary>
/// 匯入預覽中修改的成就
/// </summary>
/// <param name="Code">代碼</param>
/// <param name="Title">新的名稱</param>
/// <param name="Changes">變更的欄位，例如「門檻：10 → 20」</param>
public sealed record AchievementImportChange(string Code, string Title, IReadOnlyList<string> Changes);

/// <summary>
/// 匯入預覽中有錯誤的一筆
/// </summary>
/// <param name="Position">在檔案中的順序（從 1 開始）</param>
/// <param name="Code">代碼（可能是空的）</param>
/// <param name="Errors">錯誤訊息</param>
public sealed record AchievementImportError(int Position, string? Code, IReadOnlyList<string> Errors);

/// <summary>
/// 匯入預覽：確認前先列出會新增、修改的成就與錯誤
/// </summary>
public class AchievementImportPreview
{
    /// <summary>
    /// 整個檔案無法讀取時的錯誤；有值時其他欄位都是空的
    /// </summary>
    public string? FileError { get; init; }

    /// <summary>
    /// 會新增的成就
    /// </summary>
    public List<AchievementValues> Created { get; } = [];

    /// <summary>
    /// 會修改的成就
    /// </summary>
    public List<AchievementImportChange> Updated { get; } = [];

    /// <summary>
    /// 內容相同、不會變動的成就數
    /// </summary>
    public int UnchangedCount { get; set; }

    /// <summary>
    /// 有錯誤的成就
    /// </summary>
    public List<AchievementImportError> Errors { get; } = [];

    /// <summary>
    /// 資料庫裡有、檔案裡沒有的成就代碼（匯入時預設保持不變）
    /// </summary>
    public List<string> MissingCodes { get; } = [];

    /// <summary>
    /// 驗證通過、修改後的成就（確認匯入時寫入）
    /// </summary>
    public List<AchievementValues> Valid { get; } = [];

    /// <summary>
    /// 沒有任何錯誤，可以匯入
    /// </summary>
    public bool CanImport => FileError is null && Errors.Count == 0 && Valid.Count > 0;
}

/// <summary>
/// 匯入結果
/// </summary>
/// <param name="Created">新增數</param>
/// <param name="Updated">修改數</param>
/// <param name="Deleted">刪除的舊成就數（只刪沒有人擁有的）</param>
/// <param name="Deactivated">檔案裡沒有、但有人擁有而改為停發的舊成就數</param>
public sealed record AchievementImportResult(int Created, int Updated, int Deleted, int Deactivated);

/// <summary>
/// 分批處理全體使用者的進度：每次處理一批，下一批從 <see cref="NextCursor"/> 之後開始
/// </summary>
public sealed record AchievementBatchProgress
{
    /// <summary>
    /// 已處理的使用者數
    /// </summary>
    public int Profiles { get; init; }

    /// <summary>
    /// 有解鎖成就的使用者數
    /// </summary>
    public int ProfilesWithUnlocks { get; init; }

    /// <summary>
    /// 解鎖的成就數
    /// </summary>
    public int Unlocks { get; init; }

    /// <summary>
    /// 發放的虛擬 In 幣
    /// </summary>
    public decimal Coins { get; init; }

    /// <summary>
    /// 下一批從這個使用者 ID 之後開始；null 代表已經處理完
    /// </summary>
    public string? NextCursor { get; init; }

    /// <summary>
    /// 是否處理完全部使用者
    /// </summary>
    public bool IsDone => NextCursor is null;

    /// <summary>
    /// 加上一批的結果
    /// </summary>
    /// <param name="batch">這一批的結果</param>
    /// <returns>累計的進度</returns>
    public AchievementBatchProgress Add(AchievementBatchProgress batch) => new()
    {
        Profiles = Profiles + batch.Profiles,
        ProfilesWithUnlocks = ProfilesWithUnlocks + batch.ProfilesWithUnlocks,
        Unlocks = Unlocks + batch.Unlocks,
        Coins = Coins + batch.Coins,
        NextCursor = batch.NextCursor,
    };
}

/// <summary>
/// 改版重置前的預覽：每個成就有幾筆改版前的取得紀錄會被清除
/// </summary>
/// <param name="AchievementId">成就 ID</param>
/// <param name="Code">代碼</param>
/// <param name="Title">名稱</param>
/// <param name="Count">會清除的取得紀錄數</param>
public sealed record AchievementResetRow(int AchievementId, string Code, string Title, int Count);

/// <summary>
/// 分批處理的進度畫面：顯示累計結果，還沒處理完時自動送出下一批
/// </summary>
/// <param name="Handler">處理下一批的 page handler</param>
/// <param name="Progress">累計的進度</param>
/// <param name="WithReward">是否發放虛擬 In 幣</param>
/// <param name="Notify">是否通知使用者</param>
/// <param name="IsPreview">是否為試算（不寫入）</param>
/// <param name="AchievementId">只處理這個成就時的成就 ID（送出下一批時帶在網址上）</param>
public sealed record AchievementBatchView(string Handler, AchievementBatchProgress Progress, bool WithReward, bool Notify, bool IsPreview, int? AchievementId = null);
