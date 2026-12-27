import { createApp } from 'vue';
import { createCountdownTimer, getCountdownEnd, getCountdownText } from '/js/countdown.js';
import { VOTINGS_CHANGED_EVENT, openVoting } from '/js/voting-events.js';

/** 留言區改到安價時在 document 上發出的事件（comments.js 的 notifyAnkaChanged） */
const ANKA_CHANGED_EVENT = 'involver:anka-changed';

/**
 * 建立章節的安價與投票列表（Issue #420、#426）
 * @param {HTMLElement} el - 掛載點
 * @returns {Object} Vue app
 */
const createAnkaListApp = (el) => createApp({
  data() {
    return {
      /** @type {Array<Object>} - 這一章的安價，依留言順序 */
      ankas: [],
      /** @type {Array<Object>} - 這一章的投票，依建立順序；commentId 是 null 的是章節投票（Issue #426） */
      votings: [],
      /** @type {number|null} - 作者最新的評論 ID；沒有評論時為 null（Issue #425） */
      latestAuthorCommentId: null,
      /** @type {number} - 倒數用的現在時間（毫秒時間戳記） */
      now: Date.now(),
      /** @type {number} - 最近一次載入的編號：連續載入時只採用最後一次的回應 */
      requestId: 0,
    };
  },
  watch: {
    hasCountdown(hasCountdown) {
      if (hasCountdown) {
        this.timer.start();
      } else {
        this.timer.stop();
      }
    },
  },
  computed: {
    /**
     * 有沒有要倒數的安價或投票
     * @returns {boolean} 是否需要倒數
     */
    hasCountdown() {
      return [...this.ankas, ...this.votings].some(round => round.isOpen && round.endsAt !== null);
    },
    /**
     * 章節投票：屬於整章，排在列表最前面
     * @returns {Array<Object>} 投票
     */
    episodeVotings() {
      return this.votings.filter(voting => !voting.commentId);
    },
    /**
     * 評論裡的安價與投票，依評論順序。一則評論只有其中一種
     * @returns {Array<{commentId: number, anka: Object|undefined, voting: Object|undefined, index: number}>} index 是第幾個安價，留言沒有文字時當標題用
     */
    commentRounds() {
      return [
        ...this.ankas.map((anka, index) => ({ commentId: anka.commentId, anka, index })),
        ...this.votings.filter(voting => voting.commentId).map(voting => ({ commentId: voting.commentId, voting }))
      ].sort((a, b) => a.commentId - b.commentId);
    },
    /**
     * 要不要顯示列表。只有章節投票時不顯示：投票區就在下面，不必再列一次
     * @returns {boolean} 有安價或評論投票時為 true
     */
    isVisible() {
      return this.commentRounds.length > 0;
    },
  },
  created() {
    this.timer = createCountdownTimer(() => this.updateCountdown());
  },
  mounted() {
    document.addEventListener(ANKA_CHANGED_EVENT, this.getAnkasAsync);
    document.addEventListener(VOTINGS_CHANGED_EVENT, this.getAnkasAsync);
    if (el.dataset.hasRounds === 'true') {
      this.getAnkasAsync();
    }
  },
  beforeUnmount() {
    document.removeEventListener(ANKA_CHANGED_EVENT, this.getAnkasAsync);
    document.removeEventListener(VOTINGS_CHANGED_EVENT, this.getAnkasAsync);
    this.timer.stop();
  },
  methods: {
    /**
     * 載入這一章的安價與投票。失敗時保留現有的列表：留言區仍然看得到，不打擾讀者
     */
    async getAnkasAsync() {
      const requestId = ++this.requestId;
      try {
        const response = await fetch(`/api/v1/episodes/${el.dataset.episodeId}/ankas`);
        if (!response.ok) throw new Error(`Failed to fetch ankas: ${response.status}`);
        const { ankas, votings, latestAuthorCommentId } = await response.json();
        if (requestId !== this.requestId) return;

        this.now = Date.now();
        this.ankas = ankas.map(anka => ({ ...anka, endsAt: getCountdownEnd(anka.remainingMilliseconds) }));
        this.votings = votings.map(voting => ({
          ...voting,
          endsAt: voting.remainingMilliseconds === null ? null : getCountdownEnd(voting.remainingMilliseconds)
        }));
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
      const expired = [...this.ankas, ...this.votings]
        .filter(round => round.isOpen && round.endsAt !== null && round.endsAt <= this.now);
      if (expired.length === 0) return;

      expired.forEach(round => {
        round.isOpen = false;
      });
      this.getAnkasAsync();
    },
    /**
     * 剩餘時間
     * @param {Object} round - 安價或投票
     * @returns {string} 例如「9分 32秒」
     */
    getRemainingText(round) {
      return getCountdownText(round.endsAt, this.now);
    },
    /**
     * 打開投票對話框，讀完正文就能投，不必先往下找評論
     * @param {MouseEvent} event - 點擊；按著 Ctrl、Cmd 或 Shift 是要開新分頁或視窗，不處理
     * @param {Object} voting - 投票
     */
    showVoting(event, voting) {
      if (event.ctrlKey || event.metaKey || event.shiftKey) return;
      event.preventDefault();
      openVoting(voting.votingId, event.currentTarget);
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
