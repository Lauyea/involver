import { sendJsonAsync } from '/js/api-client.js';

/**
 * 清單頁、「我的清單」與「喜歡的內容」的操作（Issue #286）：
 * 新增與編輯清單、刪除清單、上移下移、移出作品、移除已觀看、取消喜歡。
 * 調整順序時移動既有的 DOM 節點並保留焦點，結果只用 role="status" 宣告一次。
 */

const statusElement = document.querySelector('[data-list-status]');

/**
 * 以 role="status" 宣告結果
 * @param {string} message - 訊息
 */
const announce = (message) => {
  if (statusElement) {
    statusElement.textContent = message;
  }
};

/**
 * 判斷錯誤是不是未登入（sendJsonAsync 失敗時的訊息以狀態碼結尾）
 * @param {Error} error - 錯誤
 * @returns {boolean} 是否為 401
 */
const isUnauthorized = (error) => error.message.endsWith(' 401');

/**
 * 導向登入頁，登入後回到這一頁
 */
const redirectToLogin = () => {
  window.location.href = `/Identity/Account/Login?returnUrl=${encodeURIComponent(window.location.pathname)}`;
};

/**
 * 送出中標記按鈕。不用 disabled，因為停用會讓鍵盤焦點掉到 body
 * @param {HTMLButtonElement} button - 按鈕
 * @returns {boolean} 按鈕原本是否已在送出中（是的話這次點擊要忽略）
 */
const markBusy = (button) => {
  if (button.getAttribute('aria-disabled') === 'true') {
    return true;
  }

  button.setAttribute('aria-disabled', 'true');
  return false;
};

/**
 * 取消送出中的標記
 * @param {HTMLButtonElement} button - 按鈕
 */
const clearBusy = (button) => {
  button.removeAttribute('aria-disabled');
};

/**
 * 送出新增或編輯清單的表單
 * @param {HTMLFormElement} form - 表單，data-method 與 data-url 指定 API
 * @returns {Promise<void>}
 */
const submitListFormAsync = async (form) => {
  const error = form.querySelector('[data-form-error]');
  const submit = form.querySelector('[type="submit"]');
  const data = new FormData(form);
  const title = String(data.get('title') ?? '').trim();
  if (title === '') {
    error.textContent = '請輸入清單名稱';
    return;
  }

  if (markBusy(submit)) {
    return;
  }

  error.textContent = '';
  try {
    const response = await sendJsonAsync(form.dataset.url, form.dataset.method, {
      title,
      description: String(data.get('description') ?? ''),
      visibility: Number.parseInt(String(data.get('visibility')), 10),
    });
    // 新增後到新的清單頁；編輯後重新載入，顯示新的名稱與公開設定
    if (response.status === 201) {
      const { listId } = await response.json();
      window.location.href = `/Lists/${listId}`;
    } else {
      window.location.reload();
    }
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    error.textContent = '儲存失敗，請確認名稱與說明的長度後再試一次';
    clearBusy(submit);
  }
};

/**
 * 刪除清單後回到我的清單
 * @param {HTMLButtonElement} button - 刪除按鈕，data-delete-list 為清單 ID
 * @returns {Promise<void>}
 */
const deleteListAsync = async (button) => {
  const error = button.closest('.modal-content').querySelector('[data-form-error]');
  if (markBusy(button)) {
    return;
  }

  try {
    await sendJsonAsync(`/api/v1/lists/${button.dataset.deleteList}`, 'DELETE');
    window.location.href = '/Lists';
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    error.textContent = '刪除失敗，請稍後再試';
    clearBusy(button);
  }
};

/**
 * 移除稍後觀看裡加入之後看過的作品
 * @param {HTMLButtonElement} button - 移除已觀看按鈕，data-remove-watched 為清單 ID
 * @returns {Promise<void>}
 */
const deleteWatchedAsync = async (button) => {
  if (markBusy(button)) {
    return;
  }

  try {
    const response = await sendJsonAsync(`/api/v1/lists/${button.dataset.removeWatched}/watched-items`, 'DELETE');
    const { removed } = await response.json();
    if (removed > 0) {
      window.location.reload();
      return;
    }
    announce('沒有加入之後看過的作品');
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    announce('移除失敗，請稍後再試');
  }
  clearBusy(button);
};

/**
 * 把節點依序移到容器最後。支援 moveBefore() 時用它保留節點內的焦點，否則用 append()
 * @param {HTMLElement} container - 容器
 * @param {HTMLElement[]} nodes - 新的順序
 */
const reorderNodes = (container, nodes) => {
  const move = Object.hasOwn(Element.prototype, 'moveBefore')
    ? (node) => container.moveBefore(node, null)
    : (node) => container.append(node);
  nodes.forEach(move);
};

/**
 * 第一個不能上移、最後一個不能下移
 * @param {HTMLElement} list - 清單
 */
const updateMoveButtons = (list) => {
  const items = [...list.children];
  items.forEach((item, index) => {
    item.querySelector('[data-move="up"]').disabled = index === 0;
    item.querySelector('[data-move="down"]').disabled = index === items.length - 1;
  });
};

/**
 * 每個清單的儲存狀態：一次只送一個 PUT，送出中又調整時，完成後再送一次最新的順序。
 * 同時送出多個 PUT 時，伺服器可能先處理後送的那個，最後存下較舊的順序
 */
const saveStates = new WeakMap();

