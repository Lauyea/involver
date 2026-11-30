using System.Text.Json;
using System.Text.Json.Serialization;

using Involver.Common;

namespace Involver.Services.Recaptcha;

/// <summary>
/// 呼叫 Google <c>siteverify</c> 驗證 reCAPTCHA v3 token。
/// 正式環境沒有設定密鑰時一律不通過（fail closed）；開發環境沒有設定時略過驗證，與前端沒有 Site Key 時略過 reCAPTCHA 的行為一致。
/// </summary>
public class RecaptchaVerifier : IRecaptchaVerifier
{
    /// <summary>
    /// 密鑰的設定鍵。Key Vault 的 secret 名稱是 <c>reCAPTCHA--SecretKey</c>。
    /// </summary>
    public const string SecretKeySetting = "reCAPTCHA:SecretKey";

    /// <summary>
    /// 網站金鑰的設定鍵（App Service 環境變數），前端用它產生 token。
    /// </summary>
    public const string SiteKeySetting = "reCAPTCHA_SiteKey";

    /// <summary>
    /// 分數門檻的設定鍵，沒有設定時使用 <see cref="DefaultMinScore"/>。
    /// </summary>
    public const string MinScoreSetting = "reCAPTCHA:MinScore";

    /// <summary>
    /// 預設分數門檻。
    /// </summary>
    public const double DefaultMinScore = 0.5;

    /// <summary>
    /// Google 驗證 token 的網址。
    /// </summary>
    public const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";

    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<RecaptchaVerifier> _logger;

    /// <summary>
    /// 建立 reCAPTCHA 驗證服務。
    /// </summary>
    /// <param name="httpClient">呼叫 Google 用的 HttpClient（由 IHttpClientFactory 提供）</param>
    /// <param name="configuration">網站設定，讀取密鑰與分數門檻</param>
    /// <param name="environment">執行環境，判斷是否為開發環境</param>
    /// <param name="logger">記錄驗證失敗的原因</param>
    public RecaptchaVerifier(HttpClient httpClient, IConfiguration configuration, IHostEnvironment environment, ILogger<RecaptchaVerifier> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<RecaptchaVerificationResult> VerifyAsync(string token, string expectedAction, string expectedHostname, CancellationToken cancellationToken)
    {
        var secretKey = _configuration[SecretKeySetting];

        // 開發環境缺少任一把金鑰時略過：前端沒有網站金鑰時不會產生 token，後端沒有密鑰時無法驗證
        if (_environment.IsDevelopment()
            && (string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(_configuration[SiteKeySetting])))
        {
            return RecaptchaVerificationResult.Skipped();
        }

        if (string.IsNullOrWhiteSpace(secretKey))
        {
            _logger.LogError(LogEventIds.RecaptchaUnavailable, "reCAPTCHA secret key ({Setting}) is not configured; request for action {Action} is rejected.", SecretKeySetting, expectedAction);
            return RecaptchaVerificationResult.Failed("missing-secret");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return Fail(expectedAction, "missing-token", null);
        }

        RecaptchaResponse response;
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["secret"] = secretKey,
                ["response"] = token,
            });
            using var httpResponse = await _httpClient.PostAsync(VerifyUrl, content, cancellationToken);
            if (!httpResponse.IsSuccessStatusCode)
            {
                return Fail(expectedAction, $"http-{(int)httpResponse.StatusCode}", null);
            }

            response = await httpResponse.Content.ReadFromJsonAsync<RecaptchaResponse>(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(LogEventIds.RecaptchaUnavailable, ex, "reCAPTCHA verification for action {Action} failed: Google did not respond.", expectedAction);
            return RecaptchaVerificationResult.Failed("unavailable");
        }

        if (response is null || !response.Success)
        {
            var errorCodes = response?.ErrorCodes is { Length: > 0 } codes ? string.Join(',', codes) : "none";
            return Fail(expectedAction, $"rejected:{errorCodes}", response?.Score);
        }

        if (!string.Equals(response.Action, expectedAction, StringComparison.Ordinal))
        {
            return Fail(expectedAction, "action-mismatch", response.Score);
        }

        if (expectedHostname is not null && !string.Equals(response.Hostname, expectedHostname, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(expectedAction, "hostname-mismatch", response.Score);
        }

        var minScore = _configuration.GetValue<double?>(MinScoreSetting) ?? DefaultMinScore;
        if (response.Score is null || response.Score < minScore)
        {
            return Fail(expectedAction, "low-score", response.Score);
        }

        return RecaptchaVerificationResult.Passed(response.Score);
    }

    /// <summary>
    /// 記錄驗證失敗（不記錄 token）並回傳失敗結果。
    /// </summary>
    /// <param name="action">預期的 action</param>
    /// <param name="reason">沒有通過的原因</param>
    /// <param name="score">Google 回傳的分數；沒有取得時為 <c>null</c></param>
    /// <returns>沒有通過的結果</returns>
    private RecaptchaVerificationResult Fail(string action, string reason, double? score)
    {
        _logger.LogWarning(LogEventIds.RecaptchaFailed, "reCAPTCHA verification failed: action {Action}, reason {Reason}, score {Score}.", action, reason, score);
        return RecaptchaVerificationResult.Failed(reason, score);
    }

    /// <summary>
    /// Google <c>siteverify</c> 的回應。
    /// </summary>
    private sealed class RecaptchaResponse
    {
        /// <summary>
        /// token 是否有效（由本站的網站金鑰產生、沒有過期、沒有被用過）。
        /// </summary>
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        /// <summary>
        /// 分數（0～1，越高越像真人）。
        /// </summary>
        [JsonPropertyName("score")]
        public double? Score { get; set; }

        /// <summary>
        /// 前端產生 token 時指定的 action。
        /// </summary>
        [JsonPropertyName("action")]
        public string Action { get; set; }

        /// <summary>
        /// 產生 token 的網站主機名稱。
        /// </summary>
        [JsonPropertyName("hostname")]
        public string Hostname { get; set; }

        /// <summary>
        /// 驗證失敗時的錯誤代碼，例如 <c>timeout-or-duplicate</c>。
        /// </summary>
        [JsonPropertyName("error-codes")]
        public string[] ErrorCodes { get; set; }
    }
}
