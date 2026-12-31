using System.Text;

using DataAccess.Data;

using Involver.Models.ViewModels.Emails;

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Involver.Services.Email;

/// <inheritdoc />
/// <param name="userManager">產生驗證碼</param>
/// <param name="renderer">產生信件 HTML</param>
/// <param name="delivery">寄出信件</param>
/// <param name="linkGenerator">產生信件裡的連結</param>
/// <param name="httpContextAccessor">取得目前網站的網址（scheme 與 host）</param>
/// <param name="options">寄信設定（頁尾的聯絡信箱）</param>
public class AccountEmailService(
    UserManager<InvolverUser> userManager,
    IEmailTemplateRenderer renderer,
    IEmailDeliveryService delivery,
    LinkGenerator linkGenerator,
    IHttpContextAccessor httpContextAccessor,
    IOptions<AuthMessageSenderOptions> options) : IAccountEmailService
{
    /// <summary>
    /// 信件範本的路徑。
    /// </summary>
    public const string ActionEmailView = "~/Views/Emails/ActionEmail.cshtml";

    /// <summary>
    /// 設定密碼信裡驗證碼的用途名稱，和重設密碼的驗證碼不能互相代替。
    /// </summary>
    public const string PasswordSetupPurpose = "SetPassword";

    // Identity 的 DataProtectorTokenProvider 預設有效期限是 1 天，Program.cs 沒有另外設定
    private const string LinkLifetimeNote = "這個連結在 24 小時內有效，過期後請重新申請。";

    /// <inheritdoc />
    public async Task<bool> SendEmailConfirmationAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        var code = Encode(await userManager.GenerateEmailConfirmationTokenAsync(user));
        var url = BuildUrl("/Account/ConfirmEmail", new { area = "Identity", userId = user.Id, code });

        var model = CreateModel(
            preheader: "點一下按鈕，完成 Involver 帳號的 Email 驗證。",
            title: "驗證你的電子郵件",
            paragraphs: ["感謝你註冊 Involver！請點下面的按鈕完成 Email 驗證，驗證之後就能登入，開始閱讀與創作。"],
            buttonText: "驗證電子郵件",
            actionUrl: url,
            notes: [LinkLifetimeNote, "如果你沒有註冊 Involver，請忽略這封信，這個帳號不會被啟用。"]);

        return await SendAsync(user.Email, "驗證你的 Involver 電子郵件", model, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> SendAlreadyRegisteredAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        var model = CreateModel(
            preheader: "這個 Email 已經有 Involver 帳號，不用重新註冊。",
            title: "你已經有 Involver 帳號",
            paragraphs:
            [
                "有人用這個 Email 註冊 Involver，但這個 Email 已經有帳號，所以沒有建立新的帳號。",
                "如果是你，請直接登入。忘記密碼，或帳號還沒有完成 Email 驗證時，登入頁有「忘記密碼？」與「沒收到驗證信？」可以使用。",
            ],
            buttonText: "前往登入",
            actionUrl: BuildUrl("/Account/Login", new { area = "Identity" }),
            notes: ["如果不是你，請忽略這封信，你的帳號沒有任何改變。"]);

        return await SendAsync(user.Email, "你已經有 Involver 帳號", model, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> SendPasswordResetAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        var code = Encode(await userManager.GeneratePasswordResetTokenAsync(user));
        var url = BuildUrl("/Account/ResetPassword", new { area = "Identity", code });

        var model = CreateModel(
            preheader: "點一下按鈕，設定新的 Involver 密碼。",
            title: "重設你的密碼",
            paragraphs:
            [
                // 登入要用用戶名，忘記的人只能從這封信知道；這封信只寄給已經驗證過的 Email
                $"我們收到重設 Involver 密碼的申請，帳號的用戶名是「{user.UserName}」。請點下面的按鈕設定新的密碼。",
                "重設之後，帳號連結的外部登入會解除，可以登入後到帳號管理重新連結。",
            ],
            buttonText: "重設密碼",
            actionUrl: url,
            notes: [LinkLifetimeNote, "如果你沒有申請重設密碼，請忽略這封信，你的密碼不會改變。"]);

        return await SendAsync(user.Email, "重設你的 Involver 密碼", model, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> SendPasswordSetupAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        var code = Encode(await userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultProvider, PasswordSetupPurpose));
        var url = BuildUrl("/Account/Manage/SetPassword", new { area = "Identity", code });

        var model = CreateModel(
            preheader: "點一下按鈕，替你的 Involver 帳號設定密碼。",
            title: "設定你的密碼",
            paragraphs: ["我們收到替 Involver 帳號設定密碼的申請。請在已經登入 Involver 的瀏覽器點下面的按鈕，設定密碼。"],
            buttonText: "設定密碼",
            actionUrl: url,
            notes: [LinkLifetimeNote, "如果你沒有申請設定密碼，請忽略這封信，你的帳號不會改變。"]);

        return await SendAsync(user.Email, "設定你的 Involver 密碼", model, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> SendEmailChangeConfirmationAsync(InvolverUser user, string newEmail, CancellationToken cancellationToken = default)
    {
        var code = Encode(await userManager.GenerateChangeEmailTokenAsync(user, newEmail));
        var url = BuildUrl("/Account/ConfirmEmailChange", new { area = "Identity", userId = user.Id, email = newEmail, code });

        var model = CreateModel(
            preheader: "點一下按鈕，確認 Involver 帳號的新 Email。",
            title: "確認你的新電子郵件",
            paragraphs: ["你申請把 Involver 帳號的 Email 改成這個信箱。請點下面的按鈕完成變更。"],
            buttonText: "確認變更",
            actionUrl: url,
            notes: [LinkLifetimeNote, "如果你沒有申請變更 Email，請忽略這封信，帳號的 Email 不會改變。"]);

        return await SendAsync(newEmail, "確認你的 Involver 新電子郵件", model, cancellationToken);
    }

    /// <summary>
    /// 驗證碼可能含有 <c>+</c>、<c>/</c>，放進網址前先轉成 Base64Url；收件頁面要用 <see cref="WebEncoders.Base64UrlDecode(string)"/> 還原。
    /// </summary>
    /// <param name="token">Identity 產生的驗證碼</param>
    /// <returns>可以放進網址的驗證碼</returns>
    private static string Encode(string token)
    {
        return WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
    }

    /// <summary>
    /// 產生信件裡的完整網址（含 scheme 與 host）。
    /// </summary>
    /// <param name="page">頁面路徑，例如 <c>/Account/ConfirmEmail</c></param>
    /// <param name="values">路由值與查詢字串</param>
    /// <returns>完整網址</returns>
    private string BuildUrl(string page, object values)
    {
        var httpContext = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("帳號信件只能在 request 中產生，才能取得網站網址。");

        return linkGenerator.GetUriByPage(httpContext, page, handler: null, values)
            ?? throw new InvalidOperationException($"無法產生頁面網址：{page}");
    }

    /// <summary>
    /// 建立信件內容，加上共用的稱呼與頁尾。
    /// </summary>
    /// <param name="preheader">收件匣預覽文字</param>
    /// <param name="title">標題</param>
    /// <param name="paragraphs">說明段落</param>
    /// <param name="buttonText">按鈕文字</param>
    /// <param name="actionUrl">按鈕網址</param>
    /// <param name="notes">補充說明：連結的有效期限、「不是本人操作可以忽略」</param>
    /// <returns>信件內容</returns>
    private ActionEmailViewModel CreateModel(string preheader, string title, IReadOnlyList<string> paragraphs, string buttonText, string actionUrl, IReadOnlyList<string> notes)
    {
        var request = httpContextAccessor.HttpContext!.Request;

        return new ActionEmailViewModel
        {
            Preheader = preheader,
            Title = title,
            // 不放用戶名：信可能寄給沒有申請的人，內容不能由申請的人決定
            Greeting = "你好：",
            Paragraphs = paragraphs,
            ButtonText = buttonText,
            ActionUrl = actionUrl,
            Notes = notes,
            SiteUrl = $"{request.Scheme}://{request.Host}/",
            SupportEmail = options.Value.SenderAddress,
        };
    }

    /// <summary>
    /// 產生 HTML 與純文字內容後寄出。
    /// </summary>
    /// <param name="to">收件地址</param>
    /// <param name="subject">主旨</param>
    /// <param name="model">信件內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>寄出成功時為 <c>true</c></returns>
    private async Task<bool> SendAsync(string to, string subject, ActionEmailViewModel model, CancellationToken cancellationToken)
    {
        var html = await renderer.RenderAsync(ActionEmailView, model, cancellationToken);
        return await delivery.SendAsync(new EmailMessage(to, subject, html, model.ToPlainText()), cancellationToken);
    }
}
