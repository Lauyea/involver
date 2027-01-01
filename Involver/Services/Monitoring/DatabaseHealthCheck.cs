using DataAccess.Data;

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Involver.Services.Monitoring;

/// <summary>
/// 健康檢查：網站連不連得上資料庫。端點是匿名的，所以結果保留 <see cref="CacheDuration"/>，
/// 而且同時只有一個請求在檢查，不管有多少請求都不會增加資料庫的負擔。要註冊成 singleton
/// </summary>
/// <param name="scopeFactory">每次檢查建立自己的 DbContext</param>
/// <param name="timeProvider">目前時間</param>
public sealed class DatabaseHealthCheck(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : IHealthCheck, IDisposable
{
    /// <summary>
    /// 檢查結果保留多久
    /// </summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(15);

    /// <summary>
    /// 資料庫多久沒有回應就當成連不上
    /// </summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;
    private bool _canConnect;

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (timeProvider.GetUtcNow() >= _expiresAt)
            {
                // 結果會給之後的請求共用，所以不因為目前的請求離開而中斷，只受 ProbeTimeout 限制
                using var timeout = new CancellationTokenSource(ProbeTimeout);
                _canConnect = await CanConnectAsync(timeout.Token);
                _expiresAt = timeProvider.GetUtcNow() + CacheDuration;
            }

            return _canConnect ? HealthCheckResult.Healthy() : new HealthCheckResult(context.Registration.FailureStatus);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _gate.Dispose();
    }

    /// <summary>
    /// 實際連線一次
    /// </summary>
    /// <param name="cancellationToken">逾時的取消權杖</param>
    /// <returns>連得上時為 true</returns>
    private async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            return await context.Database.CanConnectAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
