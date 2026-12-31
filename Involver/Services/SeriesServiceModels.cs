using DataAccess.Common;
using DataAccess.Models;
using DataAccess.Models.Recommendation;

namespace Involver.Services;

/// <summary>
/// 文章與小說新增、編輯頁送出的系列與前作欄位（Issue #241）
/// </summary>
public sealed class SeriesFieldsInput
{
    /// <summary>
    /// 系列下拉選單選「新增系列」時的值
    /// </summary>
    public const int NewSeriesValue = -1;

    /// <summary>
    /// 選擇的系列；null 為不屬於任何系列，<see cref="NewSeriesValue"/> 為新增系列
    /// </summary>
    public int? SeriesId { get; set; }

    /// <summary>
    /// 新增系列的名稱
    /// </summary>
    public string NewSeriesTitle { get; set; }

    /// <summary>
    /// 前作；null 為不是續作
    /// </summary>
    public int? PrequelId { get; set; }
}

/// <summary>
/// 系列下拉選單的一個選項
/// </summary>
/// <param name="SeriesId">系列 ID</param>
/// <param name="Title">系列名稱</param>
public sealed record SeriesOption(int SeriesId, string Title);

/// <summary>
/// 前作下拉選單的一個選項
/// </summary>
/// <param name="Id">作品或文章 ID</param>
/// <param name="Title">標題</param>
/// <param name="SeriesId">前作的系列；編輯頁只列出和所選系列相同的前作</param>
public sealed record PrequelOption(int Id, string Title, int? SeriesId);

/// <summary>
/// 新增、編輯頁的系列與前作欄位（<c>_SeriesFieldsPartial</c>）
/// </summary>
public sealed class SeriesFieldsViewModel
{
    /// <summary>
    /// 作品類型，決定欄位的說明文字
    /// </summary>
    public RecommendationContentType Type { get; init; }

    /// <summary>
    /// 目前的值
    /// </summary>
    public SeriesFieldsInput Input { get; init; } = new();

    /// <summary>
    /// 作者的系列
    /// </summary>
    public IReadOnlyList<SeriesOption> Series { get; init; } = [];

    /// <summary>
    /// 可以當前作的作品：作者自己的同類型作品，還沒有續作，也不會形成迴圈
    /// </summary>
    public IReadOnlyList<PrequelOption> Prequels { get; init; } = [];

    /// <summary>
    /// 作品目前存檔的前作；換系列時仍保留在選單裡，避免編輯其他欄位時切斷續作串。新增作品時為 null
    /// </summary>
    public int? CurrentPrequelId { get; init; }
}

/// <summary>
/// 檢查系列與前作欄位的結果。成功時由呼叫端把值寫到作品上，和作品一起存檔
/// </summary>
public sealed class SeriesAssignmentResult
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => ErrorMessage == null;

    /// <summary>
    /// 錯誤訊息
    /// </summary>
    public string ErrorMessage { get; init; }

    /// <summary>
    /// 既有的系列；<see cref="NewSeries"/> 有值時為 null
    /// </summary>
    public int? SeriesId { get; init; }

    /// <summary>
    /// 新增的系列（已加入 DbContext、尚未存檔），設定到作品的導覽屬性
    /// </summary>
    public Series NewSeries { get; init; }

    /// <summary>
    /// 前作
    /// </summary>
    public int? PrequelId { get; init; }
}

/// <summary>
/// 連到一部作品的連結
/// </summary>
/// <param name="Type">作品類型</param>
/// <param name="Id">作品或文章 ID</param>
/// <param name="Title">標題</param>
public sealed record WorkLink(RecommendationContentType Type, int Id, string Title)
{
    /// <summary>
    /// 作品頁
    /// </summary>
    public string Page => Type == RecommendationContentType.Novel ? "/Novels/Details" : "/Articles/Details";
}

/// <summary>
/// 作品頁上的系列與續作資訊
/// </summary>
public sealed class WorkSeriesInfo
{
    /// <summary>
    /// 作品類型
    /// </summary>
    public RecommendationContentType Type { get; init; }

    /// <summary>
    /// 所屬的系列；沒有時為 null
    /// </summary>
    public SeriesOption Series { get; init; }

    /// <summary>
    /// 小說在系列裡的定位（Issue #340）；文章一律是主線。只有在系列裡才顯示
    /// </summary>
    public NovelSeriesRole Role { get; init; }

    /// <summary>
    /// 支線的狀態（Issue #340）；只有支線才顯示
    /// </summary>
    public SideStoryStatus Status { get; init; }

    /// <summary>
    /// 是否顯示定位：系列裡的小說
    /// </summary>
    public bool ShowsRole => Type == RecommendationContentType.Novel && Series != null;

    /// <summary>
    /// 續作串中的位置（從 1 開始）；不在續作串裡（或串裡只剩自己）時為 0
    /// </summary>
    public int Position { get; init; }

    /// <summary>
    /// 續作串的作品數（跳過已刪除與封鎖的作品）
    /// </summary>
    public int ChainLength { get; init; }

    /// <summary>
    /// 前作
    /// </summary>
    public WorkLink Prequel { get; init; }

