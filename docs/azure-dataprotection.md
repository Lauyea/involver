# Data Protection 金鑰與 Key Vault

ASP.NET Core 用 Data Protection 金鑰加密並簽章交給瀏覽器保管的資料：登入 cookie、表單的 Antiforgery token、TempData。這份文件記錄金鑰存在哪裡、怎麼保護，以及 Azure 上的設定。網站和 Azure 都不會讀這份文件。

在 Portal 改了設定，請同步更新這份文件與 `docs/azure-dataprotection.ps1`。

## 運作方式

```
網站產生 Data Protection 金鑰（每 90 天輪替）
  → 用 Key Vault 的 RSA Key 加密（wrapKey，私鑰不會離開 Key Vault）
  → 存進資料庫的 DataProtectionKeys 資料表
網站啟動或每 24 小時重新讀取
  → 從資料庫讀出 → 請 Key Vault 解密（unwrapKey）→ 放在記憶體
```

- **存在資料庫**：容器重新部署後新容器讀回同一把金鑰，使用者不會被登出，部署前打開的表單也能送出。以前金鑰存在容器的檔案系統，每次部署都會換新。
- **用 Key Vault 加密**：只拿到資料庫（例如備份外流）的人解不開金鑰，也就無法偽造登入 cookie。
- **舊金鑰不刪除**：輪替後舊金鑰仍保留，用來解開舊的 cookie。一年大約新增 4 筆，每筆約 1 KB，不需要清理。

程式在 `Involver/Extensions/InvolverDataProtectionExtensions.cs`。

## 設定

| 項目 | 值 |
|---|---|
| Key Vault | `InvolverKeys`（網站讀設定用的同一個，RBAC 模式） |
| RSA Key | `dataprotection`：RSA 2048、software-protected、只允許 `wrapKey`／`unwrapKey`、不設到期 |
| 網站的角色 | 網站的系統指派識別：**Key Vault Crypto Service Encryption User**，範圍只限 Key `dataprotection` |
| 網站設定 | `DataProtection__KeyVaultKeyUri` = `https://involverkeys.vault.azure.net/keys/dataprotection`（不帶版本） |
| Key Vault 保護 | soft-delete（保留 90 天）與 purge protection |
| 應用程式名稱 | 程式固定為 `Involver`（`SetApplicationName`），改了會讀不到舊金鑰 |

- **Crypto Service Encryption User** 只有讀取 Key、`wrapKey`、`unwrapKey` 三個權限，剛好是網站需要的。ASP.NET Core 文件寫的 Crypto User 還多了 encrypt、decrypt、sign。
- **不帶版本的網址**：Key 產生新版本（手動或自動輪替）後，網站用新版本加密新的金鑰；每筆金鑰會記住當初用的版本，所以舊版本不能停用或刪除。
- **沒有設定 `DataProtection__KeyVaultKeyUri` 時**（本機開發），金鑰存在資料庫但不加密，啟動時框架會記一筆「No XML encryptor configured」的 Warning。
- **網址格式錯誤時**（不是 https 的完整網址），網站啟動就會失敗，不會等到產生金鑰時才發現。

## 用 PowerShell 設定

```powershell
Connect-AzAccount
./docs/azure-dataprotection.ps1 -Phase Check -ResourceGroupName <rg> -WebAppName <web> -KeyVaultName <vault>
./docs/azure-dataprotection.ps1 -Phase Setup -ResourceGroupName <rg> -WebAppName <web> -KeyVaultName <vault> -WhatIf
./docs/azure-dataprotection.ps1 -Phase Setup -ResourceGroupName <rg> -WebAppName <web> -KeyVaultName <vault>
```

- `Check` 只讀取：權限模式與殘留的存取原則、soft-delete 與 purge protection、網站的身分與角色、你自己的角色、RSA Key、網站設定，最後列出要處理的事。
- `Setup` 依序建立 RSA Key、指派網站的角色、設定 `DataProtection__KeyVaultKeyUri`（網站會重新啟動）、開啟 purge protection（會再詢問一次）、刪除殘留的存取原則。已經完成的步驟會略過，可以重跑。
- 需要的模組：`Install-Module Az.Accounts, Az.KeyVault, Az.Resources, Az.Websites -Scope CurrentUser`

## 部署順序

1. 執行 `Setup`。
2. 等 5～10 分鐘，讓角色指派生效。
3. 部署網站（第一次加入 `DataProtectionKeys` 資料表時要勾 `run_migration`）。
4. 確認金鑰有加密（見下一節）。

先設定再部署，網站第一次產生的金鑰就是加密過的。程式部署了但還沒設定 `DataProtection__KeyVaultKeyUri` 也能運作，只是金鑰不加密；之後補設定，網站會用 Key Vault 加密新的金鑰，舊的未加密金鑰要等過期（90 天）後才不再使用。

## 確認

在正式資料庫查詢：

```sql
SELECT Id, FriendlyName,
       CASE WHEN Xml LIKE N'%AzureKeyVaultXmlDecryptor%' THEN N'已加密' ELSE N'未加密' END AS 狀態
FROM DataProtectionKeys
ORDER BY Id;
```

加密過的金鑰，`Xml` 裡會有 `encryptedSecret` 和 `AzureKeyVaultXmlDecryptor`，看不到 `<masterKey>` 的明文。

部署後重啟一次網站（或再部署一次），登入狀態仍然有效，就表示資料庫與 Key Vault 都正常。

## 出問題時

| 現象 | 可能原因 | 處理 |
|---|---|---|
| 部署後所有人被登出、表單送出 400，Log 有 `403 Forbidden` 或 `unwrapKey` | 網站沒有 Key 的角色，或角色還沒生效 | 執行 `Check` 確認角色；剛指派的話等幾分鐘後重新啟動網站 |
| Log 有 `KeyNotFound` 或 `Key is disabled` | RSA Key 被刪除或停用 | 停用：在 Portal 重新啟用。刪除：在 soft-delete 保留期內用 `Undo-AzKeyVaultKeyRemoval -VaultName <vault> -Name dataprotection` 復原 |
| 網站啟動失敗，訊息提到 `DataProtection:KeyVaultKeyUri` | 網址格式錯誤 | 改成 `https://<vault>.vault.azure.net/keys/<name>` |
| RSA Key 已經永久清除、無法復原 | — | 刪除 `DataProtectionKeys` 的所有資料列後重新啟動網站，網站會產生新的金鑰；所有人會被登出一次。purge protection 就是為了避免這種情況 |

不要刪除或停用 RSA Key 的舊版本：用舊版本加密的金鑰會解不開。
