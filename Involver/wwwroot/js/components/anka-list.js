import { createApp } from 'vue';
import { createCountdownTimer, getCountdownEnd, getCountdownText } from '/js/countdown.js';

/** 留言區改到安價時在 document 上發出的事件（comments.js 的 notifyAnkaChanged） */
const ANKA_CHANGED_EVENT = 'involver:anka-changed';

/**
 * 建立章節的安價列表（Issue #420）
 * @param {HTMLElement} el - 掛載點
 * @returns {Object} Vue app
 */
const createAnkaListApp = (el) => createApp({
  data() {
    return {
      /** @type {Array<Object>} - 這一章的安價，依留言順序 */
      ankas: [],
      /** @type {number|null} - 作者最新的評論 ID；沒有評論時為 null（Issue #425） */
      latestAuthorCommentId: null,
      /** @type {number} - 倒數用的現在時間（毫秒時間戳記） */
      now: Date.now(),
      /** @type {number} - 最近一次載入的編號：連續載入時只採用最後一次的回應 */
      requestId: 0,
    };
  },
  watch: {
    hasOpenAnka(hasOpen) {
      if (hasOpen) {
        this.timer.start();
      } else {
        this.timer.stop();
      }
    },
  },
  computed: {
    /**
     * 有沒有開放中的安價，有的話才需要倒數
     * @returns {boolean} 是否有開放中的安價
     */
    hasOpenAnka() {
      return this.ankas.some(anka => anka.isOpen);
    },
  },
  created() {
    this.timer = createCountdownTimer(() => this.updateCountdown());
  },
  mounted() {
    document.addEventListener(ANKA_CHANGED_EVENT, this.getAnkasAsync);
    if (el.dataset.hasAnka === 'true') {
      this.getAnkasAsync();
    }
  },
  beforeUnmount() {
    document.removeEventListener(ANKA_CHANGED_EVENT, this.getAnkasAsync);
    this.timer.stop();
  },
  methods: {
    /**
     * 載入這一章的安價。失敗時保留現有的列表：留言區仍然看得到安價，不打擾讀者
     */
    async getAnkasAsync() {
      const requestId = ++this.requestId;
      try {
        const response = await fetch(`/api/v1/episodes/${el.dataset.episodeId}/ankas`);
        if (!response.ok) throw new Error(`Failed to fetch ankas: ${response.status}`);
        const { ankas, latestAuthorCommentId } = await response.json();
        if (requestId !== this.requestId) return;

        this.now = Date.now();
        this.ankas = ankas.map(anka => ({ ...anka, endsAt: getCountdownEnd(anka.remainingMilliseconds) }));
        this.latestAuthorCommentId = latestAuthorCommentId;
      } catch (error) {
        console.error(error);
      }
    },
    /**
     * 每秒更新倒數；時間到就先改成已截止，再重新載入（則數可能變多，作者也可能延長了截止時間）
     */
    updateCountdown() {
      this.now = Date.now();
      const expired = this.ankas.filter(anka => anka.isOpen && anka.endsAt <= this.now);
      if (expired.length === 0) return;

      expired.forEach(anka => {
        anka.isOpen = false;
      });
      this.getAnkasAsync();
    },
    /**
     * 剩餘時間
     * @param {Object} anka - 安價
     * @returns {string} 例如「9分 32秒」
     */
    getRemainingText(anka) {
      return getCountdownText(anka.endsAt, this.now);
    },
    /**
     * 安價的狀態
     * @param {Object} anka - 安價
     * @returns {string} 開放中、已截止或已抽選
     */
    getStatusText(anka) {
      if (anka.isDrawn) return '已抽選';
      return anka.isOpen ? '開放中' : '已截止';
    },
    /**
     * 留言的錨點，由 comments.js 載入留言所在的頁並捲過去
     * @param {number} commentId - 留言 ID
     * @returns {string} 例如 #comment-123
     */
    getCommentLink(commentId) {
      return `#comment-${commentId}`;
    },
    /**
     * 再點一次同一則時網址沒有變，瀏覽器不會發出 hashchange，要自己補上，換頁之後才跳得回去
     * @param {MouseEvent} event - 點擊；按著 Ctrl、Cmd 或 Shift 是要開新分頁或視窗，不處理
     * @param {number} commentId - 留言 ID
     */
    showComment(event, commentId) {
      if (event.ctrlKey || event.metaKey || event.shiftKey) return;
      if (window.location.hash === this.getCommentLink(commentId)) {
        window.dispatchEvent(new HashChangeEvent('hashchange'));
      }
    },
  },
});

document.querySelectorAll('[data-anka-list]:not([data-v-app])').forEach((el) => {
  createAnkaListApp(el).mount(el);
});
