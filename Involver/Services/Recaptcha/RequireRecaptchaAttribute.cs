using Microsoft.AspNetCore.Mvc.Filters;

namespace Involver.Services.Recaptcha;

/// <summary>
/// 在 PageModel 上標示：POST 時要在後端驗證 reCAPTCHA token。
/// 驗證沒有通過時只在 ModelState 加上錯誤，再交給 handler 處理；handler 必須先檢查 <c>ModelState.IsValid</c>，
/// 無效時不能建立帳號或寄信，直接回到原頁面顯示錯誤。
/// </summary>
/// <remarks>
/// Razor Pages 的 filter 不能加在個別 handler 方法上，所以要限定 handler 時用 <see cref="Handlers"/>。
/// 前端表單要有 <c>needs-recaptcha</c>、<c>data-sitekey</c> 與相同的 <c>data-action</c>。
/// </remarks>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequireRecaptchaAttribute : Attribute, IAsyncPageFilter
{
    /// <summary>
    /// 前端 reCAPTCHA 放 token 的表單欄位名稱。
    /// </summary>
    public const string TokenFieldName = "g-recaptcha-response";

    /// <summary>
    /// 驗證失敗時顯示給使用者的訊息。
    /// </summary>
    public const string FailureMessage = "驗證失敗，請重新整理頁面後再試一次。";

    /// <summary>
    /// 建立 reCAPTCHA 驗證設定。
    /// </summary>
    /// <param name="action">前端表單 <c>data-action</c> 設定的 action，必須與 Google 回傳的 action 相同</param>
    public RequireRecaptchaAttribute(string action)
    {
        Action = action;
    }

    /// <summary>
    /// 前端表單 <c>data-action</c> 設定的 action。
    /// </summary>
    public string Action { get; }

    /// <summary>
    /// 只驗證這些 handler（例如 <c>Confirmation</c> 對應 <c>OnPostConfirmationAsync</c>）；沒有設定時驗證所有 POST handler。
    /// </summary>
    public string[] Handlers { get; set; }

    /// <inheritdoc />
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsPost(request.Method) && AppliesTo(context.HandlerMethod?.Name))
        {
            var token = request.HasFormContentType ? request.Form[TokenFieldName].ToString() : null;
            var verifier = context.HttpContext.RequestServices.GetRequiredService<IRecaptchaVerifier>();
            var result = await verifier.VerifyAsync(token, Action, request.Host.Host, context.HttpContext.RequestAborted);
            if (!result.IsSuccess)
            {
                context.ModelState.AddModelError(string.Empty, FailureMessage);
            }
        }

        await next();
    }

    /// <summary>
    /// 這個 handler 是否需要驗證。
    /// </summary>
    /// <param name="handlerName">handler 名稱，例如 <c>Confirmation</c>；預設的 <c>OnPost</c> 為 <c>null</c></param>
    /// <returns>需要驗證時為 <c>true</c></returns>
    private bool AppliesTo(string handlerName)
    {
        return Handlers is null || Handlers.Contains(handlerName, StringComparer.OrdinalIgnoreCase);
    }
}
