using Involver.Common;
using Involver.Services.Judge;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Controllers;

/// <summary>
/// 判定助手的 API：判定機率與結果表（工具箱的 /Functions/JudgeHelper 使用）。
/// 只做精確計算、不寫入資料庫，開放未登入使用。對戰模擬要跑上千場，在使用者的瀏覽器執行（wwwroot/js/tools/judge-engine.js），不經過這裡。
/// </summary>
[Route("api/v1/judge")]
[ApiController]
[AutoValidateAntiforgeryToken]
public class JudgeApiController : ControllerBase
{
    /// <summary>
    /// 判定機率的請求內容大小上限（位元組）：兩個算式欄位各自的長度上限，
    /// 每個字以 JSON 跳脫寫法（<c>\uXXXX</c>）的 6 個位元組計算，再留一些空間給其他欄位
    /// </summary>
    public const long MaxProbabilityRequestBytes = (DiceExpression.MaxInputLength * 6 * 2) + 1_024;

    /// <summary>
    /// 結果表的請求內容大小上限（位元組）：標題與最多的選項都寫到長度上限，每個字以 6 個位元組計算，
    /// 每個選項另外留 64 個位元組給欄位名稱與權重，再留一些空間給其他欄位
    /// </summary>
    public const long MaxTableRequestBytes =
        (JudgeCalculator.MaxOptions * ((JudgeCalculator.MaxLabelLength * 6) + 64)) + (JudgeCalculator.MaxLabelLength * 6) + 1_024;

    /// <summary>
    /// 計算判定的機率分布、成功率與對抗勝率
    /// </summary>
    /// <param name="request">算式、門檻與對手</param>
    /// <returns>計算結果；輸入不合法時回 400 與說明，請求內容超過大小上限時回 413</returns>
    [AllowBannedMember("唯讀，只是用 POST 帶內容")]
    [HttpPost("probabilities")]
    [AllowAnonymous]
    [RequestSizeLimit(MaxProbabilityRequestBytes)]
    public IActionResult CreateProbability([FromBody] ProbabilityRequest request)
    {
        return Calculate(() => JudgeCalculator.CalculateProbability(request));
    }

    /// <summary>
    /// 依權重產生結果表與可以貼到留言的文字
    /// </summary>
    /// <param name="request">面數、選項與權重</param>
    /// <returns>結果表；輸入不合法時回 400 與說明，請求內容超過大小上限時回 413</returns>
    [AllowBannedMember("唯讀，只是用 POST 帶內容")]
    [HttpPost("tables")]
    [AllowAnonymous]
    [RequestSizeLimit(MaxTableRequestBytes)]
    public IActionResult CreateTable([FromBody] OutcomeTableRequest request)
    {
        return Calculate(() => JudgeCalculator.BuildOutcomeTable(request));
    }

    /// <summary>
    /// 執行計算，把輸入錯誤轉成 400
    /// </summary>
    private IActionResult Calculate<T>(Func<T> calculate)
    {
        try
        {
            return Ok(calculate());
        }
        catch (JudgeValidationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
