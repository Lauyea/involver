/**
 * 投票結果的百分比。投票卡片（voting.js）與評論裡的簡易結果（comments.js）共用同一套算法（Issue #487）
 */

/** 自由投票（PolicyType.Liberty）：出越多 In 幣，票越重 */
const LIBERTY_POLICY = 1;

/**
 * 一個選項占全部的百分比：平等投票看票數，自由投票看 In 幣
 * @param {{policy: number, totalNumber: number, totalCoins: number}} voting - 投票的模式與總數
 * @param {{votesCount: number, totalCoins: number}} option - 選項的票數與 In 幣
 * @returns {string} 四捨五入到整數，例如「67」；還沒有人投時是「0」
 */
export const getVotingPercent = (voting, option) => {
  const [value, total] = voting.policy === LIBERTY_POLICY
    ? [option.totalCoins, voting.totalCoins]
    : [option.votesCount, voting.totalNumber];
  return total === 0 ? '0' : ((value / total) * 100).toFixed(0);
};
