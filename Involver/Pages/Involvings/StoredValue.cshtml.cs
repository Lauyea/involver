using System.ComponentModel.DataAnnotations;
using System.Web;

using DataAccess.Data;

using Involver.Common;
using Involver.Services;
using Involver.Services.ECPay;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Involver.Pages.Involvings;

[AllowAnonymous]
public class StoredValueModel(
ApplicationDbContext context,
IAuthorizationService authorizationService,
UserManager<InvolverUser> userManager,
IHttpClientFactory clientFactory,
IConfiguration configuration,
IAchievementService achievementService) : DI_BasePageModel(context, authorizationService, userManager, achievementService)
{
    public IConfiguration Configuration { get; } = configuration;

    public IActionResult OnGet()
    {
        return Page();
    }

    [BindProperty]
    [Display(Name = "數量")]
    [Range(1, 100, ErrorMessage = "大小只能介於0到100之間")]
    public int Quantity { get; set; }
    [BindProperty]
    public string UserID { get; set; }

    // To protect from overposting attacks, please enable the specific properties you want to bind to, for
    // more details see https://aka.ms/RazorPagesCRUD.
    public IActionResult OnPostAsync()
    {
        // 按鈕只在前端停用，直接送出 POST 仍會進到這裡，伺服器端也要擋下
        if (!Configuration.GetValue<bool>("ECPay:Enabled"))
        {
            ModelState.AddModelError(string.Empty, "站內儲值目前暫停。");
            return Page();
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        UserID = UserManager.GetUserId(User);

        if (UserID == null)
        {
            return Challenge();
        }

        var client = clientFactory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Content-Type", "application/x-www-form-urlencoded");

        //### 建立Service
        CommonService commonService = new CommonService();

        //### 組合檢查碼
        string postUrl = "https://payment.ecpay.com.tw/Cashier/AioCheckOut/V5";
        string merchantId = "3216093";
        string hashKey = Configuration["ECPay:HashKey"];
        string hashIv = Configuration["ECPay:HashIV"];

        SortedDictionary<string, string> postCollection = new SortedDictionary<string, string>();
        postCollection.Add("MerchantID", merchantId);
        postCollection.Add("MerchantTradeNo", DateTime.Now.ToString("yyyyMMddHHmmss"));//廠商訂單編號
        postCollection.Add("MerchantTradeDate", DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss"));//廠商訂單日期
        postCollection.Add("PaymentType", "aio");//固定帶aio
        postCollection.Add("TotalAmount", (Quantity * 150).ToString());
        postCollection.Add("TradeDesc", "交易描述:Involver的ECPay訂單");
        postCollection.Add("ItemName", "Involver實體In幣");
        postCollection.Add("ReturnURL", "https://involver.tw/api/CheckOutFeedback");//廠商通知付款結果API
        postCollection.Add("ChoosePayment", "ALL");//選擇預設付款方式   
        postCollection.Add("OrderResultURL", ""); //導回頁面
        postCollection.Add("EncryptType", "1");//固定
        postCollection.Add("StoreID", ""); //特店旗下店舖代號
        postCollection.Add("CustomField1", UserID); //會員ID

        //壓碼
        string str = string.Empty;
        string str_pre = string.Empty;
        foreach (var item in postCollection)
        {
            str += string.Format("&{0}={1}", item.Key, item.Value);
        }

        str_pre += string.Format("HashKey={0}" + str + "&HashIV={1}", hashKey, hashIv);

        string urlEncodeStrPost = HttpUtility.UrlEncode(str_pre);
        string loweredStrPost = urlEncodeStrPost.ToLower();
        string sCheckMacValue = commonService.GetSHA256(loweredStrPost);
        postCollection.Add("CheckMacValue", sCheckMacValue);

        //### Form Post To ECPay
        string parameterString = string.Join("&", postCollection.Select(p => p.Key + "=" + p.Value));

        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.Append("<html><body>").AppendLine();
        sb.Append("<form name='ECPayAIO'  id='ECPayAIO' action='" + postUrl + "' method='POST'>").AppendLine();
        foreach (var aa in postCollection)
        {
            sb.Append("<input type='hidden' name='" + aa.Key + "' value='" + aa.Value + "'>").AppendLine();
        }

        sb.Append("</form>").AppendLine();
        sb.Append("<script> var theForm = document.forms['ECPayAIO'];  if (!theForm) { theForm = document.ECPayAIO; } theForm.submit(); </script>").AppendLine();
        sb.Append("<html><body>").AppendLine();

        TempData["PostForm"] = sb.ToString();

        //use http client
        //var formData = new FormUrlEncodedContent(postCollection);

        //using var response = await client.PostAsync(postUrl, formData);

        //if (response.IsSuccessStatusCode)
        //{
        //    using var responseStream = await response.Content.ReadAsStreamAsync();
        //    string TempStr = await response.Content.ReadAsStringAsync();
        //    TempData["PostForm"] = await response.Content.ReadAsStringAsync();
        //}
        //else
        //{

        //}

        return Page();
    }
}