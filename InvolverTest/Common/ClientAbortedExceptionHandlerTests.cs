using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="ClientAbortedExceptionHandler"/> 的測試
/// </summary>
[TestFixture]
public class ClientAbortedExceptionHandlerTests
{
    [Test]
    public async Task TryHandleAsync_WhenClientAbortedDuringQuery_Returns499Async()
    {
        var httpContext = CreateContext(aborted: true);

        var handled = await CreateHandler().TryHandleAsync(httpContext, new FakeDbException(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.True);
            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status499ClientClosedRequest));
        });
    }

    [Test]
    public async Task TryHandleAsync_WhenClientStillConnected_ReturnsFalseAsync()
    {
        var httpContext = CreateContext(aborted: false);

        var handled = await CreateHandler().TryHandleAsync(httpContext, new FakeDbException(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(handled, Is.False);
            Assert.That(httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        });
    }

    [Test]
    public void IsClientAbort_WhenDbExceptionIsInner_ReturnsTrue()
    {
        var exception = new InvalidOperationException("wrapper", new FakeDbException());

        Assert.That(ClientAbortedExceptionHandler.IsClientAbort(exception, CanceledToken()), Is.True);
    }

    [Test]
    public void IsClientAbort_WhenWrappedOperationCanceled_ReturnsTrue()
    {
        var exception = new AggregateException(new OperationCanceledException());

        Assert.That(ClientAbortedExceptionHandler.IsClientAbort(exception, CanceledToken()), Is.True);
    }

    [Test]
    public void IsClientAbort_WhenUnrelatedException_ReturnsFalse()
    {
        var exception = new NullReferenceException();

        Assert.That(ClientAbortedExceptionHandler.IsClientAbort(exception, CanceledToken()), Is.False);
    }

    /// <summary>
    /// 建立不輸出 Log 的 handler
    /// </summary>
    /// <returns>待測的 handler</returns>
    private static ClientAbortedExceptionHandler CreateHandler()
        => new(NullLogger<ClientAbortedExceptionHandler>.Instance);

    /// <summary>
    /// 已經取消的權杖，代表讀者已離開
    /// </summary>
    /// <returns>已取消的 <see cref="CancellationToken"/></returns>
    private static CancellationToken CanceledToken()
        => new(canceled: true);

    /// <summary>
    /// 建立請求
    /// </summary>
    /// <param name="aborted">讀者是否已經關掉連線</param>
    /// <returns>設好 <c>RequestAborted</c> 的請求</returns>
    private static DefaultHttpContext CreateContext(bool aborted)
        => new() { RequestAborted = new CancellationToken(aborted) };

    /// <summary>
    /// 代替 SqlException（沒有公開的建構函式）
    /// </summary>
    private sealed class FakeDbException() : DbException("Operation cancelled by user.");
}
