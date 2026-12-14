using DataAccess.Common;

namespace Involver.Services;

/// <summary>
/// 創作者中心「作品定位」表單送出的值（Issue #340）
/// </summary>
public sealed class SeriesPlacementInput
{
    /// <summary>
    /// 定位：主線、正典支線、IF／番外
    /// </summary>
    public NovelSeriesRole Role { get; set; }

    /// <summary>
    /// 完結前的支線狀態（招募中或進行中）；定位是主線時忽略。完結由小說的「完結」決定
    /// </summary>
    public SideStoryStatus Status { get; set; }

    /// <summary>
    /// 掛在主線的哪一章之後（選填）；定位是主線時忽略
    /// </summary>
    public int? AnchorEpisodeId { get; set; }

    /// <summary>
    /// 時間點的文字說明（選填）；定位是主線時忽略
    /// </summary>
    public string AnchorNote { get; set; }
}

/// <summary>
/// 主線章節下拉選單的一個選項
/// </summary>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="Number">第幾章（只算未刪除的章節，包含作者排定中的章節）</param>
/// <param name="Title">章節標題</param>
/// <param name="IsScheduled">排定中、讀者還看不到</param>
public sealed record MainLineEpisodeOption(int EpisodeId, int Number, string Title, bool IsScheduled = false);

/// <summary>
/// 一部主線小說與它的章節（下拉選單的 optgroup）
/// </summary>
/// <param name="NovelId">小說 ID</param>
/// <param name="Title">小說標題</param>
/// <param name="Episodes">章節，依順序</param>
public sealed record MainLineNovelEpisodes(int NovelId, string Title, IReadOnlyList<MainLineEpisodeOption> Episodes);

/// <summary>
/// 創作者中心「作品定位」頁的資料
/// </summary>
public sealed class SeriesPlacementForm
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    public int SeriesId { get; init; }

    /// <summary>
    /// 系列名稱
    /// </summary>
    public string SeriesTitle { get; init; }

    /// <summary>
    /// 小說 ID
    /// </summary>
    public int NovelId { get; init; }

    /// <summary>
    /// 小說標題
    /// </summary>
    public string NovelTitle { get; init; }

    /// <summary>
    /// 小說已完結（編輯作品勾選了「完結」）；支線狀態因此顯示已完結
    /// </summary>
    public bool IsEnded { get; init; }

    /// <summary>
    /// 目前存檔的值
    /// </summary>
    public SeriesPlacementInput Current { get; init; } = new();

    /// <summary>
    /// 同系列的主線小說（不含這部小說）與它們的章節，給支線選掛載的章節
    /// </summary>
    public IReadOnlyList<MainLineNovelEpisodes> MainLines { get; init; } = [];

    /// <summary>
    /// 目前存檔的掛載章節不在 <see cref="MainLines"/> 裡時（例如那部小說改成支線）的說明，
    /// 例如「《第一部》的〈王都陷落〉」；選單保留這個選項，存檔時不會被清掉。其他情況為 null
    /// </summary>
    public string KeptAnchorLabel { get; init; }
}

/// <summary>
/// 主線章節末尾「這段時間發生的支線」的一條支線
/// </summary>
/// <param name="NovelId">支線小說 ID</param>
/// <param name="Title">支線標題</param>
/// <param name="Role">定位</param>
/// <param name="Status">狀態</param>
/// <param name="AnchorNote">時間點的文字說明</param>
public sealed record SideStoryLink(int NovelId, string Title, NovelSeriesRole Role, SideStoryStatus Status, string AnchorNote);

/// <summary>
/// 支線掛載的主線章節
/// </summary>
/// <param name="EpisodeId">章節 ID</param>
/// <param name="Number">第幾章（以讀者看得到的章節計算）</param>
/// <param name="EpisodeTitle">章節標題</param>
/// <param name="NovelId">主線小說 ID</param>
/// <param name="NovelTitle">主線小說標題</param>
public sealed record AnchorEpisodeLink(int EpisodeId, int Number, string EpisodeTitle, int NovelId, string NovelTitle);

/// <summary>
/// 支線頁的劇透提醒（<c>_SideStoryNoticePartial</c>）
/// </summary>
public sealed class SideStoryNotice
{
    /// <summary>
    /// 定位（一定是支線）
    /// </summary>
    public NovelSeriesRole Role { get; init; }

    /// <summary>
    /// 狀態
    /// </summary>
    public SideStoryStatus Status { get; init; }

    /// <summary>
    /// 建議先讀到的主線章節；沒有指定、或那一章讀者看不到時為 null
    /// </summary>
    public AnchorEpisodeLink Anchor { get; init; }

    /// <summary>
    /// 時間點的文字說明
    /// </summary>
    public string AnchorNote { get; init; }
}

/// <summary>
/// 定位操作的結果
/// </summary>
/// <param name="ErrorMessage">錯誤訊息；成功時為 null</param>
public sealed record SeriesPlacementResult(string ErrorMessage)
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => ErrorMessage == null;
}

/// <summary>
/// 定位與支線狀態的標籤（<c>_SeriesRoleFlagsPartial</c>）
/// </summary>
/// <param name="Role">定位</param>
/// <param name="Status">支線狀態；主線不顯示</param>
/// <param name="HideCompleted">已完結時不顯示狀態：作品頁標題已經有「完結」標籤，系列列不再重複</param>
public sealed record SeriesRoleFlags(NovelSeriesRole Role, SideStoryStatus Status, bool HideCompleted = false);

/// <summary>
/// 系列頁的一組作品清單（<c>_SeriesWorkListPartial</c>）
/// </summary>
/// <param name="Works">作品</param>
/// <param name="Unit">量詞：小說「部」、文章「篇」</param>
/// <param name="ShowRoles">是否顯示定位與支線狀態</param>
public sealed record SeriesWorkListViewModel(IReadOnlyList<SeriesWorkItem> Works, string Unit, bool ShowRoles);