/**
 * 送出清單目前在畫面上的順序；已經在送出時只標記要再送一次
 * @param {HTMLElement} list - 清單，data-content-list 為清單 ID
 * @returns {Promise<void>}
 */
const saveOrderAsync = async (list) => {
  const state = saveStates.get(list) ?? { saving: false, dirty: false, saved: [...list.children] };
  saveStates.set(list, state);
  if (state.saving) {
    state.dirty = true;
    return;
  }

  state.saving = true;
  try {
    do {
      state.dirty = false;
      const order = [...list.children];
      await sendJsonAsync(`/api/v1/lists/${list.dataset.contentList}/items`, 'PUT', {
        itemIds: order.map((node) => Number.parseInt(node.dataset.itemId, 10)),
      });
      state.saved = order;
    } while (state.dirty);
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    // 還原到最後一次存成功的順序（被移出的作品不再放回）
    reorderNodes(list, state.saved.filter((node) => node.parentElement === list));
    updateMoveButtons(list);
    announce('調整順序失敗，已還原');
  } finally {
    state.saving = false;
  }
};

/**
 * 上移或下移一個作品，送出新的順序；失敗時還原
 * @param {HTMLElement} list - 清單，data-content-list 為清單 ID
 * @param {HTMLButtonElement} button - 上移或下移按鈕
 */
const updateOrder = (list, button) => {
  const item = button.closest('[data-item-id]');
  const before = [...list.children];
  const index = before.indexOf(item);
  const target = button.dataset.move === 'up' ? index - 1 : index + 1;
  if (target < 0 || target >= before.length) {
    return;
  }

  if (!saveStates.has(list)) {
    saveStates.set(list, { saving: false, dirty: false, saved: before });
  }

  const after = [...before];
  [after[index], after[target]] = [after[target], after[index]];
  reorderNodes(list, after);
  updateMoveButtons(list);
  // append() 會讓焦點離開移動的按鈕；移到邊界時按鈕停用，改把焦點放到另一個方向
  const focusTarget = button.disabled ? item.querySelector(`[data-move="${button.dataset.move === 'up' ? 'down' : 'up'}"]`) : button;
  focusTarget.focus();
  announce(`已將《${item.dataset.title}》移到第 ${target + 1} 個`);
  saveOrderAsync(list);
};

/**
 * 移出一個作品
 * @param {HTMLElement} list - 清單，data-content-list 為清單 ID
 * @param {HTMLButtonElement} button - 移出按鈕
 * @returns {Promise<void>}
 */
const deleteItemAsync = async (list, button) => {
  const item = button.closest('[data-item-id]');
  if (markBusy(button)) {
    return;
  }

  try {
    await sendJsonAsync(`/api/v1/lists/${list.dataset.contentList}/items/${item.dataset.itemId}`, 'DELETE');
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    clearBusy(button);
    announce('移出失敗，請稍後再試');
    return;
  }

  // 移出最後一個作品時重新載入，顯示空狀態與新的作品數
  if (list.children.length === 1) {
    window.location.reload();
    return;
  }

  // 焦點移到下一個（或上一個）作品的同一個按鈕，鍵盤使用者可以繼續操作
  const next = item.nextElementSibling ?? item.previousElementSibling;
  item.remove();
  updateMoveButtons(list);
  next?.querySelector('[data-remove-item]')?.focus();
  announce(`已將《${item.dataset.title}》移出清單`);
};

/**
 * 取消喜歡，從「喜歡的內容」移除這一列
 * @param {HTMLButtonElement} button - 取消喜歡按鈕，data-unlike 為 API 網址
 * @returns {Promise<void>}
 */
const deleteLikeAsync = async (button) => {
  const item = button.closest('[data-title]');
  if (markBusy(button)) {
    return;
  }

  try {
    await sendJsonAsync(button.dataset.unlike, 'DELETE');
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    clearBusy(button);
    announce('取消喜歡失敗，請稍後再試');
    return;
  }

  // 取消最後一個喜歡時重新載入，顯示空狀態與新的作品數
  if (item.parentElement.children.length === 1) {
    window.location.reload();
    return;
  }

  const next = item.nextElementSibling ?? item.previousElementSibling;
  item.remove();
  next?.querySelector('[data-unlike]')?.focus();
  announce(`已取消喜歡《${item.dataset.title}》`);
};

document.querySelectorAll('[data-list-form]').forEach((form) => {
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    submitListFormAsync(form);
  });
});

document.querySelectorAll('[data-content-list]').forEach((list) => {
  if (list.dataset.contentList === '') {
    return;
  }

  updateMoveButtons(list);
  list.addEventListener('click', (event) => {
    const move = event.target.closest('[data-move]');
    if (move) {
      updateOrder(list, move);
      return;
    }

    const remove = event.target.closest('[data-remove-item]');
    if (remove) {
      deleteItemAsync(list, remove);
    }
  });
});

document.addEventListener('click', (event) => {
  const deleteButton = event.target.closest('[data-delete-list]');
  if (deleteButton) {
    deleteListAsync(deleteButton);
    return;
  }

  const watchedButton = event.target.closest('[data-remove-watched]');
  if (watchedButton) {
    deleteWatchedAsync(watchedButton);
    return;
  }

  const unlikeButton = event.target.closest('[data-unlike]');
  if (unlikeButton) {
    deleteLikeAsync(unlikeButton);
  }
});
