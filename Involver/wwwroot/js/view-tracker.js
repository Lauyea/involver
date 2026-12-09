import { sendJsonAsync } from '/js/api-client.js';

/**
 * 觀看數回報（Issue #357 方向 F）：頁面在畫面上累計停留 5 秒才算一次觀看，
 * 分頁在背景時不計時。由 JS 送出，所以不執行 JS 的爬蟲不會算進來。每次頁面載入只送一次。
 * 頁面上的 .view-tracker（_ViewTrackerPartial）以 data-content-type／data-content-id 指定對象。
 */

/** 累計停留多久（毫秒）才算一次觀看 */
const VISIBLE_MS_REQUIRED = 5000;

const tracker = document.querySelector('.view-tracker[data-content-type][data-content-id]');

/**
 * 回報一次觀看；會員因此解鎖成就時，伺服器回傳 200 與通知
 * @param {string} contentType - 對象類型（Article、Announcement、Novel、Episode、Profile）
 * @param {string} contentId - 對象 ID
 * @returns {Promise<void>}
 */
const createViewAsync = async (contentType, contentId) => {
  try {
    const response = await sendJsonAsync('/api/v1/views', 'POST', { contentType, contentId });
    if (response.status === 200) {
      const { toasts } = await response.json();
      if (toasts && toasts.length > 0 && typeof window.showGlobalToasts === 'function') {
        window.showGlobalToasts(toasts);
      }
    }
  } catch (error) {
    console.warn('Failed to record view.', error);
  }
};

/**
 * 頁面在畫面上累計 VISIBLE_MS_REQUIRED 毫秒後呼叫一次 onElapsed；分頁切到背景時暫停計時
 * @param {Function} onElapsed - 時間到時呼叫
 * @returns {void}
 */
const waitForVisibleTime = (onElapsed) => {
  let remaining = VISIBLE_MS_REQUIRED;
  let startedAt = 0;
  let timerId = null;

  const pause = () => {
    if (timerId === null) {
      return;
    }

    clearTimeout(timerId);
    timerId = null;
    remaining -= performance.now() - startedAt;
  };

  const resume = () => {
    if (timerId !== null || document.visibilityState !== 'visible') {
      return;
    }

    startedAt = performance.now();
    timerId = setTimeout(() => {
      document.removeEventListener('visibilitychange', onVisibilityChange);
      onElapsed();
    }, Math.max(0, remaining));
  };

  const onVisibilityChange = () => {
    if (document.visibilityState === 'visible') {
      resume();
    } else {
      pause();
    }
  };

  document.addEventListener('visibilitychange', onVisibilityChange);
  resume();
};

if (tracker) {
  waitForVisibleTime(() => createViewAsync(tracker.dataset.contentType, tracker.dataset.contentId));
}
