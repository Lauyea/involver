/**
 * 章節頁的投票事件（Issue #426）。投票（voting.js）、評論區（comments.js）、安價與投票列表（anka-list.js）
 * 是各自獨立的 Vue app，用 document 上的事件互相通知，不直接呼叫對方。
 */

/** 投票有變動：新增、投了一票，或所在的評論被封鎖、解除封鎖。detail.source 是發出事件的程式 */
export const VOTINGS_CHANGED_EVENT = 'involver:votings-changed';

/** 要求打開投票對話框。detail 是 { votingId, trigger } */
export const OPEN_VOTING_EVENT = 'involver:open-voting';

/** 要求打開新增投票的對話框。detail 是 { commentId, trigger } */
export const CREATE_VOTING_EVENT = 'involver:create-voting';

/**
 * 通知同一頁的其他程式重新載入投票
 * @param {string} source - 發出事件的程式，讓它自己可以略過
 */
export const notifyVotingsChanged = (source) => {
  document.dispatchEvent(new CustomEvent(VOTINGS_CHANGED_EVENT, { detail: { source } }));
};

/**
 * 打開投票對話框
 * @param {number} votingId - 投票 ID
 * @param {HTMLElement} trigger - 按下的按鈕，對話框關閉後焦點回到這裡
 */
export const openVoting = (votingId, trigger) => {
  document.dispatchEvent(new CustomEvent(OPEN_VOTING_EVENT, { detail: { votingId, trigger } }));
};

/**
 * 打開新增投票的對話框，投票放在指定的評論裡
 * @param {number} commentId - 評論 ID
 * @param {HTMLElement|null} trigger - 對話框關閉後焦點要回到的元素
 */
export const openCreateVoting = (commentId, trigger) => {
  document.dispatchEvent(new CustomEvent(CREATE_VOTING_EVENT, { detail: { commentId, trigger } }));
};
