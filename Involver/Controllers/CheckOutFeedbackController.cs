using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web;

using DataAccess.Data;
using DataAccess.Models;

using Involver.Common;
using Involver.Pages;
using Involver.Services;
using Involver.Services.ECPay;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using PaymentProvider = DataAccess.Models.StatisticalData.PaymentProvider;

namespace Involver.Controllers
{
    [AllowAnonymous]
    [Route("api/[controller]")]
    [ApiController]
    // 綠界伺服器直接回呼付款結果，沒有使用者的 anti-forgery token；以綠界的檢查碼驗證來源
    [IgnoreAntiforgeryToken]
    public class CheckOutFeedbackController : ControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<IndexModel> _logger;
        private readonly IConfiguration _configuration;
        private readonly ICoinService _coinService;

        public CheckOutFeedbackController(
            ApplicationDbContext context,
            ILogger<IndexModel> logger,
            IConfiguration configuration,
            ICoinService coinService)
        {
            _context = context;
            _logger = logger;
            _configuration = configuration;
            _coinService = coinService;
        }

        // GET api/CheckOutFeedback/version
        [HttpGet("version")]
        public string Version()
        {
            return "Version 1.0.0";
        }

        /// <summary>
        /// 綠界付款結果通知：驗證檢查碼、加值並記錄帳單
        /// </summary>
        /// <param name="feedback">綠界回傳的欄位</param>
        /// <param name="cancellationToken">取消權杖；不使用，加值與記錄帳單要做完，不因綠界中斷連線而取消</param>
        /// <returns>回覆綠界的文字，成功時為 1|OK</returns>
        // POST: api/TodoItems
        // To protect from overposting attacks, enable the specific properties you want to bind to, for
        // more details, see https://go.microsoft.com/fwlink/?linkid=2123754.
        [HttpPost]
        public async Task<ContentResult> PostCheckOutFeedbackAsync([FromForm] Feedback feedback, CancellationToken cancellationToken = default)
        {
            // 綠界的測試金鑰是公開的，未正式啟用前，任何人都能用它偽造付款成功的通知來加值
            if (!_configuration.GetValue<bool>("ECPay:Enabled"))
            {
                _logger.LogWarning("站內儲值未啟用，拒絕付款通知。來源 IP: {RemoteIp}", HttpContext?.Connection.RemoteIpAddress);
                return Content("0|ECPay disabled");
            }

            List<string> enErrors = new List<string>();
            Hashtable htFeedback = null;
            /* 支付後的回傳的基本參數 */
            string customField1 = string.Empty;
            string szMerchantID = string.Empty;
            string szMerchantTradeNo = string.Empty;
            string szPaymentDate = string.Empty;
            string szPaymentType = string.Empty;
            string szPaymentTypeChargeFee = string.Empty;
            string szRtnCode = string.Empty;
            string szRtnMsg = string.Empty;
            string szSimulatePaid = string.Empty;
            string szTradeAmt = string.Empty;
            string szTradeDate = string.Empty;
            string szTradeNo = string.Empty;

            string queryString = "";

            //紀錄HTTP Request內容用
            //HttpRequest req = Request;
            //string BodyString = "";
            //BodyString = await GetRequestBodyAsync(req);
            //_logger.LogInformation("BodyString: " + BodyString);

            //if(req.QueryString != null)
            //{
            //    _logger.LogInformation("QueryString: " + BodyString);
            //}
            //foreach(var header in req.Headers)
            //{
            //    _logger.LogInformation(string.Format("Header key: {0}, value: {1}", header.Key, header.Value));
            //}
            //if (req.HasFormContentType)
            //{
            //    _logger.LogInformation("Form Keys: ");
            //    foreach (var key in req.Form.Keys)
            //    {
            //        _logger.LogInformation(" Key: " + key + ", Value: " + req.Form[key]);
            //    }
            //}

            try
            {
                using (Payment oPayment = new Payment(_logger))
                {
                    // 與建立訂單的 StoredValue 使用同一組設定，金鑰不可寫死在公開的原始碼裡
                    oPayment.HashKey = _configuration["ECPay:HashKey"];//ECPay 提供的 HashKey
                    oPayment.HashIV = _configuration["ECPay:HashIV"];//ECPay 提供的 HashIV
                    /* 取回付款結果 */
                    enErrors.AddRange(oPayment.CheckOutFeedback(ref htFeedback, Request, ref queryString));
                }
                // 取回所有資料
                if (enErrors.Count() == 0)
                {
                    // 取得資料
                    foreach (string szKey in htFeedback.Keys)
                    {
                        switch (szKey)
                        {
                            /* 支付後的回傳的基本參數 */
                            case "CustomField1": customField1 = htFeedback[szKey].ToString(); break;
                            case "MerchantID": szMerchantID = htFeedback[szKey].ToString(); break;
                            case "MerchantTradeNo": szMerchantTradeNo = htFeedback[szKey].ToString(); break;
                            case "PaymentDate": szPaymentDate = htFeedback[szKey].ToString(); break;
                            case "PaymentType": szPaymentType = htFeedback[szKey].ToString(); break;
                            case "PaymentTypeChargeFee": szPaymentTypeChargeFee = htFeedback[szKey].ToString(); break;
                            case "RtnCode": szRtnCode = htFeedback[szKey].ToString(); break;
                            case "RtnMsg": szRtnMsg = htFeedback[szKey].ToString(); break;
                            case "SimulatePaid": szSimulatePaid = htFeedback[szKey].ToString(); break;
                            case "TradeAmt": szTradeAmt = htFeedback[szKey].ToString(); break;
                            case "TradeDate": szTradeDate = htFeedback[szKey].ToString(); break;
                            case "TradeNo": szTradeNo = htFeedback[szKey].ToString(); break;
                            default: break;
                        }
                    }
                }
                else
                {
                    // 其他資料處理。
                    foreach (string szKey in htFeedback.Keys)
                    {
                        switch (szKey)
                        {
                            /* 支付後的回傳的基本參數 */
                            case "CustomField1": customField1 = htFeedback[szKey].ToString(); break;
                            case "MerchantID": szMerchantID = htFeedback[szKey].ToString(); break;
                            case "MerchantTradeNo": szMerchantTradeNo = htFeedback[szKey].ToString(); break;
                            case "PaymentDate": szPaymentDate = htFeedback[szKey].ToString(); break;
                            case "PaymentType": szPaymentType = htFeedback[szKey].ToString(); break;
                            case "PaymentTypeChargeFee": szPaymentTypeChargeFee = htFeedback[szKey].ToString(); break;
                            case "RtnCode": szRtnCode = htFeedback[szKey].ToString(); break;
                            case "RtnMsg": szRtnMsg = htFeedback[szKey].ToString(); break;
                            case "SimulatePaid": szSimulatePaid = htFeedback[szKey].ToString(); break;
                            case "TradeAmt": szTradeAmt = htFeedback[szKey].ToString(); break;
                            case "TradeDate": szTradeDate = htFeedback[szKey].ToString(); break;
                            case "TradeNo": szTradeNo = htFeedback[szKey].ToString(); break;
                            default: break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // 例外錯誤處理。
                enErrors.Add(ex.Message);
            }

            string returnString = "";

            // Serializable：同一筆訂單的重複通知同時進來時，只有一個能通過下面的重複加值檢查
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, CancellationToken.None);

            // 回覆成功訊息。
            if (enErrors.Count() == 0)
            {
                returnString = "1|OK";
                if (szSimulatePaid == "0" && szRtnCode == "1" && customField1 != "")
                {
                    // 綠界沒收到 1|OK 時會重送通知，同一筆訂單只能加值一次
                    bool alreadyCredited = await _context.Payments.AnyAsync(p =>
                        p.MerchantTradeNo == szMerchantTradeNo
                        && p.RtnCode == 1
                        && p.SimulatePaid == 0
                        && p.ReturnString == "1|OK", CancellationToken.None);

                    if (alreadyCredited)
                    {
                        _logger.LogWarning("重複的付款通知，略過加值。MerchantTradeNo: {MerchantTradeNo}", szMerchantTradeNo);
                    }
                    //用戶資料增加 RealCoins
                    else if (!await _coinService.AddRealCoinsAsync(
                        customField1,
                        decimal.Parse(szTradeAmt),
                        CoinTransactionInfo.ForTopUp(
                            PaymentProvider.ECPay,
                            szMerchantTradeNo,
                            $"綠界交易編號 {szTradeNo}"),
                        CancellationToken.None))
                    {
                        _logger.LogError("付款通知找不到用戶，未加值。InvolverID: {InvolverID}, MerchantTradeNo: {MerchantTradeNo}", customField1, szMerchantTradeNo);
                    }
                }

            }
            // 回覆錯誤訊息。
            else
            {
                returnString = string.Format("0|{0}", string.Join("\\r\\n", enErrors));
            }

            //紀錄帳單與回應資訊
            try
            {
                _context.Payments.Add(
                new DataAccess.Models.StatisticalData.Payment
                {
                    InvolverID = customField1,
                    PaymentDate = szPaymentDate,
                    PaymentTime = ParseEcpayDate(szPaymentDate, nameof(DataAccess.Models.StatisticalData.Payment.PaymentDate), szMerchantTradeNo),
                    RtnMsg = szRtnMsg,
                    TradeAmt = int.Parse(szTradeAmt),
                    TradeDate = szTradeDate,
                    TradeTime = ParseEcpayDate(szTradeDate, nameof(DataAccess.Models.StatisticalData.Payment.TradeDate), szMerchantTradeNo),
                    TradeNo = szTradeNo,
                    ReturnString = returnString,
                    RequestBody = queryString,
                    MerchantTradeNo = szMerchantTradeNo,
                    RtnCode = int.Parse(szRtnCode),
                    SimulatePaid = int.Parse(szSimulatePaid)
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, ex.ToString());
                var now = DateTime.Now;
                _context.Payments.Add(
                new DataAccess.Models.StatisticalData.Payment
                {
                    // 固定格式，不隨伺服器文化設定輸出「下午」等字樣
                    PaymentDate = now.ToString(EcpayDateFormat, CultureInfo.InvariantCulture),
                    PaymentTime = now,
                    ReturnString = returnString,
                    RequestBody = queryString
                });
            }

            await _context.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);

            return Content(returnString);
        }

        /// <summary>
        /// 綠界回傳的日期格式
        /// </summary>
        private const string EcpayDateFormat = "yyyy/MM/dd HH:mm:ss";

        /// <summary>
        /// 解析綠界回傳的日期字串；格式不符時回傳 null，不讓付款回呼因日期格式失敗
        /// </summary>
        /// <param name="value">綠界回傳的日期字串</param>
        /// <param name="fieldName">欄位名稱（記錄用）</param>
        /// <param name="merchantTradeNo">特店交易編號（記錄用）</param>
        /// <returns>解析後的時間；空值或格式不符時為 null</returns>
        private DateTime? ParseEcpayDate(string value, string fieldName, string merchantTradeNo)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (DateTime.TryParseExact(value, EcpayDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var result))
            {
                return result;
            }

            _logger.LogWarning("綠界回傳的 {FieldName} 格式無法解析：{Value}，MerchantTradeNo: {MerchantTradeNo}", fieldName, value, merchantTradeNo);
            return null;
        }

        private async Task<string> GetRequestBodyAsync(HttpRequest request, CancellationToken cancellationToken)
        {
            string bodyString = "";
            request.EnableBuffering();
            request.Body.Seek(0, SeekOrigin.Begin);
            using (StreamReader reader = new StreamReader(request.Body, Encoding.UTF8, false, 1024, true))
            {
                bodyString = await reader.ReadToEndAsync(cancellationToken);
            }
            request.Body.Position = 0;
            return bodyString;
        }
    }
}