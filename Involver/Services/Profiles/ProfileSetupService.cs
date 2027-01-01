using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.StatisticalData;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services.Profiles;

/// <summary>
/// Email 驗證完成後，為帳號建立 Profile 並發註冊獎勵。
/// </summary>
public interface IProfileSetupService
{
    /// <summary>
    /// 帳號還沒有 Profile 時建立 Profile，並發 <see cref="ProfileSetupService.SignUpBonus"/> 虛擬 In 幣；已經有 Profile 時不做任何事。
    /// 驗證連結被點兩次、外部登入註冊都會呼叫，所以不能重複建立或重複發獎勵。
    /// 建立失敗時丟出例外，由呼叫端記錄並告訴使用者
    /// </summary>
    /// <param name="user">已完成 Email 驗證的帳號</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>這次有建立 Profile 時為 <c>true</c>；之前或另一個請求已經建立時為 <c>false</c></returns>
    Task<bool> EnsureProfileAsync(InvolverUser user, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫</param>
/// <param name="coinService">發註冊獎勵（才會留下流水帳）</param>
/// <param name="logger">記錄同時建立 Profile 的衝突</param>
public class ProfileSetupService(
    ApplicationDbContext context,
    ICoinService coinService,
    ILogger<ProfileSetupService> logger) : IProfileSetupService
{
    /// <summary>
    /// 註冊獎勵的虛擬 In 幣。
    /// </summary>
    public const decimal SignUpBonus = 300;

    /// <inheritdoc />
    public async Task<bool> EnsureProfileAsync(InvolverUser user, CancellationToken cancellationToken = default)
    {
        if (await context.Profiles.AnyAsync(p => p.ProfileID == user.Id, cancellationToken))
        {
            return false;
        }

        var profile = new Profile
        {
            ProfileID = user.Id,
            UserName = user.UserName,
            RealCoins = 0,
            VirtualCoins = 0,
            EnrollmentDate = DateTime.Now,
            LastTimeLogin = DateTime.Now,
            Professional = false,
            Prime = false,
            Banned = false,
            Missions = new Missions { ProfileID = user.Id },
            Achievements = [],
            // 外部登入（沒有密碼）的帳號，用戶名是從 Email 自動產生的，可以改一次
            CanChangeUserName = user.PasswordHash == null,
        };

        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            context.Profiles.Add(profile);
            await context.SaveChangesAsync(cancellationToken);

            await coinService.AddVirtualCoinsAsync(
                profile.ProfileID,
                SignUpBonus,
                new CoinTransactionInfo(CoinTransactionType.SignUpBonus, Note: "註冊獎勵"),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex)
        {
            // 只移除這次加入的實體，不影響同一個 request 裡 UserManager 追蹤的帳號
            context.Entry(profile.Missions).State = EntityState.Detached;
            context.Entry(profile).State = EntityState.Detached;

            // 驗證連結幾乎同時被點兩次時，另一個 request 已經建立了 Profile。
            // 用查詢確認，不看資料庫的錯誤代碼：用戶名和別人重複也是唯一鍵衝突，但這個帳號還是沒有 Profile
            if (!await context.Profiles.AnyAsync(p => p.ProfileID == user.Id, cancellationToken))
            {
                throw;
            }

            logger.LogInformation(ex, "Profile for user {UserId} was already created by another request.", user.Id);
            return false;
        }
    }
}
