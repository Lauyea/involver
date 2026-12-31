/**
 * 新增、編輯頁（_EditorLayout）的互動
 *
 * - 進階設定（[data-advanced-settings]）收合時，標題下方顯示目前的設定摘要。
 *   會列入摘要的欄位加上 data-summary：
 *   - 勾選框：勾選時顯示 data-summary 的文字
 *   - 下拉選單：有值時顯示「data-summary：選項文字」；選項有 data-summary-text 時改用它，設成空字串代表預設值，不列入摘要
 * - 章節的發布方式：送出按鈕有 data-now-text、data-scheduled-text 時，依選擇的發布方式切換按鈕文字
 */

const SUMMARY_SEPARATOR = '・';

/**
 * 取得單一欄位的摘要文字
 * @param {HTMLInputElement|HTMLSelectElement} field - 加上 data-summary 的欄位
 * @returns {string} 摘要文字；沒有設定時為空字串
 */
const getFieldSummary = (field) => {
  if (field instanceof HTMLInputElement && field.type === 'checkbox') {
    return field.checked ? field.dataset.summary : '';
  }

  if (field instanceof HTMLSelectElement && field.value) {
    const option = field.selectedOptions[0];
    const text = option?.dataset.summaryText ?? option?.textContent.trim() ?? '';
    return text ? `${field.dataset.summary}：${text}` : '';
  }

  return '';
};

/**
 * 更新進階設定的摘要
 * @param {HTMLElement} panel - [data-advanced-settings] 區塊
 */
const updateAdvancedSummary = (panel) => {
  const summary = panel.querySelector('[data-advanced-summary]');
  if (!summary) {
    return;
  }

  const parts = [...panel.querySelectorAll('[data-summary]')]
    .map(getFieldSummary)
    .filter((text) => text);
  summary.textContent = parts.length > 0 ? parts.join(SUMMARY_SEPARATOR) : summary.dataset.emptyText;
};

document.querySelectorAll('[data-advanced-settings]').forEach((panel) => {
  // series-fields.js 等其他 module 初始化時可能直接改欄位的值（不會觸發 change），
  // 所以第一次的摘要等所有 module 執行完（DOMContentLoaded）再算
  document.addEventListener('DOMContentLoaded', () => updateAdvancedSummary(panel));
  panel.addEventListener('change', () => updateAdvancedSummary(panel));
});

/**
 * 依發布方式切換送出按鈕的文字
 * @param {HTMLFormElement} form - 章節的表單
 * @param {HTMLButtonElement} button - 有 data-now-text、data-scheduled-text 的送出按鈕
 */
const updateSubmitText = (form, button) => {
  const scheduled = form.querySelector('input[name="PublishForm.Schedule"]:checked')?.value === 'true';
  button.textContent = scheduled ? button.dataset.scheduledText : button.dataset.nowText;
};

document.querySelectorAll('button[data-scheduled-text]').forEach((button) => {
  const form = button.form;
  if (!form?.querySelector('input[name="PublishForm.Schedule"]')) {
    return;
  }

  updateSubmitText(form, button);
  form.addEventListener('change', (event) => {
    if (event.target.name === 'PublishForm.Schedule') {
      updateSubmitText(form, button);
    }
  });
});
