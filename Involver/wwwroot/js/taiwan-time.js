/**
 * 台灣時間的共用程式。伺服器把 <input type="datetime-local"> 的值當成台灣時間，
 * 所以前端給的預設值也要用台灣時間，不能用瀏覽器的時區，否則海外的作者會拿到錯的時間。
 */

/** 台灣時間和 UTC 的時差（毫秒）；台灣沒有日光節約時間 */
const TAIWAN_OFFSET = 8 * 60 * 60 * 1000;

/**
 * 換成台灣時間，格式符合 <input type="datetime-local">（精確到分鐘）
 * @param {Date} date - 時間
 * @returns {string} 例如 2026-12-22T21:40
 */
export const toTaiwanInputValue = (date) => new Date(date.getTime() + TAIWAN_OFFSET).toISOString().slice(0, 16);