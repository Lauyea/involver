using DataAccess.Data;

using Involver.Common;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 小說試閱的總量上限。不用登入就能建立試閱，沒有上限時大量建立會用完資料庫的空間，全站都不能寫入；
/// 有上限時只有試閱暫停建立
/// </summary>
/// <param name="context">資料庫內容</param>
/// <param name="configuration">設定</param>
/// <param name="logger">記錄器</param>
public class PreviewStorageLimit(ApplicationDbContext context, IConfiguration configuration, ILogger<PreviewStorageLimit> logger)
{
    /// <summary>
    /// 設定值名稱：全部試閱的內容合計最多幾 MB（App Service 的應用程式設定寫成 <c>Preview__MaxTotalMegabytes</c>）；0 以下表示不限制
    /// </summary>
    public const string MaxTotalMegabytesConfigKey = "Preview:MaxTotalMegabytes";

    /// <summary>
    /// 沒有設定時的上限：正式環境資料庫（500 MB）的兩成
    /// </summary>
    public const int DefaultMaxTotalMegabytes = 100;

    /// <summary>
    /// 判斷還放不放得下一篇試閱。放不下時記錄重要事件，後台才看得到。
    /// 過期但還沒被每日排程刪除的試閱一樣佔空間，也算在內。同時建立時可能略微超過上限，影響很小，不另外鎖定
    /// </summary>
    /// <param name="contentHtml">要存的內容（消毒後）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>放得下時為 true</returns>
    public async Task<bool> HasRoomForAsync(string contentHtml, CancellationToken cancellationToken)
    {
        var maxMegabytes = configuration.GetValue(MaxTotalMegabytesConfigKey, DefaultMaxTotalMegabytes);
        if (maxMegabytes <= 0)
        {
            return true;
        }

        // DATALENGTH 只讀長度，不必把每篇內容讀出來；LINQ 的 Length 會轉成 LEN，要讀完全部內容
        var usedBytes = await context.Database
            .SqlQuery<long>($"SELECT COALESCE(SUM(CAST(DATALENGTH([ContentHtml]) AS bigint)), 0) AS [Value] FROM [Previews]")
            .SingleAsync(cancellationToken);
        if (usedBytes + ((long)contentHtml.Length * sizeof(char)) <= maxMegabytes * 1024L * 1024L)
        {
            return true;
        }

        logger.LogWarning(
            LogEventIds.PreviewStorageFull,
            "Preview storage is full: {UsedMegabytes} of {MaxMegabytes} MB, new previews are rejected.",
            usedBytes / 1024 / 1024,
            maxMegabytes);
        return false;
    }
}
