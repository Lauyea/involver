import { sendJsonAsync } from '/js/api-client.js';

/**
 * 「加入清單」對話框（Issue #286）。全站共用一份，由 _Layout 在登入時載入。
 * 作品頁與作品卡片上帶 data-add-to-list 的按鈕都會開啟它；卡片可能由無限捲動後來才插入，所以用事件委派。
 * Vue（約 170 KB）在第一次開啟時才載入並掛載，沒用到的頁面不必下載；模板放在 <template data-content-list-dialog-template> 裡，
 * 載入期間先打開對話框，顯示 _ContentListDialogPartial 輸出的「載入中」。
 * 稍後觀看有變動時發出 content-list:watch-later 事件，讓卡片上的稍後觀看按鈕跟著更新。
 */

const LOGIN_PATH = '/Identity/Account/Login';

const dialogElement = document.querySelector('[data-content-list-dialog]');

/**
 * 載入 Vue 並掛載對話框的結果；第一次開啟前、或上次載入失敗時是 null
 * @type {Promise<Object>|null}
 */
let dialogPromise = null;

/**
 * 打開對話框的「加入清單」按鈕；對話框關著時是 null
 * @type {HTMLElement|null}
 */
let opener = null;

/**
 * 導向登入頁，登入後回到這一頁
 */
const redirectToLogin = () => {
  window.location.href = `${LOGIN_PATH}?returnUrl=${encodeURIComponent(window.location.pathname + window.location.search)}`;
};

/**
 * 判斷錯誤是不是未登入（sendJsonAsync 失敗時的訊息含狀態碼）
 * @param {Error} error - 錯誤
 * @returns {boolean} 是否為 401
 */
const isUnauthorized = (error) => error.message.endsWith(' 401');

/**
 * 建立對話框的 Vue app，掛載到 .modal-content（取代裡面的「載入中」）。
 * .modal-dialog 不能換掉：Bootstrap 打開時就記住了它
 * @param {Function} createApp - Vue 的 createApp
 * @returns {Object} 掛載後的元件
 */
