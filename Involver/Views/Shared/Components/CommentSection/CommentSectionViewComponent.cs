using System.Security.Claims;

using DataAccess.Common;
using DataAccess.Data;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Views.Shared.Components.CommentSection
{
    /// <summary>
    /// 評論區：由 comments.js 以 Vue 掛載，同一頁可以放多個（每個實例是獨立的 Vue app）
    /// </summary>
    public class CommentSectionViewComponent : ViewComponent
    {
        /// <summary>
        /// 預設的評論區錨點，各頁面的「評論」按鈕與個人頁的連結都指向這個錨點
        /// </summary>
        public const string DefaultAnchorId = "CommentHead";

        private readonly ApplicationDbContext _context;

        /// <summary>
        /// 建立評論區 View Component
        /// </summary>
        /// <param name="context">資料庫</param>
        public CommentSectionViewComponent(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 產生評論區
        /// </summary>
        /// <param name="from">評論的來源類型（articles、novels、episodes）</param>
        /// <param name="fromID">來源的 ID</param>
        /// <param name="ownerId">作者的 ID；有值時顯示「只看作者」</param>
        /// <param name="anchorId">評論區標頭的錨點 id；同一頁放第二個評論區時要給不同的值，避免 id 重複</param>
        /// <param name="isReadOnly">作品不公開（已刪除或被封鎖），或別人還沒發布的章節：只列出既有的評論，不能新增評論、回覆或開放安價</param>
        /// <param name="readOnlyNotice">不能發言時告訴讀者的原因，例如只有成員能發言；沒有要說明時為 null</param>
        public async Task<IViewComponentResult> InvokeAsync(string from, int fromID, string ownerId = null, string anchorId = DefaultAnchorId, bool isReadOnly = false, string readOnlyNotice = null)
        {
            bool isCommentOrderFixed = false;
            bool canOpenAnka = false;
            switch (from.ToLower())
            {
                case "articles":
                    var article = await _context.Articles.FindAsync([fromID], HttpContext.RequestAborted);
                    if (article != null) isCommentOrderFixed = article.IsCommentOrderFixed;
                    break;
                case "novels":
                    var novel = await _context.Novels.FindAsync([fromID], HttpContext.RequestAborted);
                    if (novel != null) isCommentOrderFixed = novel.IsCommentOrderFixed;
                    break;
                case "episodes":
                    var episode = await _context.Episodes.FindAsync([fromID], HttpContext.RequestAborted);
                    if (episode != null) isCommentOrderFixed = episode.IsCommentOrderFixed;
                    // 開放安價（Issue #403）：只有作品作者在章節留言區看得到；伺服器在 API 另外檢查
                    var userId = UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier);
                    canOpenAnka = episode != null && userId != null && await _context.Novels
                        .AnyAsync(n => n.NovelID == episode.NovelID && n.ProfileID == userId, HttpContext.RequestAborted);
                    break;
            }

            var model = new CommentSectionViewModel
            {
                AnchorId = anchorId,
                CanOpenAnka = canOpenAnka && !isReadOnly,
                From = from,
                FromID = fromID,
                InstanceId = $"comments-{from.ToLower()}-{fromID}",
                IsCommentOrderFixed = isCommentOrderFixed,
                IsReadOnly = isReadOnly,
                MaxLength = Parameters.CommentLength,
                OwnerId = ownerId,
                ReadOnlyNotice = isReadOnly ? readOnlyNotice : null
            };

            return View(model);
        }
    }

    /// <summary>
    /// 評論區的 ViewModel
    /// </summary>
    public class CommentSectionViewModel
    {
        /// <summary>
        /// 評論區標頭的錨點 id（預設 CommentHead）
        /// </summary>
        public string AnchorId { get; set; }

        /// <summary>
        /// 目前的使用者是章節所屬作品的作者，可以在自己的留言開放安價（Issue #403）
        /// </summary>
        public bool CanOpenAnka { get; set; }

        /// <summary>
        /// 評論的來源類型（articles、novels、episodes）
        /// </summary>
        public string From { get; set; }

        /// <summary>
        /// 來源的 ID
        /// </summary>
        public int FromID { get; set; }

        /// <summary>
        /// 這個評論區實例的 id 前綴，讓 label、modal 等元素的 id 在同一頁不重複
        /// </summary>
        public string InstanceId { get; set; }

        /// <summary>
        /// 是否固定評論排序（不顯示排序選單）
        /// </summary>
        public bool IsCommentOrderFixed { get; set; }

        /// <summary>
        /// 作品不公開，只列出既有的評論，不能新增評論或回覆
        /// </summary>
        public bool IsReadOnly { get; set; }

        /// <summary>
        /// 評論內容的字數上限
        /// </summary>
        public int MaxLength { get; set; }

        /// <summary>
        /// 作者的 ID；有值時顯示「只看作者」
        /// </summary>
        public string OwnerId { get; set; }

        /// <summary>
        /// 不能發言的原因（<see cref="IsReadOnly"/> 時才有值）；沒有要說明時為 null
        /// </summary>
        public string ReadOnlyNotice { get; set; }
    }
}
