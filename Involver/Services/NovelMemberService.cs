using System.Security.Cryptography;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models;
using DataAccess.Models.NovelModel;

using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 作品的成員與邀請連結（Issue #396）。成員能看私人房間，也能在限制只有成員能發言的作品裡發言；
/// 看不看得到、能不能發言的判斷在 <see cref="DataAccess.Services.ContentVisibility"/>，這裡只管名單
/// </summary>
public interface INovelMemberService
{
    /// <summary>
    /// 作者的成員管理頁
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成員與邀請連結；不是自己的小說時為 null</returns>
    Task<NovelMemberPageData> GetPageAsync(string ownerId, int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 產生新的邀請連結；原本有的話，舊連結失效
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有產生時為 true；不是自己的小說時為 false</returns>
    Task<bool> ResetInviteAsync(string ownerId, int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 移除成員並通知本人。邀請連結同時失效，被移除的人不能用同一個連結再加入
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="profileId">要移除的成員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有移除時為 true；不是自己的小說，或對方不是成員時為 false</returns>
    Task<bool> RemoveAsync(string ownerId, int novelId, string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 成員自己退出，邀請連結不變
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="profileId">成員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>有退出時為 true；本來就不是成員時為 false</returns>
    Task<bool> LeaveAsync(int novelId, string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作品頁的成員名單。只有作者與成員看得到，其他人（包含管理者）不顯示
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="viewerId">目前的使用者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>成員名單；不是作者也不是成員，或作者的公開作品沒有用到成員時為 null</returns>
    Task<NovelRoster> GetRosterAsync(int novelId, string viewerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者還能不能再有一個進行中的私人房間（只有成員能看、沒有完結也沒有刪除的作品）。
    /// 會鎖住作者的資料列到交易結束，要在交易裡、存檔之前呼叫
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>還沒達到 <see cref="Parameters.MaxActivePrivateNovels"/> 時為 true</returns>
    Task<bool> HasPrivateSlotAsync(string ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 打開邀請連結看到的作品
    /// </summary>
    /// <param name="token">邀請代碼</param>
    /// <param name="profileId">登入者</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>邀請；連結失效，或作品已刪除、被封鎖時為 null</returns>
    Task<NovelInvitation> GetInvitationAsync(string token, string profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 用邀請連結加入，同時追蹤作品並通知作者。已經是成員時不做任何事
    /// </summary>
    /// <param name="token">邀請代碼</param>
    /// <param name="profileId">要加入的會員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<JoinResult> JoinAsync(string token, string profileId, CancellationToken cancellationToken = default);
}

/// <summary>
/// 作品的成員與邀請連結（Issue #396）
/// </summary>
/// <param name="context">資料庫</param>
/// <param name="notificationSetter">通知</param>
public class NovelMemberService(ApplicationDbContext context, INotificationSetter notificationSetter) : INovelMemberService
{
    /// <inheritdoc />
    public async Task<NovelMemberPageData> GetPageAsync(string ownerId, int novelId, CancellationToken cancellationToken = default)
    {
        var novel = await OwnedNovels(ownerId, novelId)
            .Select(n => new { n.Title, n.Visibility, n.CommentPolicy })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return null;
        }

        var members = await context.NovelMembers
            .Where(m => m.NovelId == novelId)
            .OrderBy(m => m.NovelMemberId)
            .Select(m => new NovelMemberItem(m.ProfileId, m.Profile!.UserName, m.JoinedAt))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var token = await context.NovelInvites
            .Where(i => i.NovelId == novelId)
            .Select(i => i.Token)
            .FirstOrDefaultAsync(cancellationToken);

        return new NovelMemberPageData(novelId, novel.Title, novel.Visibility, novel.CommentPolicy, token, members);
    }

    /// <inheritdoc />
    public async Task<bool> ResetInviteAsync(string ownerId, int novelId, CancellationToken cancellationToken = default)
    {
        if (!await OwnedNovels(ownerId, novelId).AnyAsync(cancellationToken))
        {
            return false;
        }

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(Parameters.InviteTokenLength / 2));
        var nowUtc = DateTime.UtcNow;
        if (await UpdateInviteAsync() > 0)
        {
            return true;
        }

        var invite = new NovelInvite { NovelId = novelId, Token = token, CreatedAt = nowUtc };
        context.NovelInvites.Add(invite);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 連點時另一個請求已經先新增：改成更新那一筆
            context.Entry(invite).State = EntityState.Detached;
            return await UpdateInviteAsync() > 0;
        }

        return true;

        Task<int> UpdateInviteAsync() => context.NovelInvites
            .Where(i => i.NovelId == novelId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Token, token).SetProperty(i => i.CreatedAt, nowUtc), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(string ownerId, int novelId, string profileId, CancellationToken cancellationToken = default)
    {
        var title = await OwnedNovels(ownerId, novelId)
            .Select(n => n.Title)
            .FirstOrDefaultAsync(cancellationToken);
        if (title == null || string.IsNullOrEmpty(profileId))
        {
            return false;
        }

        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            // 先讓連結失效再移除：順序和 JoinAsync 一樣先鎖邀請，被移除的人不能趁中間用舊連結再加入
            await context.NovelInvites
                .Where(i => i.NovelId == novelId)
                .ExecuteDeleteAsync(cancellationToken);
            if (!await DeleteMemberAsync(novelId, profileId, cancellationToken))
            {
                // 對方已經退出，連結不必失效
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await transaction.CommitAsync(cancellationToken);
        }

        await notificationSetter.ForNovelMemberRemovedAsync(profileId, ownerId, title, cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> LeaveAsync(int novelId, string profileId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var left = await DeleteMemberAsync(novelId, profileId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return left;
    }

    /// <inheritdoc />
    public async Task<NovelRoster> GetRosterAsync(int novelId, string viewerId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(viewerId))
        {
            return null;
        }

        var novel = await context.Novels
            .Where(n => n.NovelID == novelId && !n.IsDeleted)
            .Where(n => n.ProfileID == viewerId || n.Members!.Any(m => m.ProfileId == viewerId))
            .Select(n => new
            {
                n.Title,
                n.Visibility,
                n.CommentPolicy,
                Author = new NovelRosterPerson(n.ProfileID, n.Profile!.UserName, n.Profile.ImageUrl),
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return null;
        }

        var members = await context.NovelMembers
            .Where(m => m.NovelId == novelId)
            .OrderBy(m => m.NovelMemberId)
            .Select(m => new NovelRosterPerson(m.ProfileId, m.Profile!.UserName, m.Profile.ImageUrl))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // 一般的公開作品沒有成員，作者的作品頁不必多一個按鈕；要邀請成員從選單進成員頁
        var usesMembers = novel.Visibility == NovelVisibility.MembersOnly || novel.CommentPolicy == NovelCommentPolicy.MembersOnly;
        return members.Count == 0 && !usesMembers
            ? null
            : new NovelRoster(novelId, novel.Title, novel.Visibility == NovelVisibility.MembersOnly, viewerId, novel.Author, members);
    }

    /// <inheritdoc />
    public async Task<bool> HasPrivateSlotAsync(string ownerId, CancellationToken cancellationToken = default)
    {
        // 不改值的 UPDATE 會鎖住作者的資料列，同時送出的另一個請求要等這個交易結束才能檢查
        await context.Profiles
            .Where(p => p.ProfileID == ownerId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.UsedCoins, p => p.UsedCoins), cancellationToken);
        var active = await context.Novels
            .CountAsync(n => n.ProfileID == ownerId && n.Visibility == NovelVisibility.MembersOnly && !n.End && !n.IsDeleted, cancellationToken);
        return active < Parameters.MaxActivePrivateNovels;
    }

    /// <inheritdoc />
    public async Task<NovelInvitation> GetInvitationAsync(string token, string profileId, CancellationToken cancellationToken = default)
    {
        var invitation = await ActiveInvites(token)
            .Select(i => new
            {
                i.NovelId,
                i.Novel!.Title,
                i.Novel.ProfileID,
                AuthorName = i.Novel.Profile!.UserName,
                i.Novel.Visibility,
                IsIn = i.Novel.ProfileID == profileId || i.Novel.Members!.Any(m => m.ProfileId == profileId),
                MemberCount = i.Novel.Members!.Count(),
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (invitation == null)
        {
            return null;
        }

        var state = invitation.IsIn
            ? InviteState.AlreadyIn
            : invitation.MemberCount >= Parameters.MaxNovelMembers ? InviteState.Full : InviteState.Open;
        return new NovelInvitation(invitation.NovelId, invitation.Title, invitation.ProfileID, invitation.AuthorName, invitation.Visibility, state);
    }

    /// <inheritdoc />
    public async Task<JoinResult> JoinAsync(string token, string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(profileId);

        int novelId;
        string authorId;
        string title;
        await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            // 不改值的 UPDATE 會鎖住這個邀請直到交易結束：同時加入的人排隊檢查人數，移除成員與重新產生連結也不會夾在中間
            var locked = await ActiveInvites(token)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.CreatedAt, i => i.CreatedAt), cancellationToken);
            if (locked == 0)
            {
                return new JoinResult(null);
            }

            var invite = await context.NovelInvites
                .Where(i => i.Token == token)
                .Select(i => new { i.NovelId, i.Novel!.ProfileID, i.Novel.Title })
                .AsNoTracking()
                .SingleAsync(cancellationToken);
            (novelId, authorId, title) = (invite.NovelId, invite.ProfileID, invite.Title);
            if (authorId == profileId
                || await context.NovelMembers.AnyAsync(m => m.NovelId == novelId && m.ProfileId == profileId, cancellationToken))
            {
                return new JoinResult(novelId);
            }

            if (await context.NovelMembers.CountAsync(m => m.NovelId == novelId, cancellationToken) >= Parameters.MaxNovelMembers)
            {
                return new JoinResult(novelId, IsFull: true);
            }

            context.NovelMembers.Add(new NovelMember { NovelId = novelId, ProfileId = profileId, JoinedAt = DateTime.UtcNow });

            // 追蹤作品：私人房間不列在作品列表，成員從追蹤的作品找到它，新章節與新回合的通知也看追蹤
            if (!await context.Follows.AnyAsync(f => f.NovelID == novelId && f.FollowerID == profileId, cancellationToken))
            {
                context.Follows.Add(new Follow { FollowerID = profileId, NovelID = novelId, UpdateTime = DateTime.Now });
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await notificationSetter.ForNovelMemberJoinedAsync(authorId, profileId, novelId, title, cancellationToken);
        return new JoinResult(novelId);
    }

    /// <summary>
    /// 刪除成員。私人房間的追蹤一起取消，因為離開後看不到作品，也沒有地方可以取消追蹤
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="profileId">成員</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>本來是成員時為 true</returns>
    private async Task<bool> DeleteMemberAsync(int novelId, string profileId, CancellationToken cancellationToken)
    {
        var deleted = await context.NovelMembers
            .Where(m => m.NovelId == novelId && m.ProfileId == profileId)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return false;
        }

        await context.Follows
            .Where(f => f.NovelID == novelId && f.FollowerID == profileId && f.Novel!.Visibility == NovelVisibility.MembersOnly)
            .ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// 作者自己沒有刪除的小說
    /// </summary>
    /// <param name="ownerId">作者</param>
    /// <param name="novelId">小說 ID</param>
    /// <returns>小說查詢</returns>
    private IQueryable<Novel> OwnedNovels(string ownerId, int novelId)
        => context.Novels.Where(n => n.NovelID == novelId && n.ProfileID == ownerId && !n.IsDeleted);

    /// <summary>
    /// 還有效的邀請：代碼相符，作品沒有刪除也沒有被封鎖
    /// </summary>
    /// <param name="token">邀請代碼</param>
    /// <returns>邀請查詢</returns>
    private IQueryable<NovelInvite> ActiveInvites(string token)
        => context.NovelInvites.Where(i => i.Token == token && !i.Novel!.IsDeleted && !i.Novel.Block);
}
