/**
 * 後台成就表單：即時預覽成就列與解鎖通知，條件選「管理員頒發」時隱藏門檻。
 * 預覽一律用 textContent，不把輸入的文字當成 HTML。
 */
const TIER_CLASSES = ['bronze', 'silver', 'gold', 'platinum'];
const ICON_PATTERN = /^fa-[a-z0-9-]+$/;
const DEFAULT_ICON = 'fa-trophy';
const MANUAL_METRIC = 'Manual';

const form = document.getElementById('achievement-form');

/**
 * 取得表單裡的欄位
 * @param {string} name - data-preview-source 的值
 * @returns {HTMLInputElement|HTMLSelectElement|null} 欄位
 */
const getSource = (name) => form.querySelector(`[data-preview-source="${name}"]`);

/**
 * 取得預覽區的元素
 * @param {string} name - data-preview 的值
 * @returns {HTMLElement|null} 元素
 */
const getPreview = (name) => document.querySelector(`[data-preview="${name}"]`);

/**
 * 設定圖示的等級顏色與 Font Awesome 圖示
 * @param {HTMLElement} badge - .achievement-icon 元素
 * @param {string} tierClass - 等級的 CSS 類別
 * @param {string} icon - 圖示名稱
 */
const setIcon = (badge, tierClass, icon) => {
  badge.classList.remove(...TIER_CLASSES);
  badge.classList.add(tierClass);
  const glyph = badge.querySelector('i');
  glyph.className = `fa-solid ${ICON_PATTERN.test(icon) ? icon : DEFAULT_ICON}`;
};

/**
 * 依表單內容更新預覽與門檻欄位
 */
const update = () => {
  const tierSelect = getSource('tier');
  const tierOption = tierSelect.selectedOptions[0];
  const tierClass = tierSelect.value.toLowerCase();
  const icon = getSource('icon').value.trim();
  const title = getSource('title').value.trim() || '（名稱）';
  const description = getSource('description').value.trim();

  // 獎勵留空時依等級發放
  const rewardInput = getSource('reward');
  const defaultAward = tierOption?.dataset.award ?? '';
  rewardInput.placeholder = defaultAward;
  const award = rewardInput.value === '' ? Number(defaultAward) : Number(rewardInput.value);

  setIcon(getPreview('icon'), tierClass, icon);
  setIcon(getPreview('toast-icon'), tierClass, icon);
  getPreview('title').textContent = title;
  getPreview('toast-title').textContent = title;
  getPreview('description').textContent = description;
  getPreview('toast-description').textContent = description;

  const tierPill = getPreview('tier');
  tierPill.classList.remove(...TIER_CLASSES);
  tierPill.classList.add(tierClass);
  tierPill.textContent = tierOption?.textContent ?? '';

  getPreview('hidden').hidden = !getSource('hidden').checked;

  const awardLine = getPreview('award');
  awardLine.hidden = !(award > 0);
  awardLine.textContent = `獲得 ${award} 虛擬 In 幣`;

  // 管理員頒發的成就沒有門檻
  const isManual = getSource('metric').value === MANUAL_METRIC;
  const thresholdGroup = form.querySelector('[data-threshold-group]');
  thresholdGroup.hidden = isManual;
  const thresholdInput = thresholdGroup.querySelector('input');
  thresholdInput.required = !isManual;
  thresholdInput.disabled = isManual;
};

if (form) {
  form.addEventListener('input', update);
  form.addEventListener('change', update);
  update();
}
