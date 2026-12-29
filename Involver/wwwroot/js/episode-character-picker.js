/**
 * 新增、編輯章節時勾選出場角色（_CharacterPickerPartial）：搜尋角色或原創者、更新已勾選的數量。
 * 搜尋只隱藏不符合的列，隱藏的角色仍然保留勾選並一起送出
 */

/**
 * 只顯示名稱符合關鍵字的角色；整組都不符合時連同小說標題一起隱藏
 * @param {HTMLElement} picker - [data-character-picker] 區塊
 * @param {string} keyword - 搜尋的文字
 */
const filterOptions = (picker, keyword) => {
  const normalized = keyword.trim().toLowerCase();
  let hasMatch = false;
  picker.querySelectorAll('[data-character-group]').forEach((group) => {
    let hasGroupMatch = false;
    group.querySelectorAll('[data-character-option]').forEach((option) => {
      const isMatch = option.dataset.searchText.toLowerCase().includes(normalized);
      option.hidden = !isMatch;
      hasGroupMatch ||= isMatch;
    });
    group.hidden = !hasGroupMatch;
    hasMatch ||= hasGroupMatch;
  });
  picker.querySelector('[data-character-empty]').hidden = hasMatch;
};

document.querySelectorAll('[data-character-picker]').forEach((picker) => {
  const count = picker.querySelector('[data-character-count]');
  const updateCount = () => {
    count.textContent = picker.querySelectorAll('input[type="checkbox"]:checked').length;
  };
  picker.addEventListener('change', updateCount);
  // 瀏覽器的上一頁、重新整理可能會還原勾選，和伺服器算的數字不同
  updateCount();

  const search = picker.querySelector('[data-character-search]');
  if (!search) {
    return;
  }

  search.hidden = false;
  search.addEventListener('input', () => filterOptions(picker, search.value));
  // 搜尋欄位在章節的表單裡，按 Enter 不能把章節送出
  search.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
    }
  });
});
