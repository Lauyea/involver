using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Common;

/// <summary>
/// 頁面回 404 時顯示說明，不再是空白畫面。只處理直接打開的頁面：
/// API、頁面裡以 <c>?handler=</c> 載入的片段照樣只回狀態碼；網址沒有對應頁面的 404 不經過這裡，由 <see cref="NotFoundPageExtensions"/> 處理
/// </summary>
public sealed class ContentNotFoundPageFilter : IAsyncResultFilter
{
    private const string ViewPath = "~/Pages/Shared/_ContentNotFound.cshtml";

    /// <inheritdoc />
    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (context.Result is NotFoundResult
            && context.ActionDescriptor is PageActionDescriptor
            && HttpMethods.IsGet(request.Method)
            && !request.Query.ContainsKey("handler"))
        {
            context.Result = new ViewResult { ViewName = ViewPath, StatusCode = StatusCodes.Status404NotFound };
        }

        return next();
    }
}
