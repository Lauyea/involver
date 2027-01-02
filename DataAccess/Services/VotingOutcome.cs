using DataAccess.Common;

namespace DataAccess.Services
{
    /// <summary>
    /// 一個選項的得票
    /// </summary>
    /// <param name="OptionId">選項 ID</param>
    /// <param name="Content">選項內容</param>
    /// <param name="Votes">票數（不含撤銷的票）</param>
    /// <param name="Coins">投入的 In 幣</param>
    public sealed record OptionTally(int OptionId, string? Content, int Votes, decimal Coins);

    /// <summary>
    /// 投票的勝出選項。創作者中心的投票列表、投票結束的通知與讀者的參與紀錄共用同一套判斷
    /// </summary>
    public static class VotingOutcome
    {
        /// <summary>
        /// 目前領先（已結束時就是勝出）的選項。平等模式每票價值相同，先比票數、再比 In 幣；自由模式先比 In 幣、再比票數。
        /// 兩項都相同的選項一起回傳，代表平手；沒有任何票時回傳空的清單
        /// </summary>
        /// <param name="policy">投票模式</param>
        /// <param name="options">各選項的得票（順序會保留在平手的結果裡）</param>
        /// <returns>領先的選項</returns>
        public static IReadOnlyList<OptionTally> GetLeaders(PolicyType policy, IEnumerable<OptionTally> options)
        {
            var ranked = Rank(policy, options);

            var leader = ranked.FirstOrDefault();
            if (leader == null || (leader.Votes == 0 && leader.Coins == 0))
            {
                return [];
            }

            return ranked
                .TakeWhile(o => o.Votes == leader.Votes && o.Coins == leader.Coins)
                .ToList();
        }

        /// <summary>
        /// 把選項由高到低排列，比較方式和 <see cref="GetLeaders"/> 相同；平手的維持原本的順序
        /// </summary>
        /// <param name="policy">投票模式</param>
        /// <param name="options">各選項的得票</param>
        /// <returns>排好的選項</returns>
        public static IReadOnlyList<OptionTally> Rank(PolicyType policy, IEnumerable<OptionTally> options)
        {
            return (policy == PolicyType.Equality
                    ? options.OrderByDescending(o => o.Votes).ThenByDescending(o => o.Coins)
                    : options.OrderByDescending(o => o.Coins).ThenByDescending(o => o.Votes))
                .ToList();
        }
    }
}
