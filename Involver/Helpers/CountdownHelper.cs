using DataAccess.Common;

namespace Involver.Helpers;

/// <summary>
/// 截止時間的共用計算與文字：安價與投票都只把「還剩幾毫秒」傳給前端的 countdown.js，不受瀏覽器時區影響
/// </summary>
public static class CountdownHelper
{
    /// <summary>
    /// 距離截止還有幾毫秒。無條件進位：畫面倒數到 0 時，伺服器一定已經截止
    /// </summary>
    /// <param name="deadline">截止時間（伺服器時間）</param>
    /// <param name="now">現在時間（伺服器時間）</param>
    /// <returns>剩餘毫秒數；已經截止時為 0</returns>
    public static long GetRemainingMilliseconds(DateTime deadline, DateTime now) =>
        deadline > now ? (long)Math.Ceiling((deadline - now).TotalMilliseconds) : 0;

    /// <summary>
    /// 投票是不是已經截止。限時投票過了期限就算截止，不等排程把它標成結束；限量、限值的投票達到上限時會馬上標成結束
    /// </summary>
    /// <param name="end">投票是否已經標成結束</param>
    /// <param name="limit">投票的限制</param>
    /// <param name="deadLine">期限（伺服器時間）</param>
    /// <param name="now">現在時間（伺服器時間）</param>
    /// <returns>已經截止時為 true</returns>
    public static bool IsVotingEnded(bool end, LimitType limit, DateTime? deadLine, DateTime now) =>
        end || (limit == LimitType.Time && deadLine <= now);

    /// <summary>
    /// 限時投票距離截止還有幾毫秒
    /// </summary>
    /// <param name="end">投票是否已經標成結束</param>
    /// <param name="limit">投票的限制</param>
    /// <param name="deadLine">期限（伺服器時間）</param>
    /// <param name="now">現在時間（伺服器時間）</param>
    /// <returns>剩餘毫秒數；已經截止，或不是限時投票時為 null，不倒數</returns>
    public static long? GetVotingRemainingMilliseconds(bool end, LimitType limit, DateTime? deadLine, DateTime now) =>
        limit == LimitType.Time && deadLine is { } value && !IsVotingEnded(end, limit, deadLine, now)
            ? GetRemainingMilliseconds(value, now)
            : null;

    /// <summary>
    /// 投票的截止條件，例如「2026/12/24 18:00 截止」「滿 10 票截止」「滿 100 In 幣截止」
    /// </summary>
    /// <param name="limit">投票的限制</param>
    /// <param name="deadLine">期限（伺服器時間）</param>
    /// <param name="numberLimit">人數上限</param>
    /// <param name="coinLimit">In 幣上限</param>
    /// <param name="dateFormat">期限的格式</param>
    /// <returns>截止條件；限時投票沒有期限時是空字串</returns>
    public static string GetVotingClosingText(LimitType limit, DateTime? deadLine, int? numberLimit, int? coinLimit, string dateFormat = "yyyy/MM/dd HH:mm") => limit switch
    {
        LimitType.Number => $"滿 {numberLimit} 票截止",
        LimitType.Value => $"滿 {coinLimit} In 幣截止",
        _ => deadLine == null ? string.Empty : $"{deadLine.Value.ToString(dateFormat)} 截止"
    };
}
