using DataAccess.Models;

using Involver.Common;

namespace Involver.Services.NotificationSetterService
{
    /// <summary>
    /// 建立站內通知。通知的網址由這裡依評論所在的頁面組出來，呼叫端不用自己組網址。
    /// </summary>
    public interface INotificationSetter
    {
        /// <summary>
        /// 有人評論作品時，通知作品作者
        /// </summary>
        /// <param name="comment">剛建立的評論（評論者為 <see cref="Comment.ProfileID"/>）</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCommentAsync(Comment comment, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者在章節的評論開放安價時，通知追蹤作品的會員，以及這一章提過安價或投過票的人（Issue #425、#426）。
        /// 同一章還有未讀的開放安價或投票通知時，更新那一則並移到最前面，不另外新增。
        /// 章節還沒發布，或剛發布、新章節的通知還沒送出時的第一個安價或評論投票不通知
        /// </summary>
        /// <param name="commentId">剛開放安價的評論</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForAnkaOpenedAsync(int commentId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者在章節的評論裡新增投票時的通知（Issue #426），對象與合併的規則和 <see cref="ForAnkaOpenedAsync"/> 相同
        /// </summary>
        /// <param name="commentId">剛新增投票的評論</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForVotingOpenedAsync(int commentId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者修改或提早安價的截止時間後，更新未讀通知上的截止時間；不新增通知，也不移到最前面（Issue #425）
        /// </summary>
        /// <param name="commentId">開放安價的評論</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForAnkaDeadlineChangedAsync(int commentId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 有人在評論底下留言時，通知評論者，以及之前在同一則評論留言過的人。
        /// 同一則評論還沒讀的留言通知只保留一則，內容是最新的留言，標題寫出有幾個人留言（Issue #487）
        /// </summary>
        /// <param name="message">剛建立的留言（留言者為 <see cref="Message.ProfileID"/>）</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForReplyAsync(Message message, CancellationToken cancellationToken = default);

        /// <summary>
        /// 評論被讚時，通知評論者；同一則評論還有未讀的按讚通知時不重複建立
        /// </summary>
        /// <param name="comment">被讚的評論</param>
        /// <param name="agreerId">按讚的人</param>
        /// <param name="toasts">評論者因此獲得的成就</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCommentAgreedAsync(Comment comment, string agreerId, List<Toast> toasts, CancellationToken cancellationToken = default);

        /// <summary>
        /// 留言被讚時，通知留言者；同一則留言還有未讀的按讚通知時不重複建立
        /// </summary>
        /// <param name="message">被讚的留言</param>
        /// <param name="agreerId">按讚的人</param>
        /// <param name="toasts">留言者因此獲得的成就</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForReplyAgreedAsync(Message message, string agreerId, List<Toast> toasts, CancellationToken cancellationToken = default);

        /// <summary>
        /// 意見回饋被接受時，通知提出意見的人
        /// </summary>
        /// <param name="feedbackId">意見回饋的 ArticleID</param>
        /// <param name="feedbackTitle">意見回饋的標題</param>
        /// <param name="userId">提出意見的人</param>
        /// <param name="toasts">因此獲得的成就</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForFeedbackAcceptAsync(int feedbackId, string feedbackTitle, string userId, List<Toast> toasts, CancellationToken cancellationToken = default);

        /// <summary>
        /// 不是使用者自己的動作解鎖的成就（管理員頒發、補發），用通知告訴使用者
        /// </summary>
        /// <param name="userId">獲得成就的人</param>
        /// <param name="toasts">新成就</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForAchievementsAsync(string userId, List<Toast> toasts, CancellationToken cancellationToken = default);

        /// <summary>
        /// 已結束的投票有票被管理員撤銷或恢復時，通知投票的主辦者（Issue #327）。
        /// 不說明是誰的票，只說明張數與結果可能改變
        /// </summary>
        /// <param name="ownerId">投票的主辦者</param>
        /// <param name="votingTitle">投票標題</param>
        /// <param name="count">撤銷或恢復的票數</param>
        /// <param name="restored">true 為恢復，false 為撤銷</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForVotesRevokedAsync(string ownerId, string votingTitle, int count, bool restored, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者把讀者設為系列的核心讀者時，通知讀者（Issue #340）。同一個系列還沒讀的核心讀者通知只保留一則，內容是最新的狀態
        /// </summary>
        /// <param name="readerId">成為核心讀者的讀者</param>
        /// <param name="authorId">系列的作者</param>
        /// <param name="seriesId">系列 ID</param>
        /// <param name="seriesTitle">系列標題</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCoreReaderAddedAsync(string readerId, string authorId, int seriesId, string seriesTitle, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者撤銷讀者的核心讀者身分時，用溫和的說法通知讀者，並說明已送出的投稿與提案仍會照常處理（Issue #340）。
        /// 不顯示是誰調整的，避免讀者覺得被點名。和 <see cref="ForCoreReaderAddedAsync"/> 一樣，同一個系列還沒讀的只保留一則
        /// </summary>
        /// <param name="readerId">被撤銷的讀者</param>
        /// <param name="seriesId">系列 ID</param>
        /// <param name="seriesTitle">系列標題</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCoreReaderRemovedAsync(string readerId, int seriesId, string seriesTitle, CancellationToken cancellationToken = default);

