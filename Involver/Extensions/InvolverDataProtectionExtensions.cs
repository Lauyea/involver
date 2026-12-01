using Azure.Core;
using Azure.Identity;

using DataAccess.Data;

using Microsoft.AspNetCore.DataProtection;

namespace Involver.Extensions;

/// <summary>
/// Data Protection（Antiforgery、登入 cookie、TempData 加密用）的設定
/// </summary>
public static class InvolverDataProtectionExtensions
{
    /// <summary>
    /// Key Vault RSA Key 的網址設定（App Service 的應用程式設定是 DataProtection__KeyVaultKeyUri）
    /// </summary>
    public const string KeyVaultKeyUriSetting = "DataProtection:KeyVaultKeyUri";

    /// <summary>
    /// 金鑰存在資料庫的應用程式名稱；改了會讀不到舊金鑰
    /// </summary>
    public const string ApplicationName = "Involver";

    /// <summary>
    /// 金鑰存在資料庫（容器重新部署後舊的 cookie 與表單仍然有效）。
    /// 有設定 <see cref="KeyVaultKeyUriSetting"/> 時，再用 Key Vault 的 RSA Key 加密，只拿到資料庫的人解不開；
    /// 沒有設定時（本機開發）金鑰不加密。Azure 上的設定見 docs/azure-dataprotection.md
    /// </summary>
    /// <param name="services">服務</param>
    /// <param name="configuration">設定</param>
    /// <param name="credential">存取 Key Vault 的身分；null 時用 <see cref="DefaultAzureCredential"/></param>
    /// <returns>Data Protection 設定</returns>
    /// <exception cref="InvalidOperationException">Key Vault 網址的格式不正確</exception>
    public static IDataProtectionBuilder AddInvolverDataProtection(
        this IServiceCollection services,
        IConfiguration configuration,
        TokenCredential credential = null)
    {
        // 固定 ApplicationName：預設值是內容根目錄的路徑，容器路徑改變時會讀不到舊金鑰
        var builder = services.AddDataProtection()
            .SetApplicationName(ApplicationName)
            .PersistKeysToDbContext<ApplicationDbContext>();

        var keyUri = configuration[KeyVaultKeyUriSetting];
        if (string.IsNullOrWhiteSpace(keyUri))
        {
            return builder;
        }

        // 設定錯了要在啟動時就失敗，不能等到第一次產生金鑰才發現（那時已經有使用者送出表單）
        if (!Uri.TryCreate(keyUri.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"{KeyVaultKeyUriSetting} 必須是 Key Vault Key 的 https 網址，例如 https://<vault>.vault.azure.net/keys/dataprotection。");
        }

        // 用不帶版本的網址：Key 輪替後用新版本加密，舊版本仍可解密已經存在的金鑰
        return builder.ProtectKeysWithAzureKeyVault(uri, credential ?? new DefaultAzureCredential());
    }
}
