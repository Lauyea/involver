namespace Involver.Services.Recaptcha;

/// <summary>
/// 向 Google 驗證前端送來的 reCAPTCHA v3 token。
/// </summary>
public interface IRecaptchaVerifier
{
    /// <summary>
    /// 驗證 reCAPTCHA token：Google 回傳成功、action 與 hostname 相符，而且分數不低於門檻才算通過。
    /// </summary>
    /// <param name="token">表單 <c>g-recaptcha-response</c> 欄位的值</param>
    /// <param name="expectedAction">表單 <c>data-action</c> 設定的 action</param>
    /// <param name="expectedHostname">本站的主機名稱；<c>null</c> 時不檢查</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>驗證結果</returns>
    Task<RecaptchaVerificationResult> VerifyAsync(string token, string expectedAction, string expectedHostname, CancellationToken cancellationToken);
}
