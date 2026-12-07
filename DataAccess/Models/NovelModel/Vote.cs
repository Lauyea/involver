using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using DataAccess.Models.StatisticalData;

namespace DataAccess.Models.NovelModel
{
    /// <summary>
    /// 投票
    /// </summary>
    public class Vote
    {
        public int VoteID { get; set; }

        /// <summary>
        /// 投票者ID
        /// </summary>
        public string? OwnerID { get; set; }

        /// <summary>
        /// 票值
        /// </summary>
        //[DataType(DataType.Currency)]
        [Column(TypeName = "money")]
        public decimal Value { get; set; }

        /// <summary>
        /// 投票時間（UTC）。這個欄位加上之前的票從 In 幣流水帳回填；
        /// 流水帳開始記錄前的票與免費投票（不扣幣，沒有流水帳）的舊票為 null
        /// </summary>
        public DateTime? CreatedAt { get; set; }

        /// <summary>
        /// 用哪一種 In 幣投票（<see cref="CoinType.Real"/> 或 <see cref="CoinType.Virtual"/>）；
        /// 免費投票與對不回流水帳的舊票為 null
        /// </summary>
        public CoinType? CoinType { get; set; }

        /// <summary>
        /// 管理員撤銷這張票的時間（UTC）。撤銷的票不計入選項、投票與作品的 In 幣，也不算票數；
        /// 為 null 表示有效
        /// </summary>
        public DateTime? RevokedAt { get; set; }

        /// <summary>
        /// FK to BiddingOption
        /// </summary>
        public int? BiddingOptionID { get; set; }
        /// <summary>
        /// Reference navigation to BiddingOption
        /// </summary>
        public BiddingOption? BiddingOption { get; set; }

        /// <summary>
        /// FK to NormalOption
        /// </summary>
        public int? NormalOptionID { get; set; }
        /// <summary>
        /// Reference navigation to NormalOption
        /// </summary>
        public NormalOption? NormalOption { get; set; }
    }
}