        /// <summary>
        /// 有人用邀請連結加入作品時，通知作者（Issue #396）
        /// </summary>
        /// <param name="authorId">作者</param>
        /// <param name="memberId">新成員</param>
        /// <param name="novelId">小說 ID</param>
        /// <param name="novelTitle">小說標題</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForNovelMemberJoinedAsync(string authorId, string memberId, int novelId, string novelTitle, CancellationToken cancellationToken = default);

        /// <summary>
        /// 私人房間改成公開時，通知所有成員（Issue #396）
        /// </summary>
        /// <param name="novelId">小說 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForNovelOpenedAsync(int novelId, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者移除成員時，通知本人（Issue #396）。作品可能已經看不到，所以連到作者的個人檔案
        /// </summary>
        /// <param name="memberId">被移除的成員</param>
        /// <param name="authorId">作者</param>
        /// <param name="novelTitle">小說標題</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForNovelMemberRemovedAsync(string memberId, string authorId, string novelTitle, CancellationToken cancellationToken = default);

        /// <summary>
        /// 核心讀者投稿角色時，通知作者（Issue #340）
        /// </summary>
        /// <param name="authorId">支線的作者</param>
        /// <param name="readerId">投稿人</param>
        /// <param name="novelId">支線小說 ID</param>
        /// <param name="novelTitle">支線小說標題</param>
        /// <param name="characterName">角色名稱</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCharacterSubmittedAsync(string authorId, string readerId, int novelId, string novelTitle, string characterName, CancellationToken cancellationToken = default);

        /// <summary>
        /// 作者採用或沒有採用投稿時，用溫和的說法通知投稿人（Issue #340）
        /// </summary>
        /// <param name="readerId">投稿人</param>
        /// <param name="authorId">支線的作者</param>
        /// <param name="novelId">支線小說 ID</param>
        /// <param name="novelTitle">支線小說標題</param>
        /// <param name="characterName">角色名稱</param>
        /// <param name="adopted">true 為採用</param>
        /// <param name="note">作者的話（選填）</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCharacterReviewedAsync(string readerId, string authorId, int novelId, string novelTitle, string characterName, bool adopted, string note, CancellationToken cancellationToken = default);

        /// <summary>
        /// 採用的角色在章節出場時，通知投稿人（Issue #340）。同一個角色在同一章只通知一次
        /// </summary>
        /// <param name="readerId">投稿人</param>
        /// <param name="authorId">作者</param>
        /// <param name="episodeId">章節 ID</param>
        /// <param name="episodeTitle">章節標題</param>
        /// <param name="characterName">角色名稱</param>
        /// <param name="cancellationToken">取消權杖</param>
        Task ForCharacterAppearedAsync(string readerId, string authorId, int episodeId, string episodeTitle, string characterName, CancellationToken cancellationToken = default);

        /// <summary>
        /// 影響回流（Issue #340）：主線章節引用支線的結果時，通知選了被選中選項的讀者與 Involve 過支線的讀者。
        /// 同一章還沒讀的引用通知，每位讀者只保留一則，內容是最新引用的結果
        /// </summary>
        /// <param name="notices">每位讀者一則：投過的選項，或只有 Involve 過</param>
        /// <param name="authorId">作者</param>
        /// <param name="episodeId">引用結果的主線章節 ID</param>
        /// <param name="episodeTitle">主線章節標題</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>這次通知的讀者人數，包含更新了還沒讀的通知的讀者（不含作者，也不含已經收過同一則的讀者）</returns>
        Task<int> ForResultCitedAsync(IReadOnlyCollection<Involver.Services.CitationNotice> notices, string authorId, int episodeId, string episodeTitle, CancellationToken cancellationToken = default);
    }
}
