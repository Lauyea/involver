#nullable enable

using System.ComponentModel.DataAnnotations;

using DataAccess.Common;

namespace Involver.Models.ViewModels.Api
{
    /// <summary>
    /// 開放安價或修改截止時間的請求內容（Issue #403）
    /// </summary>
    public class OpenAnkaDto
    {
        /// <summary>
        /// 截止時間（伺服器時間，和投票期限相同），要晚於現在
        /// </summary>
        [Required]
        public DateTime? Deadline { get; set; }
    }

    /// <summary>
    /// 作者過濾並抽選安價的請求內容（Issue #403）
    /// </summary>
    public class DrawAnkaDto
    {
        /// <summary>
        /// 每則安價的過濾結果，少了任何一則都不抽選
        /// </summary>
        public List<AnkaReviewDto> Reviews { get; set; } = [];
    }

    /// <summary>
    /// 一則安價的過濾結果
    /// </summary>
    public class AnkaReviewDto
    {
        /// <summary>
        /// 安價的回覆 ID
        /// </summary>
        public int MessageId { get; set; }

        /// <summary>
        /// 是否採用
        /// </summary>
        public bool Adopted { get; set; }

        /// <summary>
        /// 採用時的備註，或沒有採用的理由，抽選後公開；可以不填
        /// </summary>
        [StringLength(Parameters.AnkaReviewNoteLength)]
        public string? Note { get; set; }
    }

    /// <summary>
    /// 留言上顯示的安價狀態（Issue #403）。抽選之前只公開則數，抽選後才公開名單與擲骰結果
    /// </summary>
    public class AnkaSummaryDto
    {
        /// <summary>
        /// 截止時間，顯示用（yyyy/MM/dd HH:mm）
        /// </summary>
        public string Deadline { get; set; } = string.Empty;

        /// <summary>
        /// 截止時間，給 datetime-local 輸入框用（yyyy-MM-ddTHH:mm）
        /// </summary>
        public string DeadlineInput { get; set; } = string.Empty;

        /// <summary>
        /// 距離截止還有幾毫秒，倒數用；已經截止時為 0。
        /// 給剩餘時間而不是截止時間，倒數才不會受瀏覽器的時區與時鐘影響（Issue #420）
        /// </summary>
        public long RemainingMilliseconds { get; set; }

        /// <summary>
        /// 是否還在開放期間
        /// </summary>
        public bool IsOpen { get; set; }

        /// <summary>
        /// 目前的安價則數
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 目前的使用者在這則留言底下已經提過安價
        /// </summary>
        public bool HasCurrentUserAnka { get; set; }

        /// <summary>
        /// 目前的使用者提出的安價的回覆 ID，抽選後從留言視窗跳過去用；沒有提過時為 null
        /// </summary>
        public int? CurrentUserAnkaId { get; set; }

        /// <summary>
        /// 目前的使用者是開放安價的作者，可以修改截止時間與抽選
        /// </summary>
        public bool CanManage { get; set; }

        /// <summary>
        /// 是否已經抽選
        /// </summary>
        public bool IsDrawn { get; set; }

        /// <summary>
        /// 抽選時間，顯示用；還沒抽選時為 null
        /// </summary>
        public string? DrawnAt { get; set; }

        /// <summary>
        /// 擲骰的面數，也就是採用的則數；還沒抽選時為 0
        /// </summary>
        public int Sides { get; set; }

        /// <summary>
        /// 擲出的點數，也就是抽中的編號；還沒抽選時為 0
        /// </summary>
        public int DrawnNumber { get; set; }

        /// <summary>
        /// 採用的安價，依編號排列；還沒抽選時是空的
        /// </summary>
        public List<AnkaEntryDto> Entries { get; set; } = [];

        /// <summary>
        /// 沒有採用的則數；還沒抽選時為 0
        /// </summary>
        public int RejectedCount { get; set; }
    }

    /// <summary>
    /// 抽選名單上的一則安價
    /// </summary>
    public class AnkaEntryDto
    {
        /// <summary>
        /// 編號，從 1 開始，依送出順序
        /// </summary>
        public int Number { get; set; }

        /// <summary>
        /// 安價的回覆 ID
        /// </summary>
        public int MessageId { get; set; }

        /// <summary>
        /// 提出安價的讀者名稱；帳號刪除時為 null
        /// </summary>
        public string? UserName { get; set; }

        /// <summary>
        /// 安價內容（純文字）；抽選後才被封鎖的安價為 null
        /// </summary>
        public string? Content { get; set; }

        /// <summary>
        /// 作者採用時寫的備註；沒有填時為 null
        /// </summary>
        public string? Note { get; set; }

        /// <summary>
        /// 抽選後才被封鎖，內容不顯示
        /// </summary>
        public bool IsBlocked { get; set; }

        /// <summary>
        /// 是否被抽中
        /// </summary>
        public bool IsDrawn { get; set; }
    }

    /// <summary>
    /// 章節頁的安價與投票列表（Issue #420、#426），以及作者最新評論的位置（Issue #425）
    /// </summary>
    public class EpisodeAnkaListDto
    {
        /// <summary>
        /// 這一章開放過安價的留言，依留言順序排列
        /// </summary>
        public List<EpisodeAnkaDto> Ankas { get; set; } = [];

        /// <summary>
        /// 這一章的投票，章節投票與評論投票都包含，依建立順序排列
        /// </summary>
        public List<VotingSummaryDto> Votings { get; set; } = [];

        /// <summary>
        /// 作者在這一章最新的評論 ID：回合制的最後一個結果不一定開放安價，不會出現在列表裡。沒有評論時為 null
        /// </summary>
        public int? LatestAuthorCommentId { get; set; }
    }

    /// <summary>
    /// 章節頁安價列表的一列（Issue #420）：一章可以有好幾個安價，留言會分頁，讀者從列表找得到全部
    /// </summary>
    public class EpisodeAnkaDto
    {
        /// <summary>
        /// 開放安價的留言 ID，列表用它連到留言
        /// </summary>
        public int CommentId { get; set; }

        /// <summary>
        /// 留言開頭的幾個字（純文字）；留言只有圖片時是空字串
        /// </summary>
        public string Preview { get; set; } = string.Empty;

        /// <summary>
        /// 是否還在開放期間
        /// </summary>
        public bool IsOpen { get; set; }

        /// <summary>
        /// 是否已經抽選
        /// </summary>
        public bool IsDrawn { get; set; }

        /// <summary>
        /// 距離截止還有幾毫秒，倒數用；已經截止時為 0
        /// </summary>
        public long RemainingMilliseconds { get; set; }

        /// <summary>
        /// 目前的安價則數
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 目前的使用者提過安價了沒有；未登入或是作者自己時為 null，不顯示
        /// </summary>
        public bool? HasCurrentUserAnka { get; set; }
    }
}
