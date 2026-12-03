/**
 * 分批處理：頁面上有 form[data-auto-continue] 時自動送出下一批，按「暫停」後改成手動。
 * 每一批是一個請求，處理大量使用者時不會讓單一請求逾時。
 */
const DELAY_MS = 400;

const form = document.querySelector('form[data-auto-continue]');
if (form) {
  const timer = window.setTimeout(() => form.requestSubmit(), DELAY_MS);
  const pauseButton = form.querySelector('[data-auto-continue-pause]');
  pauseButton?.addEventListener('click', () => {
    window.clearTimeout(timer);
    pauseButton.disabled = true;
    pauseButton.textContent = '已暫停';
  });
}
