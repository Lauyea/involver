namespace Involver.Common;

/// <summary>
/// 被封鎖的會員也可以使用。標在 controller、action、PageModel 或 PageModel 的 handler 方法上；
/// 沒有標的寫入請求由 <see cref="BannedMemberFilter"/> 擋下。
/// 只用在帳號安全、處理自己的資料、只會減少影響的操作，或唯讀的 POST
/// </summary>
/// <param name="reason">為什麼要放行，寫給之後維護的人看</param>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowBannedMemberAttribute(string reason) : Attribute
{
    /// <summary>
    /// 為什麼要放行
    /// </summary>
    public string Reason { get; } = reason;
}
