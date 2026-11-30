namespace Involver.Services.Recaptcha;

/// <summary>
/// reCAPTCHA token 的驗證結果。
/// </summary>
/// <param name="IsSuccess">是否通過驗證（含開發環境略過驗證的情況）</param>
/// <param name="FailureReason">沒有通過的原因，例如 <c>low-score</c>；通過時為 <c>null</c></param>
/// <param name="Score">Google 回傳的分數（0～1，越高越像真人）；沒有取得分數時為 <c>null</c></param>
/// <param name="IsSkipped">開發環境沒有設定密鑰，略過驗證時為 <c>true</c></param>
public sealed record RecaptchaVerificationResult(bool IsSuccess, string FailureReason, double? Score, bool IsSkipped)
{
    /// <summary>
    /// 建立通過驗證的結果。
    /// </summary>
    /// <param name="score">Google 回傳的分數</param>
    /// <returns>通過的結果</returns>
    public static RecaptchaVerificationResult Passed(double? score) => new(true, null, score, false);

    /// <summary>
    /// 建立略過驗證的結果（只用在開發環境）。
    /// </summary>
    /// <returns>略過的結果</returns>
    public static RecaptchaVerificationResult Skipped() => new(true, null, null, true);

    /// <summary>
    /// 建立沒有通過驗證的結果。
    /// </summary>
    /// <param name="reason">沒有通過的原因</param>
    /// <param name="score">Google 回傳的分數；沒有取得時為 <c>null</c></param>
    /// <returns>沒有通過的結果</returns>
    public static RecaptchaVerificationResult Failed(string reason, double? score = null) => new(false, reason, score, false);
}
