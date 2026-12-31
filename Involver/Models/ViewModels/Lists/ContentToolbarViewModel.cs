namespace Involver.Models.ViewModels.Lists;

/// <summary>
/// 內容頁標題下方的圖示按鈕列（_ContentToolbarPartial）：前往評論、複製分享連結，以及「更多」選單
/// </summary>
public class ContentToolbarViewModel
{
    /// <summary>
    /// 評論區的錨點，例如 "#CommentHead"；null 時不顯示評論按鈕
    /// </summary>
    public string CommentAnchor { get; init; } = "#CommentHead";

    /// <summary>
    /// 評論數；null 時只顯示圖示
    /// </summary>
    public int? CommentCount { get; init; }

    /// <summary>
    /// 成員數；null 時不顯示成員按鈕（Issue #396）
    /// </summary>
    public int? MemberCount { get; init; }

    /// <summary>
    /// 成員按鈕打開的對話框 id；有 <see cref="MemberCount"/> 時才會用到
    /// </summary>
    public string MemberDialogId { get; init; }

    /// <summary>
    /// 分享連結的內容類型（site.js 的 copyShareLinkAndTrackAsync 用來記錄分享），例如 "Article"；null 時不顯示分享按鈕
    /// </summary>
    public string ShareType { get; init; }

    /// <summary>
    /// 分享的內容 ID
    /// </summary>
    public int ShareId { get; init; }

    /// <summary>
    /// 要複製的網址（站內相對路徑，例如 "/Articles/Details?id=1"）
    /// </summary>
    public string ShareUrl { get; init; }

    /// <summary>
    /// 「更多」選單的項目；沒有項目時不顯示選單
    /// </summary>
    public List<ContentMenuItem> MenuItems { get; init; } = [];
}

/// <summary>
/// 「更多」選單的一個項目：連結（<see cref="Url"/>）、送出 POST 表單（<see cref="PostUrl"/>）或由頁面 JS 處理的按鈕（<see cref="ButtonId"/>）
/// </summary>
public class ContentMenuItem
{
    /// <summary>
    /// 顯示文字
    /// </summary>
    public required string Label { get; init; }

    /// <summary>
    /// Font Awesome 圖示 class，例如 "fa-pen"
    /// </summary>
    public required string Icon { get; init; }

    /// <summary>
    /// 連結網址（GET）；和 <see cref="PostUrl"/> 擇一
    /// </summary>
    public string Url { get; init; }

    /// <summary>
    /// 表單送出的網址（POST，含 handler）；和 <see cref="Url"/> 擇一
    /// </summary>
    public string PostUrl { get; init; }

    /// <summary>
    /// 按鈕的 id：有值時渲染成 type="button" 的按鈕，點擊由頁面自己的 JS 處理（例如複製 Markdown）
    /// </summary>
    public string ButtonId { get; init; }

    /// <summary>
    /// POST 表單的欄位
    /// </summary>
    public IReadOnlyDictionary<string, string> PostFields { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// 是否為破壞性動作（刪除、封鎖），用 error 色顯示並和上方項目分隔
    /// </summary>
    public bool Danger { get; init; }

    /// <summary>
    /// 「編輯」項目
    /// </summary>
    /// <param name="url">編輯頁網址</param>
    /// <returns>選單項目</returns>
    public static ContentMenuItem Edit(string url) => new() { Label = "編輯", Icon = "fa-pen", Url = url };

    /// <summary>
    /// 「刪除」項目（連到刪除確認頁）
    /// </summary>
    /// <param name="url">刪除確認頁網址</param>
    /// <returns>選單項目</returns>
    public static ContentMenuItem Delete(string url) => new() { Label = "刪除", Icon = "fa-trash-can", Url = url, Danger = true };

    /// <summary>
    /// 「封鎖」或「解除封鎖」項目：送出詳細頁的 OnPostAsync(id, block)
    /// </summary>
    /// <param name="postUrl">詳細頁網址</param>
    /// <param name="id">內容 ID</param>
    /// <param name="blocked">目前是否已封鎖</param>
    /// <returns>選單項目</returns>
    public static ContentMenuItem Block(string postUrl, int id, bool blocked) => new()
    {
        Label = blocked ? "解除封鎖" : "封鎖",
        Icon = blocked ? "fa-lock-open" : "fa-ban",
        PostUrl = postUrl,
        PostFields = new Dictionary<string, string>
        {
            ["id"] = id.ToString(),
            ["block"] = blocked ? "false" : "true",
        },
        Danger = !blocked,
    };
}
