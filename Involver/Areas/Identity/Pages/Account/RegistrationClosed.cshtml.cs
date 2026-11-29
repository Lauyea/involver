using Involver.Services;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Involver.Areas.Identity.Pages.Account;

/// <summary>
/// 暫停開放註冊時顯示的說明頁。註冊頁與外部登入建立新帳號時會導到這裡。
/// </summary>
[AllowAnonymous]
public class RegistrationClosedModel : PageModel
{
    private readonly IConfiguration _configuration;

    /// <summary>
    /// 建立暫停註冊說明頁的 PageModel。
    /// </summary>
    /// <param name="configuration">網站設定，用來讀取是否開放註冊</param>
    public RegistrationClosedModel(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// 已經重新開放註冊時，直接導回註冊頁。
    /// </summary>
    /// <returns>說明頁，或導向註冊頁</returns>
    public IActionResult OnGet()
    {
        if (RegistrationSettings.IsOpen(_configuration))
        {
            return RedirectToPage("./Register");
        }

        return Page();
    }
}
