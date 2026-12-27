/**
 * 建立投票時可以一鍵帶入的投票範本（Issue #301）。
 *
 * 範本只是預填表單，作者仍可修改；不改變投票的驗證與權限（見 VotingsApiController.CreateVotingAsync）。
 * 設計原則：讀者不決定角色的內心，關鍵轉折可以投票，但選項由作者寫。
 */

/** 範本共用的期限：建立後幾天截止 */
export const TEMPLATE_DEADLINE_DAYS = 3;

/**
 * 投票範本。policy 0＝平等；limit 0＝限時；threshold 是票價。
 * options 的 content 是預填的選項文字，placeholder 是空白選項的提示。
 * @type {ReadonlyArray<{key: string, name: string, description: string, title: string, policy: number, limit: number, threshold: number, options: Array<{content: string, placeholder: string}>}>}
 */
export const VOTING_TEMPLATES = Object.freeze([
  {
    key: 'next-step',
    name: '主角下一步',
    description: '讓讀者決定主角接下來的行動，三個選項由你寫。',
    title: '主角下一步要怎麼做？',
    policy: 0,
    limit: 0,
    threshold: 0,
    options: [
      { content: '', placeholder: '行動 1，例如：前往森林調查' },
      { content: '', placeholder: '行動 2，例如：回城打聽消息' },
      { content: '', placeholder: '行動 3，例如：先休息一晚' }
    ]
  },
  {
    key: 'turning-point',
    name: '關鍵轉折',
    description: '寫好角色可能的 2～3 種反應讓讀者選。角色的內心由你決定，讀者選的是劇情走向。',
    title: '這個關頭，角色會怎麼做？',
    policy: 0,
    limit: 0,
    threshold: 0,
    options: [
      { content: '', placeholder: '角色可能的反應 1' },
      { content: '', placeholder: '角色可能的反應 2' },
      { content: '', placeholder: '角色可能的反應 3（不需要可以減少選項）' }
    ]
  },
  {
    key: 'ending',
    name: '結局去向',
    description: '故事接近尾聲時，讓讀者選結局的方向。',
    title: '故事要走向哪一種結局？',
    policy: 0,
    limit: 0,
    threshold: 0,
    options: [
      { content: '', placeholder: '結局方向 1' },
      { content: '', placeholder: '結局方向 2' },
      { content: '', placeholder: '結局方向 3' }
    ]
  },
  {
    key: 'protagonist-death',
    name: '主角死亡時',
    description: '主角死亡時，讓讀者決定故事怎麼繼續。選項已經填好，可以再修改。',
    title: '主角死亡了，接下來怎麼辦？',
    policy: 0,
    limit: 0,
    threshold: 0,
    options: [
      { content: '從上一個選擇重新開始', placeholder: '' },
      { content: '角色死亡，劇情繼續', placeholder: '' },
      { content: '重新創一個角色', placeholder: '' }
    ]
  }
]);

/**
 * 依 key 找範本。
 * @param {string} key - 範本的 key
 * @returns {Object|undefined} 找到的範本；找不到時為 undefined
 */
export const findVotingTemplate = (key) => VOTING_TEMPLATES.find((template) => template.key === key);

/**
 * 算出範本的期限，格式符合 <input type="datetime-local">（瀏覽器的當地時間，精確到分鐘）。
 * @param {Date} [now] - 現在時間，測試時可以傳入
 * @returns {string} 例如 2026-12-20T21:30
 */
export function getTemplateDeadline(now = new Date()) {
  const deadline = new Date(now.getTime());
  deadline.setDate(deadline.getDate() + TEMPLATE_DEADLINE_DAYS);
  const pad = (value) => String(value).padStart(2, '0');
  return `${deadline.getFullYear()}-${pad(deadline.getMonth() + 1)}-${pad(deadline.getDate())}T${pad(deadline.getHours())}:${pad(deadline.getMinutes())}`;
}
