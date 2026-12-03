using DataAccess.Models.ArticleModel;
using DataAccess.Models.NovelModel;

namespace DataAccess.Models.ContentListModel
{
    /// <summary>
    /// 清單裡的一部作品（Issue #286）。<see cref="ArticleId"/> 與 <see cref="NovelId"/> 剛好一個有值
    /// </summary>
    public class ContentListItem
    {
        /// <summary>
        /// 流水號
        /// </summary>
        public int ContentListItemId { get; set; }

        /// <summary>
        /// FK to 清單
        /// </summary>
        public int ContentListId { get; set; }

        /// <summary>
        /// Reference navigation to 清單
        /// </summary>
        public ContentList? ContentList { get; set; }

        /// <summary>
        /// FK to 文章
        /// </summary>
        public int? ArticleId { get; set; }

        /// <summary>
        /// Reference navigation to 文章
        /// </summary>
        public Article? Article { get; set; }

        /// <summary>
        /// FK to 小說
        /// </summary>
        public int? NovelId { get; set; }

        /// <summary>
        /// Reference navigation to 小說
        /// </summary>
        public Novel? Novel { get; set; }

        /// <summary>
        /// 在清單裡的順序，由小到大
        /// </summary>
        public int SortOrder { get; set; }

        /// <summary>
        /// 加入清單的時間
        /// </summary>
        public DateTime AddedTime { get; set; }
    }
}
