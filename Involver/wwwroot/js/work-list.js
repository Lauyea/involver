/**
 * 作品列表（/Novels、/Articles）的「列表／卡片」切換。
 * 偏好存在 cookie（名稱由按鈕群組的 data-view-cookie 指定），伺服器下次直接輸出對應的版面，載入時不會閃一下。
 */

/** 偏好保存一年 */
const COOKIE_MAX_AGE = 60 * 60 * 24 * 365;

/**
 * 切換列表版面並記住偏好
 * @param {HTMLElement} group - 切換按鈕的群組（[data-view-toggle]）
 * @param {string} view - list 或 grid
 */
const setView = (group, view) => {
  const list = document.getElementById(group.dataset.viewTarget);
  if (!list) {
    return;
  }

  list.dataset.view = view;
  group.querySelectorAll('[data-view]').forEach((button) => {
    button.setAttribute('aria-pressed', button.dataset.view === view ? 'true' : 'false');
  });
  document.cookie = `${group.dataset.viewCookie}=${view}; path=/; max-age=${COOKIE_MAX_AGE}; samesite=lax`;
};

document.querySelectorAll('[data-view-toggle]').forEach((group) => {
  group.addEventListener('click', (event) => {
    const button = event.target.closest('[data-view]');
    if (button) {
      setView(group, button.dataset.view);
    }
  });
});
