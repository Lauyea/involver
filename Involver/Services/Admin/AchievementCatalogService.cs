#nullable enable

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.AchievementModel;
using DataAccess.Models.Dashboard;

using Involver.Extensions;
using Involver.Models.ViewModels;
using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Admin;

/// <summary>
/// 後台的成就管理：列表、新增、修改、停發、刪除、頒發、撤回，以及 JSON 匯入匯出
/// </summary>
public interface IAchievementCatalogService
{
    /// <summary>
    /// 成就列表與擁有人數
    /// </summary>
    /// <param name="category">只看這個分類；null 時全部</param>
    /// <param name="status">發放狀態</param>
    /// <param name="search">搜尋名稱、代碼或說明</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>依排序與代碼排列的成就</returns>
    Task<List<AchievementAdminRow>> GetListAsync(AchievementCategory? category, AchievementStatusFilter status, string? search, CancellationToken cancellationToken = default);

    /// <summary>
    /// 新增成就
    /// </summary>
    /// <param name="definition">成就定義</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>新增的成就；驗證失敗時為 null 並附上錯誤</returns>
    Task<(Achievement? Achievement, IReadOnlyList<string> Errors)> CreateAsync(AchievementDefinition definition, CancellationToken cancellationToken = default);

    /// <summary>
    /// 修改成就（代碼不能修改）
    /// </summary>
    /// <param name="achievementId">成就 ID</param>
    /// <param name="definition">新的定義</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>錯誤訊息；成功時是空的</returns>
    Task<IReadOnlyList<string>> UpdateAsync(int achievementId, AchievementDefinition definition, CancellationToken cancellationToken = default);

