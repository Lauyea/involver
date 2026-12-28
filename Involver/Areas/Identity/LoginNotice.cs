namespace Involver.Areas.Identity;

/// <summary>
/// 把會員登出並導回登入頁的原因。用網址參數帶到登入頁：還沒有同意 cookie 的瀏覽器收不到 TempData
/// </summary>
public enum LoginNotice
{
    /// <summary>
    /// 登入狀態已經失效
    /// </summary>
    SignInExpired,

    /// <summary>
    /// 帳號目前鎖定中
    /// </summary>
    LockedOut,
}
