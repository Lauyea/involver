import { sendJsonAsync } from '/js/api-client.js';

/**
 * 清單頁、「我的清單」與「喜歡的內容」的操作（Issue #286）：
 * 新增與編輯清單、刪除與復原清單、上移下移、移出作品、移除已觀看、取消喜歡。
 * 調整順序時移動既有的 DOM 節點並保留焦點，結果只用 role="status" 宣告一次。
 * 移出作品、移除已觀看、取消喜歡之後，畫面下方的「復原」列可以把最後一次的操作還原。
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
 * 清單數量已達上限（409）或操作太頻繁（429）時伺服器的說明
 * @param {Error} error - sendJsonAsync 的錯誤
 * @returns {Promise<string|null>} 說明；不是這兩種錯誤時為 null
 */
const getLimitMessageAsync = async (error) => {
  if (![409, 429].includes(error.response?.status)) {
    return null;
  }

  const body = await error.response.json().catch(() => null);
  return body?.error ?? null;
};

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

const undoSnackbar = document.querySelector('[data-undo-snackbar]');
const undoButton = undoSnackbar?.querySelector('[data-undo-action]');
const emptyState = document.querySelector('[data-list-empty]');

/**
 * 目前可以復原的操作；只保留最後一次。執行後回傳復原完要取得焦點的元素
 * @type {(() => Promise<HTMLElement|null>)|null}
 */
let undoAction = null;

/**
 * 復原的快捷鍵：Mac 是 ⌘Z，其他平台是 Ctrl+Z
 */
const UNDO_SHORTCUT = /Mac|iPhone|iPad/.test(navigator.userAgentData?.platform ?? navigator.platform ?? '') ? '⌘Z' : 'Ctrl+Z';

/**
 * 主要是觸控的裝置沒有鍵盤，不提示快捷鍵（與 site.css 的 .undo-snackbar__shortcut 同一個條件）
 */
const coarsePointer = matchMedia('(pointer: coarse)');

/**
 * 顯示「復原」列，取代前一次的操作，並宣告結果與快捷鍵。
 * 焦點留在清單裡，連續移出不會被打斷；鍵盤使用者按快捷鍵復原
 * @param {string} message - 顯示的訊息
 * @param {() => Promise<HTMLElement|null>} action - 按「復原」或快捷鍵時執行
 */
const showUndo = (message, action) => {
  if (!undoSnackbar) {
    return;
  }

  undoSnackbar.querySelector('[data-undo-text]').textContent = message;
  undoSnackbar.querySelector('[data-undo-shortcut]').textContent = UNDO_SHORTCUT;
  clearBusy(undoButton);
  undoAction = action;
  undoSnackbar.hidden = false;
  announce(coarsePointer.matches ? message : `${message}，按 ${UNDO_SHORTCUT} 可以復原`);
};

/**
 * 焦點是否在可以輸入文字的地方（這時 Ctrl+Z 是復原文字，不攔截）
 * @param {Element|null} element - 目前的焦點
 * @returns {boolean} 是否為輸入框
 */
const isTextInput = (element) => element instanceof HTMLTextAreaElement
  || element?.isContentEditable === true
  || (element instanceof HTMLInputElement && !['button', 'checkbox', 'radio', 'submit', 'reset'].includes(element.type));

/**
 * 隱藏「復原」列；焦點在復原列裡時移到主要內容，避免掉到 body
 */
const hideUndo = () => {
  undoAction = null;
  if (!undoSnackbar || undoSnackbar.hidden) {
    return;
  }

  const hadFocus = undoSnackbar.contains(document.activeElement);
  undoSnackbar.hidden = true;
  if (hadFocus) {
    document.querySelector('main')?.focus();
  }
};

/**
 * 執行「復原」；期間又移出別的作品時，不隱藏新的復原列
 * @returns {Promise<void>}
 */
