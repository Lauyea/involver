using System.ComponentModel.DataAnnotations;

using DataAccess.Services;

namespace Involver.Models.ViewModels;

/// <summary>
/// Issue #270：新增／編輯章節時的發布方式。時間以台灣時間輸入，存進資料庫前轉成 UTC
/// </summary>
public class EpisodePublishForm
{
    /// <summary>
    /// 最遠可以排定到多久以後
    /// </summary>
    public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(365);

    /// <summary>
    /// 是否排定時間發布；false 代表立即發布
    /// </summary>
    public bool Schedule { get; set; }

    /// <summary>
    /// 排定的發布時間（台灣時間）
    /// </summary>
    [DataType(DataType.DateTime)]
    [Display(Name = "發布時間（台灣時間）")]
    public DateTime? ScheduledAt { get; set; }

    /// <summary>
    /// 依表單算出要存的發布時間
    /// </summary>
    /// <param name="nowUtc">現在時間（UTC）</param>
    /// <param name="publishAtUtc">排定的發布時間（UTC）；立即發布時是 null</param>
    /// <param name="error">表單有誤時的錯誤訊息</param>
    /// <returns>表單是否正確</returns>
    public bool TryGetPublishAt(DateTime nowUtc, out DateTime? publishAtUtc, out string error)
    {
        publishAtUtc = null;
        error = null;

        if (!Schedule)
        {
            return true;
        }

        if (ScheduledAt == null)
        {
            error = "請選擇發布時間。";
            return false;
        }

        // datetime-local 只到分鐘，去掉秒數
        var taiwanTime = ScheduledAt.Value;
        taiwanTime = taiwanTime.AddTicks(-(taiwanTime.Ticks % TimeSpan.TicksPerMinute));
        var utc = EpisodePublishing.TaiwanToUtc(taiwanTime);

        if (utc <= nowUtc)
        {
            error = "發布時間必須晚於現在。";
            return false;
        }

        if (utc > nowUtc + MaxAhead)
        {
            error = "發布時間最多只能排定到一年內。";
            return false;
        }

        publishAtUtc = utc;
        return true;
    }
}
