/**
 * 圖片網址的即時預覽（個人檔案的頭像與橫幅、小說與文章的封面）
 *
 * 網址欄位加上 data-image-preview="<預覽 img 的 id>"：
 * - 預覽圖有 data-default-src 時，清空或不是完整網址就換回預設圖（例如預設橫幅）
 * - 沒有預設圖時，清空、不是完整網址或圖片載入失敗就隱藏預覽圖
 */

/**
 * 是否為完整的 http(s) 網址；打到一半的字串不預覽，避免對網站送出相對路徑的請求
 * @param {string} value - 輸入的文字
 * @returns {boolean} 是完整網址時為 true
 */
const isHttpUrl = (value) => {
  try {
    return ['http:', 'https:'].includes(new URL(value).protocol);
  } catch {
    return false;
  }
};

document.querySelectorAll('[data-image-preview]').forEach((input) => {
  const preview = document.getElementById(input.dataset.imagePreview);
  if (!preview) {
    return;
  }

  const hasDefault = Boolean(preview.dataset.defaultSrc);
  if (!hasDefault) {
    preview.addEventListener('error', () => {
      preview.hidden = true;
    });
    preview.addEventListener('load', () => {
      preview.hidden = !preview.getAttribute('src');
    });

    // 伺服器帶入的網址可能在這支 module 執行前就載入失敗（error 事件已經錯過）
    if (preview.getAttribute('src') && preview.complete && preview.naturalWidth === 0) {
      preview.hidden = true;
    }
  }

  input.addEventListener('input', () => {
    const value = input.value.trim();
    const url = isHttpUrl(value) ? value : '';
    if (hasDefault) {
      preview.src = url || preview.dataset.defaultSrc;
      return;
    }

    if (url) {
      // 先藏起舊的圖，載入成功才顯示（load 事件），失敗時保持隱藏
      preview.hidden = true;
      preview.src = url;
    } else {
      preview.hidden = true;
      preview.removeAttribute('src');
    }
  });
});
