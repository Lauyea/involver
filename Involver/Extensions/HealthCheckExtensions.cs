using System.Reflection;

using Involver.Services.Monitoring;

using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Involver.Extensions;

/// <summary>
/// 健康檢查端點，部署的 workflow 用它確認新版已經啟動而且連得上資料庫
/// </summary>
public static class HealthCheckExtensions
{
    /// <summary>
    /// 端點的路徑
    /// </summary>
    public const string Path = "/healthz";

    /// <summary>
    /// 目前執行的版本：建置時的 commit SHA。.NET SDK 從 .git 讀出來寫進組件，建置環境沒有 .git 時是空字串
    /// </summary>
    private static readonly string Version = GetCommitSha(
        typeof(HealthCheckExtensions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// 註冊健康檢查
    /// </summary>
    /// <param name="services">服務</param>
    public static void AddInvolverHealthChecks(this IServiceCollection services)
    {
        services.AddSingleton<DatabaseHealthCheck>();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
    }

    /// <summary>
    /// 對應 <see cref="Path"/>：正常回 200，連不上資料庫回 503。不需要登入，會套用未登入流量的限流
    /// </summary>
    /// <param name="endpoints">端點</param>
    public static void MapInvolverHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(Path, new HealthCheckOptions
        {
            ResponseWriter = (httpContext, report) => WriteResponseAsync(httpContext, report, httpContext.RequestAborted),
        });
    }

    /// <summary>
    /// 從組件的版本字串（<c>1.0.0+commit SHA</c>）取出 commit SHA
    /// </summary>
    /// <param name="informationalVersion">組件的版本字串</param>
    /// <returns>commit SHA；沒有時為空字串</returns>
    public static string GetCommitSha(string informationalVersion)
    {
        var separator = informationalVersion?.IndexOf('+') ?? -1;
        return separator < 0 ? string.Empty : informationalVersion[(separator + 1)..];
    }

    /// <summary>
    /// 只輸出整體狀態與版本。原始碼是公開的，commit SHA 不是秘密；錯誤的原因不輸出
    /// </summary>
    /// <param name="httpContext">目前的請求</param>
    /// <param name="report">檢查結果</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寫入回應的工作</returns>
    private static Task WriteResponseAsync(HttpContext httpContext, HealthReport report, CancellationToken cancellationToken)
    {
        return httpContext.Response.WriteAsJsonAsync(
            new { status = report.Status.ToString(), version = Version },
            cancellationToken);
    }
}
