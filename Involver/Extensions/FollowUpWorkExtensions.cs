using DataAccess.Data;

namespace Involver.Extensions;

/// <summary>
/// 主要資料存檔或登入成功之後的附帶工作（任務、通知、成就）：失敗只記錄，不影響主要結果
/// </summary>
public static class FollowUpWorkExtensions
{
    /// <summary>
    /// 執行一項附帶工作。主要資料已經存檔，這時回報失敗會讓使用者以為沒有送出而重送，所以失敗只記錄。
    /// 每一項各自呼叫，前一項失敗時後面的仍會執行
    /// </summary>
    /// <param name="context">附帶工作使用的資料庫；失敗時會清掉追蹤中的實體</param>
    /// <param name="logger">記錄失敗的 logger</param>
    /// <param name="name">工作名稱，寫進記錄</param>
    /// <param name="contentId">已經存檔的評論或回覆 ID，寫進記錄</param>
    /// <param name="work">要執行的工作</param>
    /// <param name="cancellationToken">取消權杖；主要資料已經存檔，呼叫端傳 <see cref="CancellationToken.None"/>，不因使用者離開而中斷</param>
    public static Task TryFollowUpAsync(
        this ApplicationDbContext context,
        ILogger logger,
        string name,
        int contentId,
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken) =>
        RunAsync(
            context,
            ex => logger.LogError(ex, "{FollowUpWork} failed after content {ContentId} was saved.", name, contentId),
            work,
            cancellationToken);

    /// <summary>
    /// 登入成功之後執行一項附帶工作。會員已經登入，失敗只記錄，規則和存檔後的附帶工作相同
    /// </summary>
    /// <param name="context">附帶工作使用的資料庫；失敗時會清掉追蹤中的實體</param>
    /// <param name="logger">記錄失敗的 logger</param>
    /// <param name="name">工作名稱，寫進記錄</param>
    /// <param name="userId">登入的帳號 ID，寫進記錄</param>
    /// <param name="work">要執行的工作</param>
    /// <param name="cancellationToken">取消權杖；呼叫端傳 <see cref="CancellationToken.None"/>，不因使用者離開而中斷</param>
    public static Task TryFollowUpAsync(
        this ApplicationDbContext context,
        ILogger logger,
        string name,
        string userId,
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken) =>
        RunAsync(
            context,
            ex => logger.LogError(ex, "{FollowUpWork} failed after user {UserId} signed in.", name, userId),
            work,
            cancellationToken);

    /// <summary>
    /// 執行附帶工作，失敗時清掉沒寫入的變更並記錄
    /// </summary>
    /// <param name="context">附帶工作使用的資料庫</param>
    /// <param name="logFailure">記錄失敗</param>
    /// <param name="work">要執行的工作</param>
    /// <param name="cancellationToken">取消權杖</param>
    private static async Task RunAsync(
        ApplicationDbContext context,
        Action<Exception> logFailure,
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        try
        {
            await work(cancellationToken);
        }
        catch (Exception ex)
        {
            // 沒寫入的變更留在 DbContext 裡，之後的 SaveChanges 會再寫一次、再失敗一次
            context.ChangeTracker.Clear();
            logFailure(ex);
        }
    }
}
