import { createApp } from 'vue';
import { sendJsonAsync } from '/js/api-client.js';

/**
 * 作品頁的成員名單對話框（_NovelMembersDialogPartial，Issue #396）。
 * 由標題下方的成員按鈕或作者選單的「邀請成員」打開；網址帶 #members 時自動打開。
 * 第一次打開才掛載 Vue，每次打開都重新載入名單。需要確認的動作在對話框裡再問一次，不另外開視窗。
 */

const OPEN_HASH = '#members';
const OPEN_SELECTOR = '[data-novel-members-open], #novel-members-menu-button';

const dialogElement = document.querySelector('[data-novel-members-dialog]');

/**
 * 掛載後的 Vue 元件；第一次打開前是 null
 * @type {Object|null}
 */
let dialog = null;

/**
 * 建立對話框的 Vue app 並掛載
 * @returns {Object} 掛載後的元件
 */
const mountDialog = () => createApp({
  template: dialogElement.querySelector('template[data-novel-members-template]').innerHTML,
  data() {
    return {
      apiUrl: `/api/v1/novels/${dialogElement.dataset.novelId}`,
      opener: null,
      roster: null,
      // 正在確認的動作：'invite'、'leave' 或要移除的成員 ID；沒有時是 null
      confirming: null,
      isLoading: false,
      isSaving: false,
      error: null,
      status: '',
    };
  },
  watch: {},
  computed: {
    /**
     * 名單上的所有人，作者在最前面
     * @returns {Object[]} 作者與成員
     */
    people() {
      return [this.roster.author, ...this.roster.members];
    },
  },
  mounted() {
    // 程式開啟的 modal 關閉時不會自動把焦點還給按鈕，要自己還
    dialogElement.addEventListener('hidden.bs.modal', () => {
      if (this.opener?.isConnected) {
        this.opener.focus();
      }
    });
  },
  methods: {
    /**
     * 打開對話框並載入名單
     * @param {HTMLElement|null} opener - 按下的按鈕；由網址自動打開時是 null
     * @returns {Promise<void>}
     */
    async openAsync(opener) {
      this.opener = opener;
      this.confirming = null;
      this.error = null;
      this.status = '';
      bootstrap.Modal.getOrCreateInstance(dialogElement).show();
      await this.getMembersAsync();
    },

    /**
     * 取得成員名單
     * @returns {Promise<void>}
     */
    async getMembersAsync() {
      this.isLoading = this.roster === null;
      try {
        const response = await fetch(`${this.apiUrl}/members`, { credentials: 'same-origin' });
        if (!response.ok) {
          throw new Error(`GET ${this.apiUrl}/members failed: ${response.status}`);
        }
        this.setRoster(await response.json());
      } catch {
        this.roster = null;
        this.error = '無法載入名單，你可能已經不是成員。請重新整理頁面再試。';
      } finally {
        this.isLoading = false;
      }
    },

    /**
     * 更新名單，頁面上的成員按鈕也跟著更新人數
     * @param {Object} roster - API 回傳的名單
     */
    setRoster(roster) {
      this.roster = roster;
      const count = roster.members.length;
      const counter = document.querySelector('[data-novel-members-count]');
      if (counter) {
        counter.textContent = String(count);
        counter.closest('button').setAttribute('aria-label', `成員名單（${count} 位）`);
      }
    },

    /**
     * 顯示確認，並把焦點移到確認按鈕
     * @param {string} action - 'invite'、'leave' 或要移除的成員 ID
     */
    startConfirming(action) {
      this.confirming = action;
      this.error = null;
      this.status = '';
      this.$nextTick(() => {
        // v-for 裡的 ref 是陣列
        const button = [this.$refs.confirm].flat().find(Boolean);
        button?.focus();
      });
    },

    /**
     * 取消確認，焦點回到原本的按鈕；不移回去焦點會掉到 body，Esc 就關不掉對話框
     */
    cancelConfirming() {
      const action = this.confirming;
      this.confirming = null;
      this.$nextTick(() => dialogElement.querySelector(`[data-confirm-key="${CSS.escape(action)}"]`)?.focus());
    },

    /**
     * 執行會改資料的動作。送出中不停用按鈕（停用會讓鍵盤焦點掉到 body），改成忽略重複的送出
     * @param {Function} actionAsync - 要執行的動作
     * @param {string} errorMessage - 失敗時的說明
     * @returns {Promise<void>}
     */
    async runAsync(actionAsync, errorMessage) {
      if (this.isSaving) {
        return;
      }

      this.isSaving = true;
      this.error = null;
      this.status = '';
      try {
        await actionAsync();
      } catch {
        this.error = errorMessage;
      } finally {
        this.isSaving = false;
      }
    },

    /**
     * 產生新的邀請連結；原本有的話，舊連結失效
     * @returns {Promise<void>}
     */
    async createInviteAsync() {
      await this.runAsync(async () => {
        const response = await sendJsonAsync(`${this.apiUrl}/invite`, 'POST');
        this.setRoster(await response.json());
        this.confirming = null;
        this.status = '已產生新的邀請連結。';
        this.$nextTick(() => this.$refs.copyInvite?.focus());
      }, '產生連結失敗，請稍後再試');
    },

    /**
     * 複製邀請連結；瀏覽器不允許自動複製時選取文字，讓使用者自己複製
     * @returns {Promise<void>}
     */
    async copyInviteAsync() {
      try {
        await navigator.clipboard.writeText(this.roster.inviteUrl);
        this.status = '已複製邀請連結。';
      } catch {
        this.$refs.inviteUrl.select();
        this.status = '沒有複製成功，請手動複製選取的連結。';
      }
    },

    /**
     * 移除成員，邀請連結同時失效
     * @param {Object} person - 要移除的成員
     * @returns {Promise<void>}
     */
    async deleteMemberAsync(person) {
      await this.runAsync(async () => {
        const response = await sendJsonAsync(`${this.apiUrl}/members/${encodeURIComponent(person.id)}`, 'DELETE');
        this.setRoster(await response.json());
        this.confirming = null;
        this.status = `已移除「${person.name}」。`;
        this.$nextTick(() => this.$refs.title.focus());
      }, '移除失敗，請稍後再試');
    },

    /**
     * 退出作品。退出後能看到的內容和能不能發言都會改變，所以離開或重新載入頁面
     * @returns {Promise<void>}
     */
    async leaveNovelAsync() {
      await this.runAsync(async () => {
        const response = await sendJsonAsync(`${this.apiUrl}/members/me`, 'DELETE');
        const { redirectUrl } = await response.json();
        window.location.assign(redirectUrl);
      }, '退出失敗，請稍後再試');
    },

    /**
     * 頭像載入失敗時換成預設圖
     * @param {Event} event - 圖片的 error 事件
     */
    showFallbackAvatar(event) {
      const image = event.target;
      const fallback = dialogElement.dataset.fallbackAvatar;
      if (image.getAttribute('src') !== fallback) {
        image.src = fallback;
      }
    },
  },
}).mount(dialogElement);

/**
 * 打開對話框，第一次打開時才掛載
 * @param {HTMLElement|null} opener - 按下的按鈕
 */
const openDialog = (opener) => {
  dialog ??= mountDialog();
  dialog.openAsync(opener);
};

/**
 * 網址帶 #members 時打開對話框，並移除它，重新整理或回上一頁時才不會又打開
 */
const openFromHash = () => {
  if (window.location.hash !== OPEN_HASH) {
    return;
  }

  window.history.replaceState(window.history.state, '', window.location.pathname + window.location.search);
  openDialog(null);
};

if (dialogElement) {
  document.addEventListener('click', (event) => {
    const opener = event.target.closest(OPEN_SELECTOR);
    if (opener) {
      openDialog(opener);
    }
  });
  window.addEventListener('hashchange', openFromHash);
  openFromHash();
}
