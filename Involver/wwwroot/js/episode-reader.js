/**
 * 章節閱讀頁：字級設定（存在 localStorage）與閱讀進度條的 fallback。
 * 進度條在支援 scroll-driven animation 的瀏覽器由 content.css 處理，這裡只在不支援時用捲動事件更新。
 */

const FONT_STORAGE_KEY = 'involver.readerFontScale';
const FONT_SCALES = [0.875, 1, 1.125, 1.25, 1.375, 1.5];
const DEFAULT_SCALE_INDEX = 1;

const body = document.querySelector('.reader__body');
const output = document.querySelector('.reader-font__value');
const fontButtons = document.querySelectorAll('[data-reader-font]');

/**
 * 讀取已儲存的字級；沒有或無效時用預設值
 * @returns {number} FONT_SCALES 的索引
 */
const getSavedScaleIndex = () => {
  try {
    const saved = Number.parseInt(localStorage.getItem(FONT_STORAGE_KEY) ?? '', 10);
    return Number.isInteger(saved) && saved >= 0 && saved < FONT_SCALES.length ? saved : DEFAULT_SCALE_INDEX;
  } catch {
    return DEFAULT_SCALE_INDEX;
  }
};

/**
 * 套用字級：設定 CSS 變數、更新百分比與按鈕的可用狀態
 * @param {number} index - FONT_SCALES 的索引
 */
const applyScale = (index) => {
  const scale = FONT_SCALES[index];
  body?.style.setProperty('--reader-font-scale', scale);
  if (output) {
    output.textContent = `${Math.round(scale * 100)}%`;
  }
  fontButtons.forEach((button) => {
    const step = Number(button.dataset.readerFont);
    button.disabled = (step < 0 && index === 0) || (step > 0 && index === FONT_SCALES.length - 1);
  });
};

let scaleIndex = getSavedScaleIndex();
applyScale(scaleIndex);

fontButtons.forEach((button) => {
  button.addEventListener('click', () => {
    const next = scaleIndex + Number(button.dataset.readerFont);
    if (next < 0 || next >= FONT_SCALES.length) {
      return;
    }
    scaleIndex = next;
    applyScale(scaleIndex);
    try {
      localStorage.setItem(FONT_STORAGE_KEY, String(scaleIndex));
    } catch {
      // 無痕模式等無法儲存時，只在這一頁生效
    }
  });
});

const progress = document.querySelector('.reading-progress');
const supportsScrollTimeline = CSS.supports('animation-timeline: scroll()');
const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

if (progress && (!supportsScrollTimeline || reducedMotion)) {
  let ticking = false;

  /**
   * 依目前捲動位置更新進度條
   */
  const updateProgress = () => {
    const max = document.documentElement.scrollHeight - window.innerHeight;
    const ratio = max > 0 ? Math.min(window.scrollY / max, 1) : 0;
    progress.style.setProperty('--reading-progress', ratio.toFixed(4));
    ticking = false;
  };

  window.addEventListener('scroll', () => {
    if (!ticking) {
      ticking = true;
      requestAnimationFrame(updateProgress);
    }
  }, { passive: true });
  window.addEventListener('resize', updateProgress, { passive: true });
  updateProgress();
}