    /// <summary>
    /// 續作
    /// </summary>
    public WorkLink Sequel { get; init; }

    /// <summary>
    /// 同系列的其他作品（不含同一串續作）
    /// </summary>
    public IReadOnlyList<WorkLink> OtherWorks { get; init; } = [];

    /// <summary>
    /// 是否有任何要顯示的資訊
    /// </summary>
    public bool HasAny => Series != null || Position > 0;

    /// <summary>
    /// 作品的量詞：小說「部」、文章「篇」
    /// </summary>
    public string Unit => Type == RecommendationContentType.Novel ? "部" : "篇";
}

/// <summary>
/// 作品結尾的前作／續作導覽與同系列的其他作品（<c>_SeriesFooterPartial</c>）
/// </summary>
/// <param name="Info">系列與續作資訊</param>
/// <param name="SequelOnly">只顯示續作（小說最後一章的結尾）</param>
public sealed record SeriesFooterViewModel(WorkSeriesInfo Info, bool SequelOnly = false);

/// <summary>
/// 系列頁、創作者中心系列編輯頁的一部作品
/// </summary>
public sealed class SeriesWorkItem
{
    /// <summary>
    /// 作品類型
    /// </summary>
    public RecommendationContentType Type { get; init; }

    /// <summary>
    /// 作品或文章 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 標題
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 發布時間
    /// </summary>
    public DateTime CreateTime { get; init; }

    /// <summary>
    /// 總觀看數
    /// </summary>
    public int TotalViews { get; init; }

    /// <summary>
    /// 續作串中的位置（從 1 開始）；不在續作串裡時為 0
    /// </summary>
    public int ChainPosition { get; init; }

    /// <summary>
    /// 是否被封鎖（只有作者在創作者中心會看到被封鎖的作品）
    /// </summary>
    public bool Blocked { get; init; }

    /// <summary>
    /// 是否為私人房間（Issue #396）；和被封鎖的作品一樣，只有作者在創作者中心看得到
    /// </summary>
    public bool IsPrivate { get; init; }

    /// <summary>
    /// 小說在系列裡的定位（Issue #340）；文章一律是主線，不顯示
    /// </summary>
    public NovelSeriesRole Role { get; init; }

    /// <summary>
    /// 支線的狀態（Issue #340）；只有支線才顯示
    /// </summary>
    public SideStoryStatus Status { get; init; }

    /// <summary>
    /// 作品頁
    /// </summary>
    public string Page => Type == RecommendationContentType.Novel ? "/Novels/Details" : "/Articles/Details";
}

/// <summary>
/// 系列頁的資料
/// </summary>
public sealed class SeriesPageData
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    public int SeriesId { get; init; }

    /// <summary>
    /// 系列名稱
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 說明
    /// </summary>
    public string Description { get; init; }

    /// <summary>
    /// 作者 ProfileID
    /// </summary>
    public string AuthorId { get; init; }

    /// <summary>
    /// 作者用戶名
    /// </summary>
    public string AuthorName { get; init; }

    /// <summary>
    /// 小說：依發布時間排序，同一串續作排在一起
    /// </summary>
    public IReadOnlyList<SeriesWorkItem> Novels { get; init; } = [];

    /// <summary>
    /// 文章：依發布時間排序，同一串續作排在一起
    /// </summary>
    public IReadOnlyList<SeriesWorkItem> Articles { get; init; } = [];

    /// <summary>
    /// 主線小說（Issue #340），順序同 <see cref="Novels"/>
    /// </summary>
    public IReadOnlyList<SeriesWorkItem> MainLineNovels => [.. Novels.Where(n => !n.Role.IsSideStory())];

    /// <summary>
    /// 支線小說（正典支線與 IF／番外，Issue #340），順序同 <see cref="Novels"/>
    /// </summary>
    public IReadOnlyList<SeriesWorkItem> SideStories => [.. Novels.Where(n => n.Role.IsSideStory())];
}

/// <summary>
/// 作者的一個系列（創作者中心、個人頁）
/// </summary>
public sealed class SeriesSummary
{
    /// <summary>
    /// 系列 ID
    /// </summary>
    public int SeriesId { get; init; }

    /// <summary>
    /// 系列名稱
    /// </summary>
    public string Title { get; init; }

    /// <summary>
    /// 說明
    /// </summary>
    public string Description { get; init; }

    /// <summary>
    /// 小說數（不含已刪除）
    /// </summary>
    public int NovelCount { get; init; }

    /// <summary>
    /// 文章數（不含已刪除）
    /// </summary>
    public int ArticleCount { get; init; }

    /// <summary>
    /// 總觀看數
    /// </summary>
    public int TotalViews { get; init; }

    /// <summary>
    /// 最後更新時間：系列本身或其中作品，取最晚的
    /// </summary>
    public DateTime UpdateTime { get; init; }
}

/// <summary>
/// 系列管理操作的結果
/// </summary>
/// <param name="ErrorMessage">錯誤訊息；成功時為 null</param>
/// <param name="SeriesId">系列 ID（新增成功時是新的系列）</param>
public sealed record SeriesCommandResult(string ErrorMessage, int SeriesId = 0)
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => ErrorMessage == null;
}
