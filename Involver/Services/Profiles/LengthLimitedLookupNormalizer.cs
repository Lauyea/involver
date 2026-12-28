#nullable enable

using DataAccess.Common;

using Microsoft.AspNetCore.Identity;

namespace Involver.Services.Profiles;

/// <summary>
/// Identity 查詢用戶名、Email 與角色名稱時的格式統一。
/// 長度在 <see cref="Parameters.AccountLookupMaxLength"/> 以內時和 Identity 的預設相同；超過時不處理，直接當成查不到。
/// 所有經過 UserManager、RoleManager 的查詢都會用到，頁面沒有檢查長度時也有上限
/// </summary>
public sealed class LengthLimitedLookupNormalizer : ILookupNormalizer
{
    /// <summary>
    /// 輸入超過上限時的查詢值。用戶名不能有空白與角括號，Email 一定有 @，所以不會對到任何帳號。
    /// 不用 null 或空字串：沒有填 Email 的帳號可能存成這兩種值
    /// </summary>
    public const string TooLongKey = "<INPUT TOO LONG>";

    private readonly UpperInvariantLookupNormalizer _inner = new();

    /// <inheritdoc />
    public string? NormalizeName(string? name) => IsTooLong(name) ? TooLongKey : _inner.NormalizeName(name);

    /// <inheritdoc />
    public string? NormalizeEmail(string? email) => IsTooLong(email) ? TooLongKey : _inner.NormalizeEmail(email);

    /// <summary>
    /// 是否超過資料表欄位的長度；超過的不可能是現有的帳號
    /// </summary>
    /// <param name="key">用戶名、Email 或角色名稱</param>
    /// <returns>超過時為 true</returns>
    private static bool IsTooLong(string? key) => key?.Length > Parameters.AccountLookupMaxLength;
}
