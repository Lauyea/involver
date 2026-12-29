using System.Reflection;

using DataAccess.Data;

using Involver.Extensions;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Involver.Common;

/// <summary>
/// 被封鎖的會員不能送出任何會改資料的請求（GET、HEAD 以外的方法），除非那個入口標了 <see cref="AllowBannedMemberAttribute"/>。
/// 註冊在全站（見 Program.cs），所以新增寫入功能時預設就會擋下，不必記得自己檢查。
/// </summary>
/// <remarks>
/// API 由 action filter 處理、頁面由 page filter 處理：action filter 不會套用到 Razor Pages，
/// 而 page filter 才知道選到哪一個 handler，同一頁可以只放行其中一個。
/// 封鎖狀態每次都從資料庫讀，封鎖後馬上生效，不必等登入狀態更新
/// </remarks>
/// <param name="context">資料庫</param>
/// <param name="userManager">帳號管理</param>
public sealed class BannedMemberFilter(ApplicationDbContext context, UserManager<InvolverUser> userManager) : IAsyncActionFilter, IAsyncPageFilter
{
    /// <summary>
    /// 處理封鎖申訴的信箱，和服務條款「違規處理與申訴」相同
    /// </summary>
    public const string AppealEmail = "service@involver.tw";

    /// <summary>
    /// API 擋下時給會員看的說明
    /// </summary>
    public const string RejectionMessage = $"你的帳號已被封鎖，目前不能使用這項功能。認為處理有誤時，請寄信到 {AppealEmail} 申訴。";

    private const string ViewPath = "~/Pages/Shared/_BannedMember.cshtml";

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var action = context.ActionDescriptor as ControllerActionDescriptor;
        if (await IsRejectedAsync(context.HttpContext, action?.MethodInfo, action?.ControllerTypeInfo, context.HttpContext.RequestAborted))
        {
            context.Result = new ObjectResult(new { error = RejectionMessage }) { StatusCode = StatusCodes.Status403Forbidden };
            return;
        }

        await next();
    }

    /// <inheritdoc />
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (await IsRejectedAsync(context.HttpContext, context.HandlerMethod?.MethodInfo, context.HandlerInstance.GetType(), context.HttpContext.RequestAborted))
        {
            context.Result = new ViewResult { ViewName = ViewPath, StatusCode = StatusCodes.Status403Forbidden };
            return;
        }

        await next();
    }

    /// <summary>
    /// 這個請求要不要擋下
    /// </summary>
    /// <param name="httpContext">請求</param>
    /// <param name="method">要執行的 action 或 handler；頁面沒有對應的 handler 時為 null</param>
    /// <param name="type">所在的 controller 或 PageModel</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>會改資料、沒有放行，而且會員被封鎖時為 true</returns>
    private async Task<bool> IsRejectedAsync(HttpContext httpContext, MethodInfo method, Type type, CancellationToken cancellationToken)
    {
        var verb = httpContext.Request.Method;
        if (HttpMethods.IsGet(verb) || HttpMethods.IsHead(verb))
        {
            return false;
        }

        if (method?.IsDefined(typeof(AllowBannedMemberAttribute), inherit: true) == true
            || type?.IsDefined(typeof(AllowBannedMemberAttribute), inherit: true) == true)
        {
            return false;
        }

        var userId = userManager.GetUserId(httpContext.User);
        return userId != null && await context.IsBannedAsync(userId, cancellationToken);
    }
}
