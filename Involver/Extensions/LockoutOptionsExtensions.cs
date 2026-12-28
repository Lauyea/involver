using Microsoft.AspNetCore.Identity;

namespace Involver.Extensions;

/// <summary>
/// Identity 鎖定設定的延伸方法
/// </summary>
public static class LockoutOptionsExtensions
{
    /// <summary>
    /// 給會員看的鎖定規則。登入、變更密碼與刪除帳號用同一段說明，次數與時間取自 Program.cs 的 Identity 設定
    /// </summary>
    /// <param name="lockout">鎖定設定</param>
    /// <returns>說明文字</returns>
    public static string ToRuleDescription(this LockoutOptions lockout)
    {
        return $"連續輸錯 {lockout.MaxFailedAccessAttempts} 次，帳號會鎖定 {lockout.DefaultLockoutTimeSpan.TotalMinutes:0} 分鐘；鎖定期間輸入正確的密碼也不能登入，請稍後再試。";
    }
}