const runUndoAsync = async () => {
  const action = undoAction;
  if (!action || markBusy(undoButton)) {
    return;
  }

  try {
    const focusTarget = await action();
    if (undoAction === action) {
      hideUndo();
    }
    focusTarget?.focus();
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    announce(e.message.endsWith(' 404') ? '作品已無法閱讀，無法復原' : '復原失敗，請稍後再試');
  } finally {
    clearBusy(undoButton);
  }
};

/**
 * 移出或放回作品後更新畫面：沒有作品時隱藏清單、顯示空狀態，並更新標題下的作品數
 * @param {HTMLElement} list - 清單
 */
const updateEmptyState = (list) => {
  const isEmpty = list.children.length === 0;
  list.hidden = isEmpty;
  if (emptyState) {
    emptyState.hidden = !isEmpty;
  }

  document.querySelectorAll('[data-work-count]').forEach((element) => {
    element.textContent = String(list.children.length);
  });
};

/**
 * 「移除已觀看」也會移掉不在畫面上（已無法閱讀）的作品，更新提示裡的數量，歸零時隱藏提示
 * @param {number} removedCount - 移掉的已無法閱讀作品數
 */
const updateUnavailableCount = (removedCount) => {
  const alert = document.querySelector('[data-unavailable-alert]');
  const count = alert?.querySelector('[data-unavailable-count]');
  if (!count || removedCount <= 0) {
    return;
  }

  const remaining = Math.max(0, Number.parseInt(count.textContent, 10) - removedCount);
  count.textContent = String(remaining);
  alert.hidden = remaining === 0;
};

/**
 * 加回清單的作品在伺服器上排在最後；在送出新順序前，把「最後一次存成功的順序」改成伺服器的實際順序，
 * 送出失敗時畫面才會還原成和伺服器一致
 * @param {HTMLElement} list - 清單
 * @param {HTMLElement[]} nodes - 剛加回清單的作品
 */
const markAppended = (list, nodes) => {
  const saved = [...[...list.children].filter((node) => !nodes.includes(node)), ...nodes];
  const state = saveStates.get(list);
  if (state) {
    state.saved = saved;
  } else {
    saveStates.set(list, { saving: false, dirty: false, saved });
  }
};

/**
 * 把節點放回清單的指定位置
 * @param {HTMLElement} list - 清單
 * @param {HTMLElement} node - 作品
 * @param {number} index - 原本的位置
 */
const insertAt = (list, node, index) => {
  list.insertBefore(node, list.children[index] ?? null);
};

/**
 * 作品的類型與 ID（加回清單用）
 * @param {HTMLElement} item - 作品，data-content-type 與 data-content-id 由伺服器產生
 * @returns {{contentType: number, contentId: number}} API 的內容
 */
const workOf = (item) => ({
  contentType: Number.parseInt(item.dataset.contentType, 10),
  contentId: Number.parseInt(item.dataset.contentId, 10),
});

/**
 * 移出作品後，焦點移到下一個（或上一個）作品的同一個按鈕，鍵盤使用者可以繼續操作；沒有其他作品時移到「復原」
 * @param {HTMLElement|null} next - 下一個或上一個作品
 * @param {string} selector - 按鈕的選擇器
 */
const focusAfterRemoval = (next, selector) => {
  const target = next?.querySelector(selector) ?? (undoSnackbar?.hidden === false ? undoButton : null);
  target?.focus();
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
    error.textContent = await getLimitMessageAsync(e) ?? '儲存失敗，請確認名稱與說明的長度後再試一次';
    clearBusy(submit);
  }
};

/**
 * 刪除清單後回到我的清單，頁面上方會顯示「復原」
 * @param {HTMLButtonElement} button - 刪除按鈕，data-delete-list 為清單 ID
 * @returns {Promise<void>}
 */
