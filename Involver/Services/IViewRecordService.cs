namespace Involver.Services;

/// <summary>
/// 記錄一次觀看（Issue #357 方向 F）。由頁面上的 JS 在讀者停留一段時間後回報，
/// 不執行 JS 的爬蟲不會算進觀看數。一小時內同一位會員或同一個工作階段看同一個對象只算一次；文章與創作另外寫入觀看紀錄
/// </summary>
public interface IViewRecordService
{
    /// <summary>
    /// 記錄一次觀看。對象不存在、已刪除、被封鎖或還沒發布時不記錄
    /// </summary>
    /// <param name="type">觀看的對象類型</param>
    /// <param name="targetId">對象 ID（個人頁是會員 ID，其他是數字 ID）</param>
    /// <param name="userId">觀看者的會員 ID；未登入時為 null</param>
    /// <param name="sessionId">觀看者的工作階段 ID（ViewSession cookie）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有計算這次觀看時為 true</returns>
    Task<bool> RecordAsync(ViewTargetType type, string targetId, string userId, string sessionId, CancellationToken cancellationToken = default);
}
