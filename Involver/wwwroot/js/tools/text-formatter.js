import { createApp } from 'vue';
import {
  BLANK_LINE_MODES,
  CJK_CHARS_PER_MINUTE,
  INDENT_MODES,
  RULES,
  countText,
  createDefaultOptions,
  createUndo,
  formatText,
  normalizeOptions
} from '/js/tools/text-formatter-core.js';

/** 草稿與設定存在瀏覽器的 key */
const STORAGE_KEY = 'involver.textFormatter.v1';

/** 輸入停止多久後才存草稿（毫秒），避免每打一個字就寫一次 localStorage */
const SAVE_DELAY = 500;

/** 「已複製」訊息顯示的時間（毫秒） */
const COPY_MESSAGE_DURATION = 2000;

/** 範例文字：每條規則都有可以修正的地方 */
const SAMPLE_TEXT = [
  '  他說:"你好,我是Tom...今天是第２天了!"',
  '',
  '',
  '',
  '她笑著回答:\'真的嗎?\'(大概吧)   ',
  '我們走了3公里,買了5杯coffee.',
  ''
].join('\n');

/**
 * 讀取瀏覽器中儲存的草稿與設定；無痕模式或資料損毀時回傳 null。
 * @returns {{source: string, options: Object, includePunctuation: boolean}|null} 儲存的狀態
 */
const loadSaved = () => {
  try {
    const raw = JSON.parse(window.localStorage.getItem(STORAGE_KEY) ?? 'null');
    if (!raw || typeof raw !== 'object') {
      return null;
    }
    return {
      source: typeof raw.source === 'string' ? raw.source : '',
      options: normalizeOptions(raw.options),
      includePunctuation: raw.includePunctuation === true
    };
  } catch {
    return null;
  }
};

/**
 * 把草稿與設定存到瀏覽器。
 * @param {{source: string, options: Object, includePunctuation: boolean}} state - 要儲存的狀態
 */
const saveState = (state) => {
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
  } catch {
    // 儲存空間已滿或被封鎖時仍可正常使用，只是重新整理後不會保留
  }
};

/** 數字加上千分位 */
const numberFormat = new Intl.NumberFormat('zh-TW');

const saved = loadSaved();

const app = createApp({
  data() {
    return {
      source: saved?.source ?? '',
      options: saved?.options ?? createDefaultOptions(),
      includePunctuation: saved?.includePunctuation ?? false,
      // 取代或清除原文後可以復原：{ text: 原本的原文, after: 換掉後的原文, message }
      undo: null,
      copyState: '',
      blankLineModes: BLANK_LINE_MODES,
      indentModes: INDENT_MODES,
      cjkPerMinute: CJK_CHARS_PER_MINUTE
    };
  },
  watch: {
    source(value) {
      // 使用者接著修改原文後，復原就會蓋掉新打的字，所以不再提供
      if (this.undo && value !== this.undo.after) {
        this.undo = null;
      }
      this.scheduleSave();
    },
    options: {
      handler() {
        this.scheduleSave();
      },
      deep: true
    },
    includePunctuation() {
      this.scheduleSave();
    }
  },
  computed: {
    result() {
      return formatText(this.source, this.options);
    },
    stats() {
      return countText(this.result.text);
    },
    mainCount() {
      return this.includePunctuation ? this.stats.charactersWithPunctuation : this.stats.characters;
    },
    readingTime() {
      const minutes = this.stats.readingMinutes;
      if (this.stats.charactersWithPunctuation === 0) {
        return '—';
      }
      if (minutes < 1) {
        return '不到 1 分鐘';
      }
      const rounded = Math.round(minutes);
      if (rounded < 60) {
        return `約 ${rounded} 分鐘`;
      }
      const rest = rounded % 60;
      return `約 ${Math.floor(rounded / 60)} 小時${rest ? ` ${rest} 分鐘` : ''}`;
    },
    /** 每條規則加上這次的修改處數說明 */
    ruleViews() {
      return RULES.map((rule) => {
        const { enabled, count } = this.result.results.find((result) => result.id === rule.id);
        let status = '';
        if (this.source.trim() !== '') {
          if (enabled) {
            status = count > 0 ? `改了 ${count} 處` : '沒有需要修改的地方';
          } else if (count > 0) {
            status = `可修正 ${count} 處`;
          }
        }
        return { ...rule, status, isChanged: enabled && count > 0 };
      });
    },
    resultSummary() {
      if (this.source.trim() === '') {
        return '';
      }
      return this.result.totalCount > 0 ? `共修改 ${this.formatNumber(this.result.totalCount)} 處` : '沒有需要修改的地方';
    },
    canReplace() {
      return this.source !== '' && this.result.text !== this.source;
    },
    copyMessage() {
      if (this.copyState === 'copied') {
        return '已複製';
      }
      return this.copyState === 'failed' ? '無法存取剪貼簿，已選取整理結果，請按 Ctrl+C（手機請長按）複製。' : '';
    }
  },
  mounted() {
    // 頁面關閉前把還沒存的草稿存起來
    window.addEventListener('pagehide', () => this.saveNow());
  },
  methods: {
    /**
     * 數字加上千分位。
     * @param {number} value - 數字
     * @returns {string} 格式化後的文字
     */
    formatNumber(value) {
      return numberFormat.format(value);
    },
    scheduleSave() {
      clearTimeout(this.saveTimer);
      this.saveTimer = setTimeout(() => this.saveNow(), SAVE_DELAY);
    },
    saveNow() {
      clearTimeout(this.saveTimer);
      saveState({ source: this.source, options: this.options, includePunctuation: this.includePunctuation });
    },
    /**
     * 換掉原文，並記下原本的內容讓使用者可以復原。
     * @param {string} text - 新的原文
     * @param {string} message - 顯示在復原按鈕旁的說明
     */
    setSourceWithUndo(text, message) {
      if (text === this.source) {
        return;
      }
      this.undo = createUndo(this.undo, this.source, text, message);
      this.source = text;
    },
    fillSample() {
      this.setSourceWithUndo(SAMPLE_TEXT, '已填入範例。');
    },
    clearSource() {
      this.setSourceWithUndo('', '已清除原文。');
    },
    replaceSource() {
      this.setSourceWithUndo(this.result.text, '已用整理結果取代原文。');
    },
    restoreUndo() {
      if (this.undo) {
        this.source = this.undo.text;
        this.undo = null;
      }
    },
    /**
     * 複製整理結果到剪貼簿，並在按鈕旁顯示結果。
     */
    async copyResultAsync() {
      clearTimeout(this.copyTimer);
      this.copyState = '';
      try {
        await navigator.clipboard.writeText(this.result.text);
        this.copyState = 'copied';
      } catch {
        // 剪貼簿被拒絕時（例如部分 App 內建的瀏覽器），幫使用者選取整理結果，讓他自己複製；說明留著直到下一次複製
        this.copyState = 'failed';
        this.$refs.result.focus();
        this.$refs.result.select();
        return;
      }
      this.copyTimer = setTimeout(() => {
        this.copyState = '';
      }, COPY_MESSAGE_DURATION);
    }
  }
});

app.mount('#text-formatter');
