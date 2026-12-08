import { getCsrfHeaders } from '/js/api-client.js';

/**
 * 導覽列的通知鈴鐺：載入通知下拉選單，切換分類分頁，處理「全部標為已讀」。
 * 選單的 HTML 由 /Feed/Notifications 產生；未登入時 _LoginPartial 不會輸出 #notification，直接略過。
 */

const TAB_KEYS = ['ArrowLeft', 'ArrowRight', 'Home', 'End'];

/**
 * 載入通知下拉選單到 #notification
 * @param {HTMLElement} container - 通知的容器（帶 data-notification-url）
 * @returns {Promise<void>}
 */
const getNotificationsAsync = async (container) => {
  const url = container.dataset.notificationUrl;

  try {
    const response = await fetch(url, { credentials: 'same-origin' });

    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    container.innerHTML = await response.text();
  } catch (error) {
    // 保留預設的鈴鐺，只在 console 記錄，不在導覽列顯示錯誤訊息
    console.error('載入通知失敗：', error);
  }
};

/**
 * 移除範圍內所有通知的未讀樣式與圓點
 * @param {HTMLElement} root - 要處理的範圍（整個選單或單一分頁）
 */
const clearUnreadItems = (root) => {
  root.querySelectorAll('.notification-item--unread').forEach((item) => {
    item.classList.remove('notification-item--unread');
    item.querySelector('.notification-item__dot')?.remove();
  });
};

/**
 * 全部標為已讀：送出後移除未讀樣式與數字，選單保持開著
 * @param {HTMLElement} container - 通知的容器（帶 data-mark-all-url）
 * @param {HTMLButtonElement} button - 「全部標為已讀」按鈕
 * @returns {Promise<void>}
 */
const updateAllReadAsync = async (container, button) => {
  button.disabled = true;

  try {
    const response = await fetch(container.dataset.markAllUrl, {
      method: 'POST',
      credentials: 'same-origin',
      headers: getCsrfHeaders(),
    });

    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    // 記下已全部讀過：之後才載入完成的分頁（請求可能比標為已讀更早送出）也要移除未讀樣式
    container.dataset.allRead = 'true';
    clearUnreadItems(container);
    container.querySelector('.notification-bell__badge')?.remove();
    container.querySelectorAll('.notification-menu__tab-unread').forEach((unread) => unread.remove());

    const bell = container.querySelector('.notification-bell');
    if (bell) {
      bell.setAttribute('aria-label', '通知');
      bell.title = '通知';
    }

    // 按鈕移除前把焦點移到「查看所有通知」，避免焦點掉到 body
    const nextFocus = container.querySelector('.notification-menu__footer');
    button.remove();
    nextFocus?.focus();
  } catch (error) {
    console.error('標為已讀失敗：', error);
    button.disabled = false;
  }
};

/**
 * 載入分類分頁的通知；失敗時顯示訊息，下次切換到這個分頁會再試一次
 * @param {HTMLElement} panel - 分頁的 tabpanel（帶 data-items-url）
 * @returns {Promise<void>}
 */
const getPanelItemsAsync = async (panel) => {
  panel.dataset.loading = 'true';
  // 重試時把上次的錯誤訊息換回載入中
  panel.innerHTML = '<p class="notification-menu__status">載入中…</p>';

  try {
    const response = await fetch(panel.dataset.itemsUrl, { credentials: 'same-origin' });

    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }

    panel.innerHTML = await response.text();
    delete panel.dataset.itemsUrl;

    if (panel.closest('#notification')?.dataset.allRead) {
      clearUnreadItems(panel);
    }
  } catch (error) {
    console.error('載入通知失敗：', error);
    panel.innerHTML = '<p class="notification-menu__status">無法載入通知，請稍後再試。</p>';
  } finally {
    delete panel.dataset.loading;
    // 沒有連結可以聚焦時（空狀態、錯誤訊息），讓 tabpanel 本身可以用 Tab 到達
    if (panel.querySelector('a, button')) {
      panel.removeAttribute('tabindex');
    } else {
      panel.tabIndex = 0;
    }
  }
};

/**
 * 選取分類分頁：切換 aria-selected、顯示對應的 tabpanel，「查看所有通知」改連到該分類
 * @param {HTMLElement} container - 通知的容器
 * @param {HTMLButtonElement} selected - 要選取的分頁
 */
const selectTab = (container, selected) => {
  container.querySelectorAll('[data-notification-tab]').forEach((tab) => {
    const isSelected = tab === selected;
    tab.setAttribute('aria-selected', String(isSelected));
    tab.tabIndex = isSelected ? 0 : -1;
    container.querySelector(`[aria-labelledby="${tab.id}"]`).hidden = !isSelected;
  });

  const footer = container.querySelector('[data-notification-footer]');
  if (footer) {
    footer.href = selected.dataset.allUrl;
  }

  const panel = container.querySelector(`[aria-labelledby="${selected.id}"]`);
  if (panel.dataset.itemsUrl && !panel.dataset.loading) {
    getPanelItemsAsync(panel);
  }
};

/**
 * 分頁的方向鍵：左右鍵與 Home／End 移動焦點，Enter 或空白鍵才切換（分頁內容要另外載入）
 * @param {KeyboardEvent} event - keydown 事件
 * @param {HTMLElement} container - 通知的容器
 */
const moveTabFocus = (event, container) => {
  const tabs = [...container.querySelectorAll('[data-notification-tab]')];
  const index = tabs.indexOf(event.target);
  const last = tabs.length - 1;
  const next = {
    ArrowLeft: index === 0 ? last : index - 1,
    ArrowRight: index === last ? 0 : index + 1,
    Home: 0,
    End: last,
  }[event.key];

  event.preventDefault();
  tabs.forEach((tab, i) => { tab.tabIndex = i === next ? 0 : -1; });
  tabs[next].focus();
};

const container = document.getElementById('notification');

if (container) {
  container.addEventListener('click', (event) => {
    const button = event.target.closest('[data-notification-mark-all]');
    if (button) {
      updateAllReadAsync(container, button);
      return;
    }

    const tab = event.target.closest('[data-notification-tab]');
    if (tab) {
      selectTab(container, tab);
    }
  });

  container.addEventListener('keydown', (event) => {
    if (event.target.matches('[data-notification-tab]') && TAB_KEYS.includes(event.key)) {
      moveTabFocus(event, container);
    }
  });

  // 關閉選單時把焦點離開的分頁還原，下次打開時 Tab 會先到選取中的分頁
  container.addEventListener('hidden.bs.dropdown', () => {
    container.querySelectorAll('[data-notification-tab]').forEach((tab) => {
      tab.tabIndex = tab.getAttribute('aria-selected') === 'true' ? 0 : -1;
    });
  });

  getNotificationsAsync(container);
}