    /// <summary>
    /// 停發或恢復發放
    /// </summary>
    /// <param name="achievementId">成就 ID</param>
    /// <param name="isActive">是否發放</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成就不存在時為 false</returns>
    Task<bool> SetActiveAsync(int achievementId, bool isActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// 刪除成就：沒有人擁有時才能刪除，否則只能停發
    /// </summary>
    /// <param name="achievementId">成就 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>錯誤訊息；成功時為 null</returns>
    Task<string?> DeleteAsync(int achievementId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 手動頒發成就並通知使用者
    /// </summary>
    /// <param name="achievementId">成就 ID</param>
    /// <param name="user">使用者 ID 或用戶名</param>
    /// <param name="withReward">是否發放虛擬 In 幣</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>錯誤訊息；成功時為 null</returns>
    Task<string?> GrantAsync(int achievementId, string user, bool withReward, CancellationToken cancellationToken = default);

    /// <summary>
    /// 撤回使用者的成就：保留紀錄並標記撤回時間，之後不再自動解鎖，管理者可以用頒發恢復。已發放的虛擬 In 幣不收回
    /// </summary>
    /// <param name="achievementId">成就 ID</param>
    /// <param name="profileId">使用者 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>使用者沒有這個成就時為 false</returns>
    Task<bool> RevokeAsync(int achievementId, string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 匯出全部成就為 JSON
    /// </summary>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>JSON 字串</returns>
    Task<string> ExportAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 預覽匯入：驗證每一筆，列出會新增、修改、不變的成就與錯誤。不寫入資料庫
    /// </summary>
    /// <param name="json">JSON 內容</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>預覽</returns>
    Task<AchievementImportPreview> PreviewImportAsync(string json, CancellationToken cancellationToken = default);

    /// <summary>
    /// 匯入：只有整個檔案都沒有錯誤時才寫入。檔案裡沒有的成就預設保持不變
    /// </summary>
    /// <param name="json">JSON 內容</param>
    /// <param name="removeMissing">刪除檔案裡沒有、也沒有人擁有的成就；有人擁有的改為停發</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>匯入結果；有錯誤時為 null 並附上預覽</returns>
    Task<(AchievementImportResult? Result, AchievementImportPreview Preview)> ImportAsync(string json, bool removeMissing, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public partial class AchievementCatalogService(
    ApplicationDbContext context,
    IAchievementService achievementService,
    INotificationSetter notificationSetter,
    IAdminAuditService auditService) : IAchievementCatalogService
{
    /// <summary>
    /// 稽核紀錄的對象類型
    /// </summary>
    public const string AuditTarget = "Achievement";

    /// <summary>
    /// 獎勵的上限，避免打錯字發出大量虛擬 In 幣
    /// </summary>
    public const decimal MaxReward = 10000;

    /// <summary>
    /// JSON 檔案的上限（字元數）
    /// </summary>
    public const int MaxJsonLength = 1_000_000;

    /// <summary>
    /// 只有一個值、達成就是 1 的指標：條件說明不顯示「≥ 1」
    /// </summary>
    private static readonly AchievementMetric[] FlagMetrics =
    [
        AchievementMetric.ProfileIntroduction,
        AchievementMetric.MonthlySponsor,
        AchievementMetric.Professional,
        AchievementMetric.BetaLogin,
        AchievementMetric.AprilFools,
    ];

    /// <summary>
    /// 匯出用的 JSON 設定：中文不跳脫，方便直接編輯
    /// </summary>
    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    /// <summary>
    /// 匯入用的 JSON 設定：大小寫不拘、允許註解與結尾逗號
    /// </summary>
    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>
    /// 條件說明，例如「發表的章節數 ≥ 30」
    /// </summary>
    /// <param name="metric">指標</param>
    /// <param name="threshold">門檻</param>
    /// <returns>條件說明</returns>
    public static string DescribeCondition(AchievementMetric metric, int threshold) =>
        metric == AchievementMetric.Manual || (FlagMetrics.Contains(metric) && threshold <= 1)
            ? metric.GetDisplayName()
            : $"{metric.GetDisplayName()} ≥ {threshold.ToString("N0", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 驗證成就定義並轉成列舉
    /// </summary>
    /// <param name="definition">成就定義</param>
    /// <returns>驗證通過時的值；失敗時為 null 並附上錯誤</returns>
    public static (AchievementValues? Values, List<string> Errors) Validate(AchievementDefinition definition)
    {
        List<string> errors = [];
        var code = definition.Code?.Trim() ?? string.Empty;
        var title = definition.Title?.Trim() ?? string.Empty;
        var description = string.IsNullOrWhiteSpace(definition.Description) ? null : definition.Description.Trim();
        var icon = string.IsNullOrWhiteSpace(definition.Icon) ? null : definition.Icon.Trim();

        if (!CodePattern().IsMatch(code))
        {
            errors.Add($"代碼必填，只能用英文字母與數字，最多 {Parameters.AchievementCodeLength} 字");
        }

        if (title.Length == 0 || title.Length > Parameters.AchievementCodeLength)
        {
            errors.Add($"名稱必填，最多 {Parameters.AchievementCodeLength} 字");
        }

        if (description?.Length > Parameters.AchievementContentLength)
        {
            errors.Add($"說明最多 {Parameters.AchievementContentLength} 字");
        }

        if (icon is not null && (icon.Length > Parameters.AchievementIconLength || !UnlockedAchievementItem.NormalizeIcon(icon).Equals(icon, StringComparison.Ordinal)))
        {
            errors.Add("圖示要是一個 Font Awesome 名稱，例如 fa-feather");
        }

        var category = ParseName<AchievementCategory>(definition.Category, "分類", errors);
        var tier = ParseName<AchievementTier>(definition.Tier, "等級", errors);
        var metric = ParseName<AchievementMetric>(definition.Metric, "條件", errors);

        var threshold = 0;
        if (metric is { } m && m != AchievementMetric.Manual)
        {
            if (definition.Threshold is not > 0)
            {
                errors.Add("門檻必填，要大於 0");
            }
            else
            {
                threshold = definition.Threshold.Value;
            }
        }

        if (definition.Reward is < 0 or > MaxReward)
        {
            errors.Add($"獎勵要在 0 到 {MaxReward:0} 之間，留空時依等級發放");
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        return (new AchievementValues(
            code,
            title,
            description,
            category!.Value,
            tier!.Value,
            definition.Reward,
            icon,
            metric!.Value,
            threshold,
            definition.IsHidden,
            definition.IsActive,
            definition.SortOrder), errors);
    }

    /// <inheritdoc />
    public async Task<List<AchievementAdminRow>> GetListAsync(AchievementCategory? category, AchievementStatusFilter status, string? search, CancellationToken cancellationToken = default)
    {
        var query = context.Achievements.AsQueryable();
        if (category is { } c)
        {
            query = query.Where(a => a.Category == c);
        }

        query = status switch
        {
            AchievementStatusFilter.Active => query.Where(a => a.IsActive),
            AchievementStatusFilter.Inactive => query.Where(a => !a.IsActive),
            _ => query,
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();
            query = query.Where(a => a.Title.Contains(keyword) || a.Code.Contains(keyword) || (a.Content != null && a.Content.Contains(keyword)));
        }

        var rows = await query
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Code)
            .Select(a => new { Achievement = a, Owners = a.ProfileAchievements!.Count })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows.Select(r => new AchievementAdminRow(r.Achievement, r.Owners)).ToList();
    }

    /// <inheritdoc />
    public async Task<(Achievement? Achievement, IReadOnlyList<string> Errors)> CreateAsync(AchievementDefinition definition, CancellationToken cancellationToken = default)
    {
        var (values, errors) = Validate(definition);
        if (values is null)
        {
            return (null, errors);
        }

        if (await context.Achievements.AnyAsync(a => a.Code == values.Code, cancellationToken))
        {
            return (null, [$"代碼 {values.Code} 已經有人使用"]);
        }

        var achievement = new Achievement { Code = values.Code, Title = values.Title };
        values.ApplyTo(achievement);
        achievement.CreatedAt = DateTime.Now;
        achievement.UpdatedAt = achievement.CreatedAt;
        context.Achievements.Add(achievement);
        await context.SaveChangesAsync(cancellationToken);

        await auditService.AddAsync(AdminAuditAction.AchievementCreated, AuditTarget, achievement.AchievementID.ToString(), after: Summarize(values), cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return (achievement, []);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> UpdateAsync(int achievementId, AchievementDefinition definition, CancellationToken cancellationToken = default)
    {
        var achievement = await context.Achievements.FirstOrDefaultAsync(a => a.AchievementID == achievementId, cancellationToken);
        if (achievement is null)
        {
            return ["找不到這個成就"];
        }

        // 代碼建立後不能修改，以資料庫的值為準
        definition.Code = achievement.Code;
        var (values, errors) = Validate(definition);
        if (values is null)
        {
            return errors;
        }

        var changes = Diff(achievement, values);
        if (changes.Count == 0)
        {
            return [];
        }

        values.ApplyTo(achievement);
        achievement.UpdatedAt = DateTime.Now;
        await auditService.AddAsync(AdminAuditAction.AchievementUpdated, AuditTarget, achievement.AchievementID.ToString(), before: achievement.Code, after: string.Join("；", changes), cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <inheritdoc />
    public async Task<bool> SetActiveAsync(int achievementId, bool isActive, CancellationToken cancellationToken = default)
    {
        var achievement = await context.Achievements.FirstOrDefaultAsync(a => a.AchievementID == achievementId, cancellationToken);
        if (achievement is null)
        {
            return false;
        }

        if (achievement.IsActive == isActive)
        {
            return true;
        }

        achievement.IsActive = isActive;
        achievement.UpdatedAt = DateTime.Now;
        await auditService.AddAsync(AdminAuditAction.AchievementUpdated, AuditTarget, achievement.AchievementID.ToString(), before: achievement.Code, after: isActive ? "恢復發放" : "停發", cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<string?> DeleteAsync(int achievementId, CancellationToken cancellationToken = default)
    {
        var achievement = await context.Achievements.FirstOrDefaultAsync(a => a.AchievementID == achievementId, cancellationToken);
        if (achievement is null)
        {
            return "找不到這個成就";
        }

        // 只剩撤回的紀錄時可以刪除，撤回的紀錄會跟著外鍵一起刪除：成就不在了，也不會再解鎖
        if (await context.Set<ProfileAchievement>().AnyAsync(pa => pa.AchievementID == achievementId, cancellationToken))
        {
            return "已經有人擁有這個成就，不能刪除，只能停發";
        }

        context.Achievements.Remove(achievement);
        await auditService.AddAsync(AdminAuditAction.AchievementDeleted, AuditTarget, achievementId.ToString(), before: $"{achievement.Code}（{achievement.Title}）", cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <inheritdoc />
    public async Task<string?> GrantAsync(int achievementId, string user, bool withReward, CancellationToken cancellationToken = default)
    {
        var key = user?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return "請輸入使用者 ID 或用戶名";
        }

        var profileId = await context.Profiles
            .Where(p => p.ProfileID == key || p.UserName == key)
            .Select(p => p.ProfileID)
            .FirstOrDefaultAsync(cancellationToken);
        if (profileId is null)
        {
            return $"找不到使用者「{key}」";
        }

        var achievement = await context.Achievements
            .Where(a => a.AchievementID == achievementId)
            .Select(a => new { a.Code })
            .FirstOrDefaultAsync(cancellationToken);
        if (achievement is null)
        {
            return "找不到這個成就";
        }

        var toast = await achievementService.GrantAsync(profileId, achievementId, withReward, cancellationToken);
        if (toast is null)
        {
            return "這位使用者已經有這個成就";
        }

        await notificationSetter.ForAchievementsAsync(profileId, [toast], cancellationToken);
        await auditService.AddAsync(AdminAuditAction.AchievementGranted, AuditTarget, achievementId.ToString(), before: achievement.Code, after: $"頒發給 {profileId}，{(withReward ? $"發放 {toast.Award:0} 虛擬 In 幣" : "不發幣")}", cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <inheritdoc />
    public async Task<bool> RevokeAsync(int achievementId, string profileId, CancellationToken cancellationToken = default)
    {
        var owned = await context.Set<ProfileAchievement>()
            .Where(pa => pa.AchievementID == achievementId && pa.ProfileID == profileId)
            .Select(pa => new { pa.Achievement!.Code, pa.RewardedCoins })
            .FirstOrDefaultAsync(cancellationToken);
        if (owned is null)
        {
            return false;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var revoked = await context.Set<ProfileAchievement>()
            .Where(pa => pa.AchievementID == achievementId && pa.ProfileID == profileId)
            .ExecuteUpdateAsync(s => s.SetProperty(pa => pa.RevokedAt, DateTime.UtcNow), cancellationToken);
        if (revoked == 0)
        {
            return false;
        }

        await auditService.AddAsync(AdminAuditAction.AchievementRevoked, AuditTarget, achievementId.ToString(), before: $"{owned.Code}：{profileId}（當時發放 {owned.RewardedCoins:0}）", after: "撤回，不再自動解鎖，虛擬 In 幣不收回", cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<string> ExportAsync(CancellationToken cancellationToken = default)
    {
        var achievements = await context.Achievements
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Code)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var file = new AchievementFile { Achievements = achievements.Select(AchievementDefinition.From).ToList() };
        return JsonSerializer.Serialize(file, ExportOptions);
    }

    /// <inheritdoc />
    public async Task<AchievementImportPreview> PreviewImportAsync(string json, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AchievementImportPreview { FileError = "檔案是空的" };
        }

        if (json.Length > MaxJsonLength)
        {
            return new AchievementImportPreview { FileError = "檔案太大" };
        }

        AchievementFile? file;
        try
        {
            file = JsonSerializer.Deserialize<AchievementFile>(json, ImportOptions);
        }
        catch (JsonException ex)
        {
            var line = ex.LineNumber is { } n ? $"（第 {n + 1} 行）" : string.Empty;
            return new AchievementImportPreview { FileError = $"JSON 格式錯誤{line}" };
        }

        // "achievements": null 時反序列化結果是 null，不是預設的空清單
        if (file?.Achievements is not { Count: > 0 })
        {
            return new AchievementImportPreview { FileError = "檔案裡沒有任何成就" };
        }

        if (file.Version != AchievementFile.CurrentVersion)
        {
            return new AchievementImportPreview { FileError = $"不支援的格式版本 {file.Version}" };
        }

        var existing = await context.Achievements
            .AsNoTracking()
            .ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);

        var preview = new AchievementImportPreview();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < file.Achievements.Count; i++)
        {
            var definition = file.Achievements[i] ?? new AchievementDefinition();
            var (values, errors) = Validate(definition);
            var code = definition.Code?.Trim();
            if (!string.IsNullOrEmpty(code) && !seen.Add(code))
            {
                errors.Add("代碼在檔案裡重複");
            }

            if (values is null || errors.Count > 0)
            {
                preview.Errors.Add(new AchievementImportError(i + 1, code, errors));
                continue;
            }

            if (!existing.TryGetValue(values.Code, out var current))
            {
                preview.Created.Add(values);
                preview.Valid.Add(values);
                continue;
            }

            // 代碼大小寫以資料庫為準
            values = values with { Code = current.Code };
            preview.Valid.Add(values);
            var changes = Diff(current, values);
            if (changes.Count == 0)
            {
                preview.UnchangedCount++;
            }
            else
            {
                preview.Updated.Add(new AchievementImportChange(values.Code, values.Title, changes));
            }
        }

        preview.MissingCodes.AddRange(existing.Keys.Where(k => !seen.Contains(k)).Order(StringComparer.OrdinalIgnoreCase));
        return preview;
    }

    /// <inheritdoc />
    public async Task<(AchievementImportResult? Result, AchievementImportPreview Preview)> ImportAsync(string json, bool removeMissing, CancellationToken cancellationToken = default)
    {
        var preview = await PreviewImportAsync(json, cancellationToken);
        if (!preview.CanImport)
        {
            return (null, preview);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTime.Now;
        var existing = await context.Achievements.ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, cancellationToken);
        var updatedCodes = preview.Updated.Select(u => u.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var values in preview.Valid)
        {
            if (existing.TryGetValue(values.Code, out var achievement))
            {
                if (updatedCodes.Contains(values.Code))
                {
                    values.ApplyTo(achievement);
                    achievement.UpdatedAt = now;
                }

                continue;
            }

            achievement = new Achievement { Code = values.Code, Title = values.Title, CreatedAt = now, UpdatedAt = now };
            values.ApplyTo(achievement);
            context.Achievements.Add(achievement);
        }

        int deleted = 0, deactivated = 0;
        if (removeMissing && preview.MissingCodes.Count > 0)
        {
            var missing = preview.MissingCodes.Select(c => existing[c]).ToList();
            var missingIds = missing.Select(a => a.AchievementID).ToList();
            var ownedIds = await context.Set<ProfileAchievement>()
                .Where(pa => missingIds.Contains(pa.AchievementID))
                .Select(pa => pa.AchievementID)
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var achievement in missing)
            {
                if (ownedIds.Contains(achievement.AchievementID))
                {
                    if (achievement.IsActive)
                    {
                        achievement.IsActive = false;
                        achievement.UpdatedAt = now;
                        deactivated++;
                    }
                }
                else
                {
                    context.Achievements.Remove(achievement);
                    deleted++;
                }
            }
        }

        var result = new AchievementImportResult(preview.Created.Count, preview.Updated.Count, deleted, deactivated);
        await auditService.AddAsync(
            AdminAuditAction.AchievementsImported,
            AuditTarget,
            null,
            after: $"新增 {result.Created}、修改 {result.Updated}、不變 {preview.UnchangedCount}、刪除 {result.Deleted}、停發 {result.Deactivated}",
            cancellationToken: cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (result, preview);
    }

    /// <summary>
    /// 比對成就與新定義，列出變更的欄位
    /// </summary>
    /// <param name="current">目前的成就</param>
    /// <param name="values">新的定義</param>
    /// <returns>例如「門檻：10 → 20」</returns>
    public static List<string> Diff(Achievement current, AchievementValues values)
    {
        List<string> changes = [];
        void Compare<T>(string field, T before, T after)
        {
            if (!EqualityComparer<T>.Default.Equals(before, after))
            {
                changes.Add($"{field}：{Show(before)} → {Show(after)}");
            }
        }

        Compare("名稱", current.Title, values.Title);
        Compare("說明", NullIfEmpty(current.Content), values.Description);
        Compare("分類", current.Category, values.Category);
        Compare("等級", current.Tier, values.Tier);
        Compare("獎勵", current.Reward, values.Reward);
        Compare("圖示", NullIfEmpty(current.Icon), values.Icon);
        Compare("條件", current.Metric, values.Metric);
        Compare("門檻", current.Metric == AchievementMetric.Manual ? 0 : current.Threshold, values.Threshold);
        Compare("隱藏", current.IsHidden, values.IsHidden);
        Compare("發放", current.IsActive, values.IsActive);
        Compare("排序", current.SortOrder, values.SortOrder);
        return changes;
    }

    /// <summary>
    /// 稽核紀錄用的成就摘要
    /// </summary>
    private static string Summarize(AchievementValues values) =>
        $"{values.Code}（{values.Title}）{values.Tier.GetDisplayName()}，{DescribeCondition(values.Metric, values.Threshold)}{(values.IsActive ? string.Empty : "，停發")}";

    /// <summary>
    /// 顯示差異用的文字
    /// </summary>
    private static string Show<T>(T value) => value switch
    {
        null => "（空）",
        bool b => b ? "是" : "否",
        decimal d => d.ToString("0.##", CultureInfo.InvariantCulture),
        Enum e => e.GetDisplayName(),
        _ => value.ToString() ?? string.Empty,
    };

    /// <summary>
    /// 空字串視為 null，比對時「沒有說明」與「空白說明」相同
    /// </summary>
    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// 解析列舉名稱；不認得的值（包含數字）加入錯誤
    /// </summary>
    private static TEnum? ParseName<TEnum>(string? value, string field, List<string> errors) where TEnum : struct, Enum
    {
        var name = value?.Trim();
        if (!string.IsNullOrEmpty(name)
            && !name.Contains(',')
            && !int.TryParse(name, out _)
            && Enum.TryParse<TEnum>(name, ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        errors.Add($"{field}「{name}」不是可用的值");
        return null;
    }

    /// <summary>
    /// 成就代碼：英文字母與數字
    /// </summary>
    [GeneratedRegex("^[A-Za-z0-9]{1,32}$")]
    private static partial Regex CodePattern();
}