const mountDialog = (createApp) => createApp({
  template: dialogElement.querySelector('template[data-content-list-dialog-template]').innerHTML,
  data() {
    return {
      contentType: 0,
      contentId: 0,
      title: '',
      // 每次開啟加一；較早開啟的請求晚回來時，用它判斷結果已經過時
      openCount: 0,
      lists: [],
      isLoading: false,
      isCreating: false,
      isSavingList: false,
      newTitle: '',
      newVisibility: '0',
      error: null,
      status: '',
    };
  },
  watch: {},
  computed: {},
  methods: {
    /**
     * 換成按下的那部作品，並載入自己的清單
     * @param {HTMLElement} button - 按下的「加入清單」按鈕，作品資訊在它的 data-* 上
     * @returns {Promise<void>}
     */
    async openAsync(button) {
      this.contentType = Number.parseInt(button.dataset.contentType, 10);
      this.contentId = Number.parseInt(button.dataset.contentId, 10);
      this.title = button.dataset.contentTitle;
      this.openCount += 1;
      this.lists = [];
      this.error = null;
      this.status = '';
      this.isCreating = false;
      await this.getListsAsync();
    },

    /**
     * 取得自己的清單，以及這部作品是否已經在裡面
     * @returns {Promise<void>}
     */
    async getListsAsync() {
      const openCount = this.openCount;
      this.isLoading = true;
      try {
        const query = new URLSearchParams({ contentType: this.contentType, contentId: this.contentId });
        const response = await fetch(`/api/v1/lists?${query}`, { credentials: 'same-origin' });
        if (response.status === 401) {
          redirectToLogin();
          return;
        }
        if (!response.ok) {
          throw new Error(`GET /api/v1/lists failed: ${response.status}`);
        }
        const lists = await response.json();
        // 關掉又開了另一部作品時，這份結果屬於上一部，不要蓋掉
        if (openCount === this.openCount) {
          this.lists = lists.map((list) => this.toListState(list));
        }
      } catch (error) {
        if (openCount === this.openCount) {
          this.error = '無法載入清單，請稍後再試';
        }
      } finally {
        if (openCount === this.openCount) {
          this.isLoading = false;
        }
      }
    },

    /**
     * 把 API 回傳的清單轉成對話框使用的狀態
     * @param {Object} list - API 回傳的清單
     * @returns {Object} 對話框的清單狀態
     */
    toListState(list) {
      return {
        ...list,
        key: list.listId === null ? 'watch-later' : String(list.listId),
        isSaving: false,
      };
    },

    /**
     * 稍後觀看有變動時通知頁面上的作品卡片
     * @param {Object} list - 清單狀態
     * @param {{contentType: number, contentId: number}} work - 送出請求時的作品；請求期間對話框可能已換成別部作品
     */
    notifyWatchLater(list, work) {
      if (list.kind !== 'WatchLater') {
        return;
      }
      document.dispatchEvent(new CustomEvent('content-list:watch-later', {
        detail: { ...work, listId: list.listId, itemId: list.itemId },
      }));
    },

    /**
     * 勾選時加入清單，取消勾選時移出
     * @param {Object} list - 清單狀態
     * @param {Event} event - change 事件
     * @returns {Promise<void>}
     */
    async updateMembershipAsync(list, event) {
      const shouldAdd = event.target.checked;
      const work = { contentType: this.contentType, contentId: this.contentId };
      // 送出中不停用勾選框（停用會讓鍵盤焦點掉到 body），改成還原這次的勾選
      if (list.isSaving) {
        event.target.checked = !shouldAdd;
        return;
      }

      list.isSaving = true;
      this.error = null;
      try {
        if (shouldAdd) {
          await this.createItemAsync(list, work);
          this.status = `已加入「${list.title}」`;
        } else {
          await sendJsonAsync(`/api/v1/lists/${list.listId}/items/${list.itemId}`, 'DELETE');
          list.itemId = null;
          this.status = `已從「${list.title}」移除`;
        }
        this.notifyWatchLater(list, work);
      } catch (error) {
        if (isUnauthorized(error)) {
          redirectToLogin();
          return;
        }
        event.target.checked = !shouldAdd;
        this.error = shouldAdd ? '加入失敗，請稍後再試' : '移除失敗，請稍後再試';
      } finally {
        list.isSaving = false;
      }
    },

    /**
     * 把作品加入清單；稍後觀看還沒建立時由伺服器建立
     * @param {Object} list - 清單狀態，成功後更新 listId 與 itemId
     * @param {{contentType: number, contentId: number}} work - 要加入的作品
     * @returns {Promise<void>}
     */
    async createItemAsync(list, work) {
      const url = list.listId === null
        ? '/api/v1/lists/watch-later/items'
        : `/api/v1/lists/${list.listId}/items`;
      const response = await sendJsonAsync(url, 'POST', work);
      const result = await response.json();
      list.listId = result.listId;
      list.itemId = result.itemId;
    },

    /**
     * 顯示新增清單的表單並把焦點移到名稱欄位
     */
    startCreating() {
      this.isCreating = true;
      this.newTitle = '';
      this.newVisibility = '0';
      this.$nextTick(() => this.$refs.newTitle?.focus());
    },

    /**
     * 收起新增清單的表單；表單移除後焦點會掉到 body（Esc 也關不掉對話框），所以移回「新增清單」按鈕
     */
    cancelCreating() {
      this.isCreating = false;
      this.$nextTick(() => this.$refs.createButton?.focus());
    },

    /**
     * 新增自訂清單，並把這部作品加進去
     * @returns {Promise<void>}
     */
    async createListAsync() {
      // 送出中不停用按鈕（停用會讓鍵盤焦點掉到 body），改成忽略重複的送出
      if (this.isSavingList) {
        return;
      }

      const title = this.newTitle.trim();
      if (title === '') {
        this.error = '請輸入清單名稱';
        return;
      }

      this.isSavingList = true;
      this.error = null;
      const work = { contentType: this.contentType, contentId: this.contentId };
      let list = null;
      try {
        const response = await sendJsonAsync('/api/v1/lists', 'POST', {
          title,
          visibility: Number.parseInt(this.newVisibility, 10),
        });
        this.lists.push(this.toListState(await response.json()));
        // 取回 reactive 的那一份，之後的修改才會更新畫面
        list = this.lists[this.lists.length - 1];
        this.isCreating = false;
        // 表單移除後焦點會掉到 body，移到剛建立的清單
        const key = list.key;
        this.$nextTick(() => document.getElementById(`content-list-dialog-list-${key}`)?.focus());
        list.isSaving = true;
        await this.createItemAsync(list, work);
        this.status = `已建立「${list.title}」並加入`;
      } catch (error) {
        if (isUnauthorized(error)) {
          redirectToLogin();
          return;
        }
        if (list === null && [409, 429].includes(error.response?.status)) {
          // 清單數量已達上限，或操作太頻繁：顯示伺服器的說明
          const body = await error.response.json().catch(() => null);
          this.error = body?.error ?? '建立清單失敗，請稍後再試';
          return;
        }
        this.error = list === null ? '建立清單失敗，請稍後再試' : '清單已建立，但加入作品失敗，請再勾選一次';
      } finally {
        if (list !== null) {
          list.isSaving = false;
        }
        this.isSavingList = false;
      }
    },
  },
}).mount(dialogElement.querySelector('.modal-content'));

/**
 * 取得掛載好的對話框元件；第一次呼叫時才載入 Vue，載入失敗時下次再試
 * @returns {Promise<Object>} 掛載後的元件
 */
const getDialogAsync = () => {
  dialogPromise ??= import('vue').then(({ createApp }) => mountDialog(createApp)).catch((error) => {
    dialogPromise = null;
    throw error;
  });
  return dialogPromise;
};

/**
 * 打開對話框；Vue 還沒載入時先顯示「載入中」
 * @param {HTMLElement} button - 按下的「加入清單」按鈕
 * @returns {Promise<void>}
 */
const openDialogAsync = async (button) => {
  const status = dialogElement.querySelector('[data-content-list-dialog-status]');
  if (status) {
    status.textContent = '載入中…';
  }
  opener = button;
  bootstrap.Modal.getOrCreateInstance(dialogElement).show();

  try {
    const dialog = await getDialogAsync();
    // 載入期間關掉了，或又從別部作品打開
    if (opener !== button) {
      return;
    }
    // 掛載時換掉了「載入中」的關閉按鈕；焦點原本在上面的話移回對話框，Esc 與 Tab 才有作用
    if (!dialogElement.contains(document.activeElement)) {
      dialogElement.focus();
    }
    await dialog.openAsync(button);
  } catch (error) {
    console.error('加入清單對話框載入失敗：', error);
    if (status) {
      status.textContent = '載入失敗，請關閉後再試一次。';
    }
  }
};

// 程式開啟的 modal 關閉時不會自動把焦點還給按鈕，要自己還
dialogElement?.addEventListener('hidden.bs.modal', () => {
  if (opener?.isConnected) {
    opener.focus();
  }
  opener = null;
});

document.addEventListener('click', (event) => {
  const button = event.target.closest('[data-add-to-list]');
  if (button && dialogElement) {
    openDialogAsync(button);
  }
});
