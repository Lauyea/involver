/**
 * 判定助手的 Web Worker：在背景執行對戰模擬，模擬上千場時畫面不會卡住，也不佔用伺服器。
 * 收到 { id, engineUrl, request }，回傳 { id, result } 或 { id, error }。
 * Worker 裡沒有 import map，引擎的網址（帶版本號）由頁面傳進來，更新後不會讀到舊快取。
 */

/** 已載入的引擎：網址 → import 的 Promise */
const engines = new Map();

/**
 * 載入引擎；只接受同一個網站的網址
 * @param {string} engineUrl - 引擎的網址
 * @returns {Promise<Object>} 引擎模組
 */
const loadEngineAsync = (engineUrl) => {
  const url = new URL(engineUrl, self.location.href);
  if (url.origin !== self.location.origin) {
    return Promise.reject(new Error('engine must be same-origin'));
  }

  if (!engines.has(url.href)) {
    engines.set(url.href, import(url.href));
  }

  return engines.get(url.href);
};

self.addEventListener('message', async (event) => {
  const { id, engineUrl, request } = event.data ?? {};
  let engine = null;
  try {
    engine = await loadEngineAsync(engineUrl);
    self.postMessage({ id, result: engine.simulateBattle(request) });
  } catch (error) {
    const isInputError = engine !== null && error instanceof engine.JudgeError;
    self.postMessage({ id, error: isInputError ? error.message : '模擬失敗，請重新整理頁面後再試一次。' });
  }
});
