#nullable enable

using Involver.Services;

using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 把安價操作的結果（<see cref="AnkaResult"/>）對應成 API 回應（Issue #403）
/// </summary>
public static class AnkaActionResults
{
    /// <summary>
    /// 失敗時回傳對應的狀態碼與 <c>{ error }</c> 說明，成功時回傳 204
    /// </summary>
    /// <param name="result">安價操作的結果</param>
    /// <param name="controller">目前的 controller</param>
    /// <returns>API 回應</returns>
    public static ActionResult ToActionResult(this AnkaResult result, ControllerBase controller)
    {
        var body = new { error = result.Error };
        return result.Outcome switch
        {
            AnkaOutcome.Success => controller.NoContent(),
            AnkaOutcome.NotFound => controller.NotFound(),
            AnkaOutcome.Forbidden => controller.StatusCode(StatusCodes.Status403Forbidden, body),
            AnkaOutcome.Conflict => controller.Conflict(body),
            _ => controller.BadRequest(body),
        };
    }
}
