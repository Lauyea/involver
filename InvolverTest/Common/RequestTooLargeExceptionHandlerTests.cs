using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Involver.Common;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

using NUnit.Framework;

namespace InvolverTest.Common;

/// <summary>
/// <see cref="RequestTooLargeExceptionHandler"/> 的測試
/// </summary>
[TestFixture]
public class RequestTooLargeExceptionHandlerTests
{
    [Test]
    public async Task TryHandleAsync_WhenApiRequestTooLarge_Returns413WithMessage()
    {
        var context = CreateContext("/api/v1/comments");

        var handled = await new RequestTooLargeExceptionHandler().TryHandleAsync(context, CreateException(StatusCodes.Status413PayloadTooLarge), CancellationToken.None);

        Assert.That(handled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.That(json.RootElement.GetProperty("error").GetString(), Is.EqualTo(RequestTooLargeExceptionHandler.ErrorMessage));
    }

    [Test]
    public async Task TryHandleAsync_WhenPageRequestTooLarge_LeavesItToErrorPage()
    {
        var context = CreateContext("/Novels/Create");

        var handled = await new RequestTooLargeExceptionHandler().TryHandleAsync(context, CreateException(StatusCodes.Status413PayloadTooLarge), CancellationToken.None);

        Assert.That(handled, Is.False);
    }

    [Test]
    public async Task TryHandleAsync_WhenOtherException_LeavesItToErrorPage()
    {
        var context = CreateContext("/api/v1/comments");
        var handler = new RequestTooLargeExceptionHandler();

        Assert.That(await handler.TryHandleAsync(context, CreateException(StatusCodes.Status400BadRequest), CancellationToken.None), Is.False);
        Assert.That(await handler.TryHandleAsync(context, new InvalidOperationException(), CancellationToken.None), Is.False);
    }

    /// <summary>
    /// 建立讀取請求內容時丟出的例外
    /// </summary>
    /// <param name="statusCode">狀態碼</param>
    /// <returns>例外</returns>
    private static BadHttpRequestException CreateException(int statusCode) => new("Request body too large.", statusCode);

    /// <summary>
    /// 建立進到例外處理時的請求：<c>Request.Path</c> 已經換成錯誤頁，原本的路徑在 feature 裡
    /// </summary>
    /// <param name="originalPath">原本的路徑</param>
    /// <returns>請求</returns>
    private static DefaultHttpContext CreateContext(string originalPath)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/Error";
        context.Response.Body = new MemoryStream();
        context.Features.Set<IExceptionHandlerPathFeature>(new ExceptionHandlerFeature { Path = originalPath });
        return context;
    }
}
