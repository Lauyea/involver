using DataAccess.Common;
using DataAccess.Models;
using DataAccess.Models.Recommendation;

namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// /Novels、/Articles 列表的一部作品（_WorkListItemPartial）。
/// 同一份標記依外層 .work-list 的 data-view 顯示成列表列或卡片
/// </summary>
public class WorkListItemViewModel
{
    /// <summary>
    /// 作品類型（小說或文章）
    /// </summary>
    public RecommendationContentType ContentType { get; init; }

    /// <summary>
    /// 作品 ID
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// 標題
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// 封面網址；沒有封面時為 null，改用固定的預設圖
    /// </summary>
    public string ImageUrl { get; init; }

    /// <summary>
    /// 作者 ProfileID
    /// </summary>
    public required string AuthorId { get; init; }

    /// <summary>
    /// 作者名稱
    /// </summary>
    public required string AuthorName { get; init; }

    /// <summary>
    /// 作品的標籤（含分類）
    /// </summary>
    public IEnumerable<Tag> Tags { get; init; } = [];

    /// <summary>
    /// 最後更新時間
    /// </summary>
    public DateTime UpdateTime { get; init; }

    /// <summary>
    /// 總觀看數
    /// </summary>
    public int Views { get; init; }

    /// <summary>
    /// 總 In 幣；不顯示 In 幣時為 null
    /// </summary>
    public decimal? TotalCoins { get; init; }

    /// <summary>
    /// 本月 In 幣；不顯示 In 幣時為 null
    /// </summary>
    public decimal? MonthlyCoins { get; init; }

    /// <summary>
    /// 評論數；不顯示時為 null
    /// </summary>
    public int? CommentCount { get; init; }

    /// <summary>
    /// 純文字預覽；沒有時為 null
    /// </summary>
    public string Preview { get; init; }

    /// <summary>
    /// 續作串的位置，例如「第 2 部」；不在續作串裡時為 null
    /// </summary>
    public string SequelLabel { get; init; }

    /// <summary>
    /// 是否已完結（只有小說）
    /// </summary>
    public bool Ended { get; init; }

    /// <summary>
    /// 是否被封鎖（只有作者與管理者看得到被封鎖的作品）
    /// </summary>
    public bool Blocked { get; init; }

    /// <summary>
    /// 是不是私人房間（只有小說；只會列給作者與成員）
    /// </summary>
    public bool IsPrivate { get; init; }

    /// <summary>
    /// 是否為小說
    /// </summary>
    public bool IsNovel => ContentType == RecommendationContentType.Novel;

    /// <summary>
    /// 詳細頁
    /// </summary>
    public string DetailsPage => IsNovel ? "/Novels/Details" : "/Articles/Details";

    /// <summary>
    /// 標籤徽章的作品類型
    /// </summary>
    public TagTarget TagTarget => IsNovel ? TagTarget.Novel : TagTarget.Article;

    /// <summary>
    /// 觀看趨勢圖與迷你趨勢圖的資料種類（view-sparklines.js、view-record-modal.js）
    /// </summary>
    public string ChartType => IsNovel ? "novel" : "article";

    /// <summary>
    /// 實際顯示的封面（Imgur 換成縮圖）：沒有封面時用和首頁作品卡片相同的固定預設圖
    /// </summary>
    public string CoverUrl => Helpers.ImagePlaceholder.CoverOrDefault(Helpers.ImageThumbnail.Imgur(ImageUrl), IsNovel, Id);

    /// <summary>
    /// 封面載入失敗時換上的預設圖（site.js 依 data-fallback-src 替換）
    /// </summary>
    public string FallbackCoverUrl => Helpers.ImagePlaceholder.Cover(IsNovel, Id);
}
