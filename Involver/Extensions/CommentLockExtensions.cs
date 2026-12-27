using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace Involver.Extensions;

/// <summary>
/// 鎖住評論，讓互相排斥的操作（開放安價、新增投票、刪除評論）依序執行（Issue #426）
/// </summary>
public static class CommentLockExtensions
{
    /// <summary>
    /// 用不改值的 UPDATE 鎖住評論的資料列，直到交易結束。要在交易裡呼叫，鎖住之後再檢查評論的狀態，
    /// 同時送出的另一個請求才會等到這個交易結束，看到最新的結果
    /// </summary>
    /// <param name="context">資料庫</param>
    /// <param name="commentId">評論 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>鎖住了評論時為 true；評論不存在，或剛剛被刪除時為 false</returns>
    public static async Task<bool> LockCommentAsync(this ApplicationDbContext context, int commentId, CancellationToken cancellationToken = default)
    {
        int locked = await context.Comments
            .Where(c => c.CommentID == commentId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Block, c => c.Block), cancellationToken);
        return locked == 1;
    }
}
