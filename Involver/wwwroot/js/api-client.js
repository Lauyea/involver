/**
 * 呼叫站內 API 的共用函式：自動帶上 anti-forgery token（header 名稱見 Program.cs 的 AddAntiforgery）。
 */

const CSRF_HEADER = 'X-CSRF-TOKEN';

/**
 * 取得頁面上的 anti-forgery token
 * @returns {string|null} token；頁面上沒有時為 null
 */
export const getCsrfToken = () => {
  const input = document.querySelector('input[name="__RequestVerificationToken"]');
  return input ? input.value : null;
};

/**
 * 取得帶 anti-forgery token 的 header，給需要自己處理回應狀態碼、不能用 sendJsonAsync 的 fetch 使用
 * @returns {Object} `{ 'X-CSRF-TOKEN': token }`；頁面上沒有 token 時為空物件
 */
export const getCsrfHeaders = () => {
  const token = getCsrfToken();
  return token ? { [CSRF_HEADER]: token } : {};
};

/**
 * 送出 JSON 請求
 * @param {string} url - API 網址
 * @param {string} method - HTTP 方法
 * @param {Object} [body] - 要送出的資料
 * @param {Object} [options] - 其他選項
 * @param {boolean} [options.keepalive=false] - 離開頁面後仍送出（例如點擊連結時記錄點擊）
 * @returns {Promise<Response>} 回應
 * @throws {Error} 狀態碼不是 2xx 時；訊息以狀態碼結尾，回應在 `response`，要顯示伺服器的說明時可以讀它的內容
 */
export const sendJsonAsync = async (url, method, body, { keepalive = false } = {}) => {
  const headers = { 'Content-Type': 'application/json', ...getCsrfHeaders() };

  const response = await fetch(url, {
    method,
    headers,
    credentials: 'same-origin',
    keepalive,
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  if (!response.ok) {
    throw Object.assign(new Error(`${method} ${url} failed: ${response.status}`), { response });
  }

  return response;
};
