using DataAccess.Common;

namespace Involver.Common;

/// <summary>
/// 可見度設定不能存檔時的說明，新增與編輯作品共用（Issue #396）
/// </summary>
public static class NovelAccessMessages
{
    /// <summary>
    /// 私人房間不能設成付費限定
    /// </summary>
    public const string PrivatePrimeRead = "私人房間不能設成付費限定，請取消其中一項。";

    /// <summary>
    /// 進行中的私人房間已經達到上限
    /// </summary>
    public static readonly string TooManyPrivateNovels =
        $"你已經有 {Parameters.MaxActivePrivateNovels} 個進行中的私人房間。把其中一個標記完結或改成公開，就能再開新的。";
}
