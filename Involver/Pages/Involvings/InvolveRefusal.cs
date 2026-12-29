using DataAccess.Models;

namespace Involver.Pages.Involvings;

/// <summary>
/// 不能 Involve 的原因
/// </summary>
public enum InvolveRefusal
{
    /// <summary>對象是登入者自己</summary>
    Self,

    /// <summary>創作者的帳號被封鎖：封鎖期間不撥款，讀者的錢送不到創作者手上</summary>
    CreatorBanned,
}

/// <summary>
/// 三個 Involve 頁（作品、文章、創作者）共用的判斷
/// </summary>
public static class InvolveRefusals
{
    /// <summary>
    /// 找出不能 Involve 的原因
    /// </summary>
    /// <param name="isSelf">對象是登入者自己</param>
    /// <param name="creator">收款的創作者；找不到對象時為 null</param>
    /// <returns>原因；可以 Involve 時為 null</returns>
    public static InvolveRefusal? Find(bool isSelf, Profile creator)
    {
        if (isSelf)
        {
            return InvolveRefusal.Self;
        }

        return creator?.Banned == true ? InvolveRefusal.CreatorBanned : null;
    }
}
