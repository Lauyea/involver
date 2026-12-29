using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Models.CharacterModel;
using DataAccess.Services;

using Involver.Helpers;
using Involver.Services.NotificationSetterService;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <summary>
/// 支線的角色募集與投稿（Issue #340）：作者為系列設定固定的角色卡格式，每條支線寫清楚需要的角色與世界的限制；
/// 只有系列的核心讀者能投稿，投稿只有作者與投稿人看得到，不收 In 幣；作者採用或退回，採用的角色出場時標明原創者
/// </summary>
public interface ICharacterRecruitmentService
{
    /// <summary>
    /// 作者編輯系列角色卡格式的頁面
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面資料；不是自己沒有刪除的系列時為 null</returns>
    Task<CharacterCardEditor> GetCardEditorAsync(string ownerId, int seriesId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 儲存系列的角色卡格式。已經送出的投稿連同欄位名稱一起存，不受影響
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="fields">欄位</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> SaveCardAsync(string ownerId, int seriesId, IReadOnlyList<CharacterFieldInput> fields, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者的募集管理頁。小說要是作者自己的、在沒有刪除的系列裡；還沒建立募集時，小說要是支線
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="novelId">支線小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面資料；沒有權限或不符合條件時為 null</returns>
    Task<RecruitmentEditor> GetEditorAsync(string ownerId, int novelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 建立或修改募集
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="novelId">支線小說 ID</param>
    /// <param name="input">表單</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> SaveAsync(string ownerId, int novelId, RecruitmentInput input, CancellationToken cancellationToken = default);

    /// <summary>
    /// 讀者看到的募集頁。小說被刪除、封鎖、不是支線或沒有募集時為 null
    /// </summary>
    /// <param name="novelId">支線小說 ID</param>
    /// <param name="viewerId">登入者；未登入時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>頁面資料</returns>
    Task<RecruitmentPublicView> GetPublicAsync(int novelId, string viewerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 核心讀者投稿角色，並通知作者
    /// </summary>
    /// <param name="novelId">支線小說 ID</param>
    /// <param name="profileId">投稿人</param>
    /// <param name="fieldsVersion">投稿人看到的角色卡版本</param>
    /// <param name="characterName">角色名稱</param>
    /// <param name="values">各欄位內容，順序和角色卡的欄位相同</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> SubmitAsync(int novelId, string profileId, long fieldsVersion, string characterName, IReadOnlyList<string> values, CancellationToken cancellationToken = default);

    /// <summary>
    /// 作者採用或退回一則等待回覆的投稿，並通知投稿人
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="submissionId">投稿 ID</param>
    /// <param name="adopt">true 為採用，false 為這次沒有採用</param>
    /// <param name="note">給投稿人的話（選填）</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> ReviewAsync(string ownerId, int submissionId, bool adopt, string note, CancellationToken cancellationToken = default);

    /// <summary>
    /// 標記採用的角色在某一章出場，並通知投稿人。章節要是同一個系列、已發布、沒有刪除的
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="submissionId">投稿 ID</param>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> AddAppearanceAsync(string ownerId, int submissionId, int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取消一筆出場標記
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="appearanceId">出場紀錄 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>結果</returns>
    Task<RecruitmentResult> RemoveAppearanceAsync(string ownerId, int appearanceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 章節裡出場的讀者原創角色（只列出採用的投稿）
    /// </summary>
    /// <param name="episodeId">章節 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>角色與原創者</returns>
    Task<List<EpisodeCharacterCredit>> GetEpisodeCreditsAsync(int episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 新增、編輯章節時可以勾選的出場角色：同一個系列裡、同一位作者採用的投稿，這部小說募集的排在前面。
    /// 採用的角色在出場前只有作者與投稿人看得到，呼叫端要先確認登入者可以編輯這部小說
    /// </summary>
    /// <param name="novelId">章節所屬的小說 ID</param>
    /// <param name="episodeId">章節 ID；新增章節時為 null</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>可以勾選的角色；小說不在系列裡或沒有採用的角色時為空</returns>
    Task<List<EpisodeCharacterOption>> GetEpisodeCharacterOptionsAsync(int novelId, int? episodeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 依章節表單的勾選更新出場標記。只處理作者在表單上改過的角色（和開啟表單時相比），其他的標記不動。
    /// 已發布的章節立即通知原創者；排定中的章節由 <see cref="FollowUpdateNotifier"/> 在發布後通知；被封鎖的小說不通知。
    /// 呼叫端要先確認登入者可以編輯這部小說
    /// </summary>
    /// <param name="episodeId">章節 ID，要已經存進資料庫</param>
    /// <param name="originalIds">開啟表單時已經勾選的投稿 ID</param>
    /// <param name="selectedIds">送出時勾選的投稿 ID；不能標記在這一章的會略過</param>
    /// <param name="cancellationToken">取消權杖</param>
    Task UpdateEpisodeCharactersAsync(int episodeId, IReadOnlyCollection<int> originalIds, IReadOnlyCollection<int> selectedIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// 小說頁的募集連結：小說有募集時回傳是否開放投稿
    /// </summary>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>開放投稿為 true、已截止為 false；沒有募集或小說不是支線時為 null</returns>
    Task<bool?> GetRecruitmentStateAsync(int novelId, CancellationToken cancellationToken = default);
}

/// <inheritdoc />
/// <param name="context">資料庫內容</param>
/// <param name="coreReaderService">核心讀者</param>
/// <param name="notificationSetter">通知</param>
public class CharacterRecruitmentService(
    ApplicationDbContext context,
    ICoreReaderService coreReaderService,
    INotificationSetter notificationSetter) : ICharacterRecruitmentService
{
    /// <inheritdoc />
    public async Task<CharacterCardEditor> GetCardEditorAsync(string ownerId, int seriesId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return null;
        }

        var series = await context.Series
            .Where(s => s.SeriesId == seriesId && s.ProfileId == ownerId && !s.IsDeleted)
            .Select(s => new
            {
                s.SeriesId,
                s.Title,
                s.CharacterCardFieldsJson,
                RecruitmentCount = context.CharacterRecruitments.Count(r => r.Novel!.SeriesId == s.SeriesId && !r.Novel.IsDeleted),
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        return series == null
            ? null
            : new CharacterCardEditor(series.SeriesId, series.Title, series.CharacterCardFieldsJson != null, GetCardFields(series.CharacterCardFieldsJson), series.RecruitmentCount);
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> SaveCardAsync(string ownerId, int seriesId, IReadOnlyList<CharacterFieldInput> fields, CancellationToken cancellationToken = default)
    {
        var series = string.IsNullOrEmpty(ownerId)
            ? null
            : await context.Series.FirstOrDefaultAsync(s => s.SeriesId == seriesId && s.ProfileId == ownerId && !s.IsDeleted, cancellationToken);
        if (series == null)
        {
            return new RecruitmentResult("找不到這個系列。");
        }

        var normalized = CharacterCard.Normalize(fields ?? []);
        if (normalized.Count == 0)
        {
            return new RecruitmentResult("角色卡至少要有一個欄位。");
        }

        series.CharacterCardFieldsJson = CharacterCard.Serialize(normalized);
        series.CharacterCardUpdatedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);
        return RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public async Task<RecruitmentEditor> GetEditorAsync(string ownerId, int novelId, CancellationToken cancellationToken = default)
    {
        var novel = await FindOwnedNovelAsync(ownerId, novelId, cancellationToken);
        if (novel == null)
        {
            return null;
        }

        var recruitment = await context.CharacterRecruitments
            .Where(r => r.NovelId == novelId)
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (recruitment == null && !novel.Role.IsSideStory())
        {
            return null;
        }

        var input = new RecruitmentInput
        {
            Needs = recruitment?.Needs,
            Constraints = recruitment?.Constraints,
            IsOpen = recruitment?.IsOpen ?? true,
        };
        var cardJson = await context.Series
            .Where(s => s.SeriesId == novel.SeriesId)
            .Select(s => s.CharacterCardFieldsJson)
            .FirstOrDefaultAsync(cancellationToken);

        var submissions = recruitment == null
            ? []
            : await LoadSubmissionsAsync(context.CharacterSubmissions.Where(s => s.CharacterRecruitmentId == recruitment.CharacterRecruitmentId), includeScheduled: true, cancellationToken);

        var nowUtc = DateTime.UtcNow;
        var episodeOptions = await context.Episodes
            .Where(e => !e.IsDeleted && e.Novel!.SeriesId == novel.SeriesId && !e.Novel.IsDeleted)
            .WherePublished(nowUtc)
            .OrderBy(e => e.NovelID)
            .ThenBy(e => e.EpisodeID)
            .Select(e => new AppearanceEpisodeOption(e.EpisodeID, e.Novel!.Title, e.Title))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new RecruitmentEditor(
            novel.NovelId,
            novel.Title,
            novel.SeriesId,
            novel.SeriesTitle,
            recruitment != null,
            input,
            GetCardFields(cardJson),
            cardJson != null,
            [.. submissions.OrderBy(s => s.Status == CharacterSubmissionStatus.Pending ? 0 : 1).ThenByDescending(s => s.CreatedAt)],
            episodeOptions);
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> SaveAsync(string ownerId, int novelId, RecruitmentInput input, CancellationToken cancellationToken = default)
    {
        var novel = await FindOwnedNovelAsync(ownerId, novelId, cancellationToken);
        if (novel == null)
        {
            return new RecruitmentResult("找不到這部小說。");
        }

        var needs = CharacterCard.Truncate(input.Needs, Parameters.RecruitmentTextLength);
        if (needs.Length == 0)
        {
            return new RecruitmentResult("請寫下需要什麼角色。");
        }

        var recruitment = await context.CharacterRecruitments
            .FirstOrDefaultAsync(r => r.NovelId == novelId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        if (recruitment == null)
        {
            if (!novel.Role.IsSideStory())
            {
                return new RecruitmentResult("只有支線可以募集角色，請先到作品定位把這部小說設為支線。");
            }

            recruitment = new CharacterRecruitment
            {
                NovelId = novelId,
                Needs = needs,
                CreatedAt = nowUtc,
            };
            context.CharacterRecruitments.Add(recruitment);
        }

        recruitment.Needs = needs;
        var constraints = CharacterCard.Truncate(input.Constraints, Parameters.RecruitmentTextLength);
        recruitment.Constraints = constraints.Length == 0 ? null : constraints;
        recruitment.IsOpen = input.IsOpen;
        recruitment.UpdatedAt = nowUtc;
        await context.SaveChangesAsync(cancellationToken);
        return RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public async Task<RecruitmentPublicView> GetPublicAsync(int novelId, string viewerId, CancellationToken cancellationToken = default)
    {
        var data = await context.CharacterRecruitments
            .Where(r => r.NovelId == novelId
                && !r.Novel!.IsDeleted
                && !r.Novel.Block
                && r.Novel.SeriesId != null
                && !r.Novel.Series!.IsDeleted
                && r.Novel.SeriesRole != NovelSeriesRole.MainLine)
            .Select(r => new
            {
                r.CharacterRecruitmentId,
                r.Needs,
                r.Constraints,
                r.IsOpen,
                r.Novel!.Series!.CharacterCardFieldsJson,
                r.Novel!.Series!.CharacterCardUpdatedAt,
                NovelTitle = r.Novel!.Title,
                SeriesId = r.Novel.SeriesId!.Value,
                SeriesTitle = r.Novel.Series!.Title,
                AuthorId = r.Novel.ProfileID,
            })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (data == null)
        {
            return null;
        }

        var isAuthor = viewerId != null && viewerId == data.AuthorId;
        var isCoreReader = viewerId != null && await coreReaderService.IsCoreReaderAsync(data.SeriesId, viewerId, cancellationToken);
        var mine = viewerId == null
            ? []
            : await LoadSubmissionsAsync(
                context.CharacterSubmissions.Where(s => s.CharacterRecruitmentId == data.CharacterRecruitmentId && s.ProfileId == viewerId),
                includeScheduled: false,
                cancellationToken);

        return new RecruitmentPublicView(
            novelId,
            data.NovelTitle,
            data.SeriesId,
            data.SeriesTitle,
            data.AuthorId,
            data.Needs,
            data.Constraints,
            data.IsOpen,
            data.CharacterCardUpdatedAt?.Ticks ?? 0,
            GetCardFields(data.CharacterCardFieldsJson),
            isAuthor,
            isCoreReader,
            mine.Count(s => s.Status == CharacterSubmissionStatus.Pending),
            [.. mine.OrderByDescending(s => s.CreatedAt)]);
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> SubmitAsync(int novelId, string profileId, long fieldsVersion, string characterName, IReadOnlyList<string> values, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(profileId))
        {
            return new RecruitmentResult("請先登入。");
        }

        var view = await GetPublicAsync(novelId, profileId, cancellationToken);
        if (view == null)
        {
            return new RecruitmentResult("找不到這個角色募集。");
        }

        if (!view.IsOpen)
        {
            return new RecruitmentResult("這個角色募集已經截止。");
        }

        if (view.IsAuthor || !view.IsCoreReader)
        {
            return new RecruitmentResult("只有這個系列的核心讀者可以投稿。");
        }

        if (view.PendingCount >= CharacterCard.MaxPendingPerReader)
        {
            return new RecruitmentResult($"你已經有 {CharacterCard.MaxPendingPerReader} 個角色在等待作者回覆，等作者回覆後再投稿。");
        }

        if (view.FieldsVersion != fieldsVersion)
        {
            return new RecruitmentResult("作者剛更新了系列的角色卡格式，請確認內容後再送出一次。");
        }

        var name = CharacterCard.Truncate(characterName, Parameters.CharacterNameLength);
        if (name.Length == 0)
        {
            return new RecruitmentResult("請填寫角色名稱。");
        }

        var fieldValues = view.Fields
            .Select((field, index) => new CharacterFieldValue
            {
                Group = field.Group,
                Label = field.Label,
                Long = field.Long,
                Featured = field.Featured,
                // 先截斷再消毒，避免截斷在標籤或字元參照的中間
                Value = CustomHtmlSanitizer.SanitizeHtml(CharacterCard.Truncate(
                    index < values.Count ? values[index] : null,
                    field.Long ? CharacterCard.LongValueLength : CharacterCard.ShortValueLength)) ?? string.Empty,
            })
            .ToList();

        // 消毒會補標籤、跳脫符號，長度可能比截斷時多；多太多就請讀者簡化，不要存進資料庫
        var oversized = fieldValues.Find(v => v.Value.Length > CharacterCard.MaxSanitizedLength(v.Long));
        if (oversized != null)
        {
            return new RecruitmentResult($"「{oversized.Label}」的格式太複雜，請簡化後再送出一次。");
        }

        var recruitmentId = await context.CharacterRecruitments
            .Where(r => r.NovelId == novelId)
            .Select(r => r.CharacterRecruitmentId)
            .FirstAsync(cancellationToken);
        context.CharacterSubmissions.Add(new CharacterSubmission
        {
            CharacterRecruitmentId = recruitmentId,
            ProfileId = profileId,
            CharacterName = name,
            ValuesJson = CharacterCard.Serialize(fieldValues),
            Status = CharacterSubmissionStatus.Pending,
            CreatedAt = DateTime.UtcNow,
        });
        await context.SaveChangesAsync(cancellationToken);

        await notificationSetter.ForCharacterSubmittedAsync(view.AuthorId, profileId, novelId, view.NovelTitle, name, cancellationToken);
        return RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> ReviewAsync(string ownerId, int submissionId, bool adopt, string note, CancellationToken cancellationToken = default)
    {
        var submission = await FindOwnedSubmissionAsync(ownerId, submissionId, cancellationToken);
        if (submission == null)
        {
            return new RecruitmentResult("找不到這則投稿。");
        }

        if (submission.Status != CharacterSubmissionStatus.Pending)
        {
            return new RecruitmentResult("這則投稿已經回覆過了。");
        }

        var trimmed = CharacterCard.Truncate(note, Parameters.ReviewNoteLength);
        submission.Status = adopt ? CharacterSubmissionStatus.Adopted : CharacterSubmissionStatus.Returned;
        submission.ReviewNote = trimmed.Length == 0 ? null : trimmed;
        submission.ReviewedAt = DateTime.UtcNow;
        await context.SaveChangesAsync(cancellationToken);

        var novel = submission.Recruitment!.Novel!;
        await notificationSetter.ForCharacterReviewedAsync(
            submission.ProfileId,
            ownerId,
            novel.NovelID,
            novel.Title,
            submission.CharacterName,
            adopt,
            submission.ReviewNote,
            cancellationToken);
        return RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> AddAppearanceAsync(string ownerId, int submissionId, int episodeId, CancellationToken cancellationToken = default)
    {
        var submission = await FindOwnedSubmissionAsync(ownerId, submissionId, cancellationToken);
        if (submission == null || submission.Status != CharacterSubmissionStatus.Adopted)
        {
            return new RecruitmentResult("只有採用的角色可以標記出場。");
        }

        var seriesId = submission.Recruitment!.Novel!.SeriesId;
        var nowUtc = DateTime.UtcNow;
        var episode = await context.Episodes
            .Where(e => e.EpisodeID == episodeId
                && !e.IsDeleted
                && !e.Novel!.IsDeleted
                && !e.Novel.Block
                && e.Novel.SeriesId == seriesId
                && e.Novel.ProfileID == ownerId)
            .WherePublished(nowUtc)
            .Select(e => new { e.EpisodeID, e.Title })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return new RecruitmentResult("請選擇這個系列裡已發布、公開的章節。");
        }

        var exists = await context.EpisodeCharacters
            .AnyAsync(c => c.EpisodeId == episodeId && c.CharacterSubmissionId == submissionId, cancellationToken);
        if (exists)
        {
            return new RecruitmentResult("這一章已經標記過這個角色。");
        }

        context.EpisodeCharacters.Add(new EpisodeCharacter
        {
            EpisodeId = episodeId,
            CharacterSubmissionId = submissionId,
            CreatedAt = nowUtc,
        });
        await context.SaveChangesAsync(cancellationToken);

        await notificationSetter.ForCharacterAppearedAsync(
            submission.ProfileId,
            ownerId,
            episode.EpisodeID,
            episode.Title,
            submission.CharacterName,
            cancellationToken);
        return RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public async Task<RecruitmentResult> RemoveAppearanceAsync(string ownerId, int appearanceId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return new RecruitmentResult("找不到這筆出場標記。");
        }

        var removed = await context.EpisodeCharacters
            .Where(c => c.EpisodeCharacterId == appearanceId && c.Submission!.Recruitment!.Novel!.ProfileID == ownerId)
            .ExecuteDeleteAsync(cancellationToken);
        return removed == 0 ? new RecruitmentResult("找不到這筆出場標記。") : RecruitmentResult.Ok;
    }

    /// <inheritdoc />
    public Task<List<EpisodeCharacterCredit>> GetEpisodeCreditsAsync(int episodeId, CancellationToken cancellationToken = default)
    {
        return context.EpisodeCharacters
            .Where(c => c.EpisodeId == episodeId && c.Submission!.Status == CharacterSubmissionStatus.Adopted)
            .OrderBy(c => c.EpisodeCharacterId)
            .Select(c => new EpisodeCharacterCredit(c.Submission!.CharacterName, c.Submission.ProfileId, c.Submission.Profile!.UserName))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<List<EpisodeCharacterOption>> GetEpisodeCharacterOptionsAsync(int novelId, int? episodeId, CancellationToken cancellationToken = default)
    {
        var novel = await context.Novels
            .Where(n => n.NovelID == novelId && n.SeriesId != null && !n.Series!.IsDeleted)
            .Select(n => new { SeriesId = n.SeriesId!.Value, AuthorId = n.ProfileID })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (novel == null)
        {
            return [];
        }

        return await AdoptedInSeries(novel.SeriesId, novel.AuthorId)
            .OrderBy(s => s.Recruitment!.NovelId == novelId ? 0 : 1)
            .ThenBy(s => s.Recruitment!.NovelId)
            .ThenBy(s => s.CharacterSubmissionId)
            .Select(s => new EpisodeCharacterOption(
                s.CharacterSubmissionId,
                s.CharacterName,
                s.Profile!.UserName,
                s.Recruitment!.NovelId,
                s.Recruitment.Novel!.Title,
                episodeId != null && s.Appearances!.Any(a => a.EpisodeId == episodeId)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpdateEpisodeCharactersAsync(int episodeId, IReadOnlyCollection<int> originalIds, IReadOnlyCollection<int> selectedIds, CancellationToken cancellationToken = default)
    {
        var addedIds = selectedIds.Except(originalIds).ToList();
        var removedIds = originalIds.Except(selectedIds).ToList();
        if (addedIds.Count == 0 && removedIds.Count == 0)
        {
            return;
        }

        var episode = await context.Episodes
            .Where(e => e.EpisodeID == episodeId && !e.IsDeleted && e.Novel!.SeriesId != null && !e.Novel.Series!.IsDeleted)
            .Select(e => new { e.Title, e.PublishAt, SeriesId = e.Novel!.SeriesId!.Value, AuthorId = e.Novel.ProfileID, e.Novel.Block })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
        if (episode == null)
        {
            return;
        }

        if (removedIds.Count > 0)
        {
            await context.EpisodeCharacters
                .Where(c => c.EpisodeId == episodeId
                    && removedIds.Contains(c.CharacterSubmissionId)
                    && c.Submission!.Recruitment!.Novel!.ProfileID == episode.AuthorId)
                .ExecuteDeleteAsync(cancellationToken);
        }

        if (addedIds.Count == 0)
        {
            return;
        }

        var query = AdoptedInSeries(episode.SeriesId, episode.AuthorId)
            .Where(s => addedIds.Contains(s.CharacterSubmissionId) && !s.Appearances!.Any(a => a.EpisodeId == episodeId))
            .OrderBy(s => s.CharacterSubmissionId)
            .Select(s => new { s.CharacterSubmissionId, s.ProfileId, s.CharacterName })
            .AsNoTracking();
        var added = await query.ToListAsync(cancellationToken);
        if (added.Count == 0)
        {
            return;
        }

        // 標記時間和「是否已發布」用同一個時間判斷：早於發布時間的由 FollowUpdateNotifier 通知，其他的在這裡通知，不會漏也不會重複
        var nowUtc = DateTime.UtcNow;
        try
        {
            await SaveMarksAsync(added.Select(s => s.CharacterSubmissionId));
        }
        catch (DbUpdateException)
        {
            // 同一章同時從另一個分頁標記了同一個角色（唯一索引）：只補上還沒標記的，再失敗就是別的問題，照常丟出
            added = await query.ToListAsync(cancellationToken);
            await SaveMarksAsync(added.Select(s => s.CharacterSubmissionId));
        }

        // 被封鎖的小說只有作者與管理者看得到，不通知原創者
        if (episode.PublishAt > nowUtc || episode.Block)
        {
            return;
        }

        foreach (var submission in added)
        {
            await notificationSetter.ForCharacterAppearedAsync(
                submission.ProfileId,
                episode.AuthorId,
                episodeId,
                episode.Title,
                submission.CharacterName,
                cancellationToken);
        }

        async Task SaveMarksAsync(IEnumerable<int> submissionIds)
        {
            var marks = submissionIds
                .Select(id => new EpisodeCharacter { EpisodeId = episodeId, CharacterSubmissionId = id, CreatedAt = nowUtc })
                .ToList();
            context.EpisodeCharacters.AddRange(marks);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // 沒寫入的標記不能留在 DbContext 裡，否則下一次 SaveChanges 會再失敗一次
                marks.ForEach(m => context.Entry(m).State = EntityState.Detached);
                throw;
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool?> GetRecruitmentStateAsync(int novelId, CancellationToken cancellationToken = default)
    {
        var state = await context.CharacterRecruitments
            .Where(r => r.NovelId == novelId && r.Novel!.SeriesId != null && r.Novel.SeriesRole != NovelSeriesRole.MainLine)
            .Select(r => (bool?)r.IsOpen)
            .FirstOrDefaultAsync(cancellationToken);
        return state;
    }

    /// <summary>
    /// 作者自己的、在沒有刪除的系列裡的小說
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="novelId">小說 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>小說資料；不符合時為 null</returns>
    private async Task<OwnedNovel> FindOwnedNovelAsync(string ownerId, int novelId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return null;
        }

        return await context.Novels
            .Where(n => n.NovelID == novelId
                && n.ProfileID == ownerId
                && !n.IsDeleted
                && n.SeriesId != null
                && !n.Series!.IsDeleted)
            .Select(n => new OwnedNovel(n.NovelID, n.Title, n.SeriesId!.Value, n.Series!.Title, n.SeriesRole))
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// 系列的角色卡格式
    /// </summary>
    /// <param name="json">系列存的格式；null 時用預設範本</param>
    /// <returns>欄位</returns>
    private static IReadOnlyList<CharacterField> GetCardFields(string json)
        => json == null ? CharacterCard.Default : CharacterCard.ParseFields(json);

    /// <summary>
    /// 作者自己的小說收到的投稿（追蹤變更）
    /// </summary>
    /// <param name="ownerId">登入的作者</param>
    /// <param name="submissionId">投稿 ID</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投稿，含募集與小說；不是自己的時為 null</returns>
    private Task<CharacterSubmission> FindOwnedSubmissionAsync(string ownerId, int submissionId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return Task.FromResult<CharacterSubmission>(null);
        }

        return context.CharacterSubmissions
            .Include(s => s.Recruitment!)
            .ThenInclude(r => r.Novel)
            .Where(s => s.CharacterSubmissionId == submissionId
                && s.Recruitment!.Novel!.ProfileID == ownerId
                && !s.Recruitment.Novel.IsDeleted)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    /// 作者在一個系列裡採用的投稿（募集的小說沒有刪除）
    /// </summary>
    /// <param name="seriesId">系列 ID</param>
    /// <param name="authorId">作者</param>
    /// <returns>投稿的查詢</returns>
    private IQueryable<CharacterSubmission> AdoptedInSeries(int seriesId, string authorId)
        => context.CharacterSubmissions
            .Where(s => s.Status == CharacterSubmissionStatus.Adopted
                && s.Recruitment!.Novel!.SeriesId == seriesId
                && s.Recruitment.Novel.ProfileID == authorId
                && !s.Recruitment.Novel.IsDeleted);

    /// <summary>
    /// 讀出投稿與出場章節；不公開的小說裡的章節不列出
    /// </summary>
    /// <param name="query">投稿的查詢</param>
    /// <param name="includeScheduled">是否列出排定中、尚未發布的章節；給投稿人看時為 false，不提前透露章節</param>
    /// <param name="cancellationToken">取消權杖</param>
    /// <returns>投稿</returns>
    private async Task<List<CharacterSubmissionView>> LoadSubmissionsAsync(IQueryable<CharacterSubmission> query, bool includeScheduled, CancellationToken cancellationToken)
    {
        var rows = await query
            .Select(s => new
            {
                s.CharacterSubmissionId,
                s.ProfileId,
                UserName = s.Profile!.UserName,
                s.CharacterName,
                s.ValuesJson,
                s.Status,
                s.ReviewNote,
                s.CreatedAt,
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.CharacterSubmissionId).ToList();
        var nowUtc = DateTime.UtcNow;
        var appearances = await context.EpisodeCharacters
            .Where(c => ids.Contains(c.CharacterSubmissionId) && !c.Episode!.IsDeleted
                && !c.Episode.Novel!.IsDeleted && !c.Episode.Novel.Block)
            .Where(c => includeScheduled || c.Episode!.PublishAt == null || c.Episode.PublishAt <= nowUtc)
            .OrderBy(c => c.EpisodeId)
            .Select(c => new { c.CharacterSubmissionId, c.EpisodeCharacterId, c.EpisodeId, NovelTitle = c.Episode!.Novel!.Title, EpisodeTitle = c.Episode.Title })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var byId = appearances
            .GroupBy(a => a.CharacterSubmissionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CharacterAppearanceView>)[.. g.Select(a => new CharacterAppearanceView(a.EpisodeCharacterId, a.EpisodeId, $"《{a.NovelTitle}》〈{a.EpisodeTitle}〉"))]);

        return rows
            .Select(r => new CharacterSubmissionView(
                r.CharacterSubmissionId,
                r.ProfileId,
                r.UserName,
                r.CharacterName,
                [.. CharacterCard.ParseValues(r.ValuesJson).Where(v => v.Value.Length > 0)],
                r.Status,
                r.ReviewNote,
                r.CreatedAt,
                byId.GetValueOrDefault(r.CharacterSubmissionId) ?? []))
            .ToList();
    }

    /// <summary>
    /// 作者自己的小說
    /// </summary>
    /// <param name="NovelId">小說 ID</param>
    /// <param name="Title">小說標題</param>
    /// <param name="SeriesId">系列 ID</param>
    /// <param name="SeriesTitle">系列標題</param>
    /// <param name="Role">定位</param>
    private sealed record OwnedNovel(int NovelId, string Title, int SeriesId, string SeriesTitle, NovelSeriesRole Role);
}
