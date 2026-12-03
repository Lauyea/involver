/**
 * 後台列表的多選處理。
 * 勾選框放在各列裡，用 form 屬性關聯到 [data-bulk-form] 的表單（列裡另有單筆的表單，不能巢狀）；
 * 這裡只負責「全選」與已選筆數，沒有 JS 時仍可逐一勾選後送出，由伺服器檢查。
 */

/**
 * 設定一個多選表單
 * @param {HTMLFormElement} form - 帶有 data-bulk-form 的表單
 */
const setUpBulkForm = (form) => {
  const selectAll = form.querySelector('[data-bulk-select-all]');
  const count = form.querySelector('[data-bulk-count]');

  // form.elements 也包含在表單外、用 form 屬性關聯的控制項
  const getItems = () => [...form.elements].filter((el) => el.type === 'checkbox' && el.name === 'ids');

  const update = () => {
    const items = getItems();
    const checked = items.filter((el) => el.checked).length;
    if (selectAll) {
      selectAll.checked = items.length > 0 && checked === items.length;
      selectAll.indeterminate = checked > 0 && checked < items.length;
    }

    if (count) {
      count.textContent = `已選 ${checked} 筆`;
    }

    return checked;
  };

  selectAll?.addEventListener('change', () => {
    getItems().forEach((el) => {
      el.checked = selectAll.checked;
    });
    update();
  });

  document.addEventListener('change', (event) => {
    if (event.target.form === form && event.target.name === 'ids') {
      update();
    }
  });

  form.addEventListener('submit', (event) => {
    if (update() === 0) {
      event.preventDefault();
      if (count) {
        count.textContent = '請先勾選要處理的事件';
      }
    }
  });

  // 從上一頁返回時瀏覽器可能保留勾選狀態
  window.addEventListener('pageshow', update);
  update();
};

document.querySelectorAll('[data-bulk-form]').forEach(setUpBulkForm);
