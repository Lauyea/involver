namespace Involver.Services.Email;

/// <summary>
/// 把 Razor view 產生成信件的 HTML。
/// </summary>
public interface IEmailTemplateRenderer
{
    /// <summary>
    /// 產生信件 HTML。
    /// </summary>
    /// <typeparam name="TModel">view 的 model 型別</typeparam>
    /// <param name="viewPath">view 的路徑，例如 <c>~/Views/Emails/ActionEmail.cshtml</c></param>
    /// <param name="model">view 的 model</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>HTML 字串</returns>
    Task<string> RenderAsync<TModel>(string viewPath, TModel model, CancellationToken cancellationToken = default);
}
