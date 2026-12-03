import { sendJsonAsync } from '/js/api-client.js';

/**
 * 作品卡片與列表頁封面的「稍後觀看」（Issue #286）。卡片可能由無限捲動後來才插入，所以用事件委派。
 * 按一次加入稍後觀看，再按一次移出；結果以 role="status" 宣告一次。
 */

const LOGIN_PATH = '/Identity/Account/Login';

/**
 * 頁面上共用的狀態訊息，要先存在於 DOM 中，螢幕報讀器才會讀出之後的變更
 */
const statusElement = document.createElement('p');
statusElement.className = 'visually-hidden';
statusElement.setAttribute('role', 'status');
document.body.append(statusElement);

/**
 * 更新按鈕的狀態
 * @param {HTMLButtonElement} button - 稍後觀看按鈕
 * @param {boolean} added - 是否已在稍後觀看
 */
const setButtonState = (button, added) => {
  button.setAttribute('aria-pressed', added ? 'true' : 'false');
  button.title = added ? '已加入稍後觀看，再按一次移除' : '稍後觀看';
  const icon = button.querySelector('i');
  icon.classList.toggle('fa-clock', !added);
  icon.classList.toggle('fa-check', added);
};

/**
 * 更新頁面上同一部作品的所有稍後觀看按鈕（首頁不同區塊、/Novels 的列表與卡片檢視可能有同一部作品）
 * @param {{contentType: number, contentId: number, listId: ?number, itemId: ?number}} detail - 作品與稍後觀看項目；移出時 itemId 為 null
 */
const updateWatchLaterButtons = ({ contentType, contentId, listId, itemId }) => {
  document.querySelectorAll(`[data-content-type="${contentType}"][data-content-id="${contentId}"] [data-watch-later]`).forEach((button) => {
    button.dataset.listId = listId ?? '';
    button.dataset.itemId = itemId ?? '';
    setButtonState(button, itemId !== null);
  });
};

/**
 * 加入或移出稍後觀看
 * @param {HTMLButtonElement} button - 稍後觀看按鈕
 * @returns {Promise<void>}
 */
const updateWatchLaterAsync = async (button) => {
  // 首頁是卡片（<article>），列表頁是封面上的按鈕群組（_ContentCoverActionsPartial）
  const card = button.closest('[data-content-id]');
  const title = card.dataset.contentTitle ?? card.querySelector('.content-card__title')?.textContent.trim() ?? '';
  const work = {
    contentType: Number.parseInt(card.dataset.contentType, 10),
    contentId: Number.parseInt(card.dataset.contentId, 10),
  };
  const added = button.getAttribute('aria-pressed') === 'true';

  // 送出中不停用按鈕（停用會讓鍵盤焦點掉到 body），改成忽略重複的點擊
  if (button.getAttribute('aria-disabled') === 'true') {
    return;
  }

  button.setAttribute('aria-disabled', 'true');
  try {
    if (added) {
      await sendJsonAsync(`/api/v1/lists/${button.dataset.listId}/items/${button.dataset.itemId}`, 'DELETE');
      updateWatchLaterButtons({ ...work, listId: Number.parseInt(button.dataset.listId, 10), itemId: null });
      statusElement.textContent = `已從稍後觀看移除《${title}》`;
    } else {
      const response = await sendJsonAsync('/api/v1/lists/watch-later/items', 'POST', work);
      const { listId, itemId } = await response.json();
      updateWatchLaterButtons({ ...work, listId, itemId });
      statusElement.textContent = `已加入稍後觀看《${title}》`;
    }
  } catch (error) {
    if (error.message.endsWith(' 401')) {
      window.location.href = `${LOGIN_PATH}?returnUrl=${encodeURIComponent(window.location.pathname + window.location.search)}`;
      return;
    }
    console.warn('Failed to update watch later.', error);
    statusElement.textContent = '稍後觀看更新失敗，請稍後再試';
  } finally {
    button.removeAttribute('aria-disabled');
  }
};

// 「加入清單」對話框改了稍後觀看時，同步更新頁面上同一部作品的按鈕
document.addEventListener('content-list:watch-later', (event) => updateWatchLaterButtons(event.detail));

document.addEventListener('click', (event) => {
  const button = event.target.closest('[data-watch-later]');
  if (button) {
    updateWatchLaterAsync(button);
  }
});
