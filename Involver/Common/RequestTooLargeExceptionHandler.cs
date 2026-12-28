using Microsoft.AspNetCore.Diagnostics;

namespace Involver.Common;

/// <summary>
/// API 的請求超過大小上限（例如 <c>[RequestSizeLimit]</c>）時，回 413 與 <c>{ error }</c> 說明，不轉到錯誤頁，也不記成例外。
/// </summary>
/// <remarks>
/// <c>UseExceptionHandler</c> 預設把所有例外都當成 500，包含讀取請求內容時丟出的 <see cref="BadHttpRequestException"/>。
/// 前端的 API 錯誤處理讀的是 <c>error</c> 欄位，所以說明會直接顯示給使用者。
/// </remarks>
public sealed class RequestTooLargeExceptionHandler : IExceptionHandler
{
    /// <summary>
    /// 給使用者看的說明
    /// </summary>
    public const string ErrorMessage = "送出的內容太大，請縮短內容後再試一次。";

    /// <summary>
    /// 例外是 API 的請求太大時，回 413 與說明
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <param name="exception">頁面或 API 丟出的例外</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>處理了就是 <c>true</c>；其他例外交給錯誤頁</returns>
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } || !IsApiRequest(httpContext))
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        await httpContext.Response.WriteAsJsonAsync(new { error = ErrorMessage }, cancellationToken);
        return true;
    }

    /// <summary>
    /// 判斷原本的請求是不是 API。執行到這裡時 <c>Request.Path</c> 已經換成錯誤頁的路徑，要從 feature 取原本的路徑
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <returns>是 API 時為 <c>true</c></returns>
    private static bool IsApiRequest(HttpContext httpContext)
    {
        var originalPath = httpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;
        return new PathString(originalPath).StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);
    }
}
