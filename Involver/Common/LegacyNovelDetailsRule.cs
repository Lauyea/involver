using System.Globalization;

using Microsoft.AspNetCore.Rewrite;

namespace Involver.Common;

/// <summary>
/// 作品頁的舊網址 <c>/Novels/Details?id=5</c> 永久轉址到 <c>/Novels/Details/5</c>，其他查詢參數保留。
/// 內建的 <c>AddRedirect</c> 只比對路徑，看不到查詢字串，所以另外寫一條規則
/// </summary>
public sealed class LegacyNovelDetailsRule : IRule
{
    private const string DetailsPath = "/Novels/Details";
    private const string IdKey = "id";

    /// <summary>
    /// 符合舊網址時結束請求並轉址；轉址的目標固定是站內的作品頁，只帶入整數 ID
    /// </summary>
    /// <param name="context">轉址規則的內容</param>
    public void ApplyRule(RewriteContext context)
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return;
        }

        if (!request.Path.StartsWithSegments(DetailsPath, out var rest) || (rest.HasValue && rest != "/"))
        {
            return;
        }

        if (!int.TryParse(request.Query[IdKey], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return;
        }

        var otherParameters = QueryString.Create(
            request.Query.Where(q => !string.Equals(q.Key, IdKey, StringComparison.OrdinalIgnoreCase)));

        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status301MovedPermanently;
        response.Headers.Location = $"{request.PathBase}{DetailsPath}/{id.ToString(CultureInfo.InvariantCulture)}{otherParameters}";
        context.Result = RuleResult.EndResponse;
    }
}