const deleteListAsync = async (button) => {
  const error = button.closest('.modal-content').querySelector('[data-form-error]');
  if (markBusy(button)) {
    return;
  }

  try {
    const listId = button.dataset.deleteList;
    await sendJsonAsync(`/api/v1/lists/${listId}`, 'DELETE');
    window.location.href = `/Lists?deleted=${encodeURIComponent(listId)}`;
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
 * 復原刪除的清單，成功後到清單頁
 * @param {HTMLButtonElement} button - 復原按鈕，data-restore-list 為清單 ID
 * @returns {Promise<void>}
 */
const addListBackAsync = async (button) => {
  if (markBusy(button)) {
    return;
  }

  const listId = button.dataset.restoreList;
  try {
    await sendJsonAsync(`/api/v1/lists/${listId}/restore`, 'POST');
    window.location.href = `/Lists/${encodeURIComponent(listId)}`;
  } catch (e) {
    if (isUnauthorized(e)) {
      redirectToLogin();
      return;
    }
    // 404：超過復原期限，或已經被永久清除
    announce(e.message.endsWith(' 404')
      ? '這個清單已超過復原期限，無法復原'
      : await getLimitMessageAsync(e) ?? '復原失敗，請稍後再試');
    clearBusy(button);
  }
};

/**
 * 把「移除已觀看」移掉的作品依原本的順序加回稍後觀看。
 * 作品已刪除或被封鎖（404）時略過；其他錯誤（網路、伺服器）時停下，剩下的作品留在「復原」列讓使用者再試一次
 * @param {HTMLElement} list - 清單，data-content-list 為清單 ID
 * @param {{node: HTMLElement, index: number}[]} entries - 移掉的作品與原本的位置，依位置由小到大
 * @returns {Promise<HTMLElement|null>} 復原後要取得焦點的按鈕
 */
const addWatchedItemsBackAsync = async (list, entries) => {
  const restored = [];
  const remaining = [];
  let skipped = 0;
  let failure = null;
  for (const entry of entries) {
    if (failure) {
      remaining.push(entry);
      continue;
    }

    try {
      const response = await sendJsonAsync(`/api/v1/lists/${list.dataset.contentList}/items`, 'POST', workOf(entry.node));
      const { itemId } = await response.json();
      entry.node.dataset.itemId = String(itemId);
      restored.push(entry);
    } catch (e) {
      if (isUnauthorized(e)) {
        throw e;
      }
      if (e.message.endsWith(' 404')) {
        skipped += 1;
      } else {
        failure = e;
        remaining.push(entry);
      }
    }
  }

  if (restored.length > 0) {
    // 依位置由小到大插入，每一部都會回到原本的位置
    restored.forEach(({ node, index }) => insertAt(list, node, index));
    updateEmptyState(list);
    updateMoveButtons(list);
    markAppended(list, restored.map(({ node }) => node));
  }

  if (failure) {
    showUndo(`還有 ${remaining.length} 部作品沒有放回`, () => addWatchedItemsBackAsync(list, remaining));
    announce(`已放回 ${restored.length} 部作品，${remaining.length} 部放回失敗，可以再按一次「復原」`);
  } else if (restored.length === 0) {
    announce('這些作品已無法閱讀，無法放回');
  } else {
    announce(skipped > 0
      ? `已放回 ${restored.length} 部作品，${skipped} 部已無法閱讀`
      : `已放回 ${restored.length} 部作品`);
  }

  if (restored.length > 0) {
    await saveOrderAsync(list);
  }
  return restored[0]?.node.querySelector('[data-remove-item]') ?? null;
};

/**
 * 移除稍後觀看裡加入之後看過的作品，並提供復原
 * @param {HTMLButtonElement} button - 移除已觀看按鈕，data-remove-watched 為清單 ID
 * @returns {Promise<void>}
 */
const deleteWatchedAsync = async (button) => {
  if (markBusy(button)) {
    return;
  }

  try {
    const response = await sendJsonAsync(`/api/v1/lists/${button.dataset.removeWatched}/watched-items`, 'DELETE');
    const { removed, itemIds } = await response.json();
    if (removed === 0) {
      announce('沒有加入之後看過的作品');
      clearBusy(button);
      return;
    }

    // 已無法閱讀的作品不在畫面上，也不能再加入，只處理畫面上的
    const removedIds = new Set(itemIds.map(String));
    const list = document.querySelector(`[data-content-list="${button.dataset.removeWatched}"]`);
    const entries = [...(list?.children ?? [])]
      .map((node, index) => ({ node, index }))
      .filter(({ node }) => removedIds.has(node.dataset.itemId));
    entries.forEach(({ node }) => node.remove());

    updateUnavailableCount(removed - entries.length);

    const message = `已移除 ${removed} 部看過的作品`;
    announce(message);
    if (list && entries.length > 0) {
      updateEmptyState(list);
      if (list.children.length > 0) {
        updateMoveButtons(list);
      }
      showUndo(message, () => addWatchedItemsBackAsync(list, entries));
    }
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
 * 移出一個作品，並提供復原（加回清單後排回原本的位置）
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

  const index = [...list.children].indexOf(item);
  const next = item.nextElementSibling ?? item.previousElementSibling;
  item.remove();
  clearBusy(button);
  updateEmptyState(list);
  if (list.children.length > 0) {
    updateMoveButtons(list);
  }

  const { title } = item.dataset;
  showUndo(`已將《${title}》移出清單`, async () => {
    // 加回去時排在最後，再送出畫面上的順序排回原本的位置
    const response = await sendJsonAsync(`/api/v1/lists/${list.dataset.contentList}/items`, 'POST', workOf(item));
    const { itemId } = await response.json();
    item.dataset.itemId = String(itemId);
    insertAt(list, item, index);
    updateEmptyState(list);
    updateMoveButtons(list);
    markAppended(list, [item]);
    announce(`已將《${title}》放回清單`);
    await saveOrderAsync(list);
    return button;
  });
  focusAfterRemoval(next, '[data-remove-item]');
};

/**
 * 取消喜歡，從「喜歡的內容」移除這一列，並提供復原（重新喜歡後放回原本的位置）
 * @param {HTMLButtonElement} button - 取消喜歡按鈕，data-unlike 為 API 網址
 * @returns {Promise<void>}
 */
const deleteLikeAsync = async (button) => {
  const item = button.closest('[data-title]');
  const list = item.parentElement;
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

  const index = [...list.children].indexOf(item);
  const next = item.nextElementSibling ?? item.previousElementSibling;
  item.remove();
  clearBusy(button);
  updateEmptyState(list);

  const { title } = item.dataset;
  showUndo(`已取消喜歡《${title}》`, async () => {
    await sendJsonAsync(button.dataset.unlike, 'PUT');
    insertAt(list, item, index);
    updateEmptyState(list);
    announce(`已重新喜歡《${title}》`);
    return button;
  });
  focusAfterRemoval(next, '[data-unlike]');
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

  const restoreButton = event.target.closest('[data-restore-list]');
  if (restoreButton) {
    addListBackAsync(restoreButton);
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
    return;
  }

  if (event.target.closest('[data-undo-action]')) {
    runUndoAsync();
    return;
  }

  if (event.target.closest('[data-undo-close]')) {
    hideUndo();
  }
});

// 復原列開著時：Ctrl+Z（Mac 為 ⌘Z）復原，Esc 關閉。輸入框裡的 Ctrl+Z 不攔截；對話框與側邊選單裡的按鍵交給它們處理
// （Bootstrap 在事件傳到 document 之前就關掉對話框，所以看事件來源，不看 .modal.show）
document.addEventListener('keydown', (event) => {
  if (!undoSnackbar || undoSnackbar.hidden || !undoAction || event.isComposing
    || event.target.closest?.('.modal, .offcanvas')) {
    return;
  }

  const isUndoKey = event.key.toLowerCase() === 'z' && (event.ctrlKey || event.metaKey) && !event.shiftKey && !event.altKey;
  if (isUndoKey && !isTextInput(document.activeElement)) {
    event.preventDefault();
    runUndoAsync();
    return;
  }

  if (event.key === 'Escape') {
    hideUndo();
  }
});
