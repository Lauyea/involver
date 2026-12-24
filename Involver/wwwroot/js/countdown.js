/**
 * 倒數計時的共用程式（Issue #420）：安價的截止倒數使用，其他有截止時間的列表也可以用。
 *
 * 伺服器只給「還剩幾毫秒」，不給截止時間：截止時間是伺服器時間、沒有時區，
 * 瀏覽器的時區或時鐘和伺服器不同時，直接相減會算錯。收到回應時用 getCountdownEnd 換算成瀏覽器時鐘上的結束時間，
 * 之後都和瀏覽器自己的時鐘比，分頁在背景被暫停、電腦睡眠後回來也會是對的。
 */

const SECOND = 1000;
const SECONDS_PER_MINUTE = 60;
const SECONDS_PER_HOUR = 60 * SECONDS_PER_MINUTE;
const SECONDS_PER_DAY = 24 * SECONDS_PER_HOUR;

/**
 * 把伺服器給的剩餘時間換算成瀏覽器時鐘上的結束時間，收到回應時馬上呼叫
 * @param {number} remainingMilliseconds - 伺服器算出的剩餘毫秒數
 * @param {number} [now] - 現在時間（毫秒時間戳記）
 * @returns {number} 結束時間（毫秒時間戳記）
 */
export const getCountdownEnd = (remainingMilliseconds, now = Date.now()) => now + remainingMilliseconds;

/**
 * 剩餘時間的文字。省略前面是 0 的單位；不滿一秒算一秒，還沒結束就不會顯示 0 秒
 * @param {number} endsAt - getCountdownEnd 傳回的結束時間
 * @param {number} [now] - 現在時間（毫秒時間戳記）
 * @returns {string} 例如「9分 32秒」「1天 0時 5分 0秒」；已經結束時為「0秒」
 */
export const getCountdownText = (endsAt, now = Date.now()) => {
  const total = Math.max(Math.ceil((endsAt - now) / SECOND), 0);
  const units = [
    [Math.floor(total / SECONDS_PER_DAY), '天'],
    [Math.floor((total % SECONDS_PER_DAY) / SECONDS_PER_HOUR), '時'],
    [Math.floor((total % SECONDS_PER_HOUR) / SECONDS_PER_MINUTE), '分'],
    [total % SECONDS_PER_MINUTE, '秒']
  ];
  const first = units.findIndex(([value]) => value > 0);
  return units
    .slice(first === -1 ? units.length - 1 : first)
    .map(([value, unit]) => `${value}${unit}`)
    .join(' ');
};

/**
 * 每秒執行一次的計時器。整個列表共用一個，重複呼叫 start 不會多出計時器，所以重新載入資料時不必先清掉舊的
 * @param {Function} onTick - 每秒執行的函式
 * @returns {{start: Function, stop: Function}} 開始與停止
 */
export const createCountdownTimer = (onTick) => {
  let timerId = null;
  return {
    start() {
      timerId ??= setInterval(onTick, SECOND);
    },
    stop() {
      clearInterval(timerId);
      timerId = null;
    }
  };
};
