import { createApp } from 'vue';
import { escapeHtml, parseTimeline } from '/js/tools/timeline-core.js';
import { mountTimelineViewer } from '/js/tools/timeline-view.js';

/** 檔案與檢視狀態存在瀏覽器的 key */
const STORAGE_KEY = 'involver.timeline.v1';

/** 檔案大小上限：超過時多半不是時間軸，也會讓瀏覽器變慢 */
const MAX_FILE_SIZE = 5 * 1024 * 1024;

/**
 * 匯出的 HTML 沒有 site.css：補上檢視器用到的 M3 色彩角色（淺色與深色，數值同 site.css），以及基本版面。
 * 深色模式跟隨作業系統，用和網站相同的 data-bs-theme 屬性切換。
 */
const EXPORT_BASE_CSS = `
:root {
  --card-bg-color: #ffffff;
  --md-error: #ba1a1a;
  --md-on-surface: #201b17;
  --md-on-surface-variant: #50453b;
  --md-on-warning-container: #514701;
  --md-outline: #82756b;
  --md-outline-variant: #d2c4b9;
  --md-primary: #8d4f01;
  --md-scrim: #000000;
  --md-secondary-container: #efe0d5;
  --md-surface: #fff8f3;
  --md-surface-container-high: #eee7e1;
  --md-surface-container-low: #faf2ec;
  --md-warning-container: #ffe339;
  color-scheme: light;
}
:root[data-bs-theme="dark"] {
  --card-bg-color: #201b17;
  --md-error: #ffb4ab;
  --md-on-surface: #e9e1db;
  --md-on-surface-variant: #d2c4b9;
  --md-on-warning-container: #ffe339;
  --md-outline: #9c8e84;
  --md-outline-variant: #50453b;
  --md-primary: #ffb875;
  --md-secondary-container: #50453b;
  --md-surface: #18120d;
  --md-surface-container-high: #2e2925;
  --md-surface-container-low: #201b17;
  --md-warning-container: #514701;
  color-scheme: dark;
}
* { box-sizing: border-box; }
body {
  background: var(--md-surface);
  color: var(--md-on-surface);
  font-family: system-ui, -apple-system, "Segoe UI", "Noto Sans TC", "Microsoft JhengHei", sans-serif;
  line-height: 1.6;
  margin: 0;
  padding: 16px clamp(12px, 3vw, 32px) 32px;
}
h1 { font-size: 1.5rem; margin: 0 0 4px; }
.export-meta { color: var(--md-on-surface-variant); font-size: 0.875rem; margin: 0 0 16px; }
.export-footer { color: var(--md-on-surface-variant); font-size: 0.8125rem; margin-top: 24px; }
`;

/**
 * 讀取瀏覽器中儲存的檔案與檢視狀態；無痕模式或資料損毀時回傳 null。
 * @returns {{source: string, fileName: string, state: Object}|null} 儲存的資料
 */
const loadSaved = () => {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    const saved = raw ? JSON.parse(raw) : null;
    return saved && typeof saved.source === 'string' ? saved : null;
  } catch {
    return null;
  }
};

/**
 * 把檔案與檢視狀態存到瀏覽器；null 代表刪除。
 * @param {Object|null} value - 要儲存的資料
 */
const save = (value) => {
  try {
    if (value) {
      window.localStorage.setItem(STORAGE_KEY, JSON.stringify(value));
    } else {
      window.localStorage.removeItem(STORAGE_KEY);
    }
  } catch {
    // 儲存空間不足或被封鎖時仍可使用，只是重新整理後要重新開啟檔案
  }
};

/**
 * 讓瀏覽器下載文字檔。
 * @param {string} content - 檔案內容
 * @param {string} fileName - 檔名
 * @param {string} type - MIME type
 */
const downloadText = (content, fileName, type) => {
  const url = URL.createObjectURL(new Blob([content], { type: `${type};charset=utf-8` }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
};

/**
 * 產生安全的檔名（去掉 Windows / macOS 不允許的字元）。
 * @param {string} name - 原本的名稱
 * @returns {string} 不含副檔名的檔名
 */
const toFileName = (name) => (name || '時間軸').replace(/\.[^.]+$/, '').replace(/[\\/:*?"<>|\s]+/g, '_').slice(0, 40) || '時間軸';

/**
 * 從匯出的 HTML 取回原本的 Markdown；不是匯出的檔案時回傳 null。
 * @param {string} html - HTML 內容
 * @returns {string|null} Markdown
 */
const extractSourceFromHtml = (html) => {
  const doc = new DOMParser().parseFromString(html, 'text/html');
  const script = doc.getElementById('timeline-source');
  if (!script) {
    return null;
  }
  try {
    const source = JSON.parse(script.textContent);
    return typeof source === 'string' ? source : null;
  } catch {
    return null;
  }
};

/**
 * 把兩個 ES module 串成一段可以內嵌在 HTML 的程式：去掉 import 與 export 關鍵字。
 * 兩個檔案都只用 `export const` 匯出，import 也只有一行，見檔案開頭的說明。
 * @param {string[]} sources - 依相依順序排列的原始碼
 * @returns {string} 程式碼
 */
const bundleModules = (sources) => sources
  .map((code) => code
    .replace(/^import[^;]+;\s*$/gm, '')
    .replace(/^export const /gm, 'const '))
  .join('\n')
  .replace(/<\/(script)/gi, '<\\/$1');

/**
 * 產生可以單獨開啟、離線操作的 HTML 檔。
 * @param {string} source - 時間軸 Markdown
 * @param {string} title - 標題
 * @param {string[]} urls - 依序是 timeline-core.js、timeline-view.js、timeline-viewer.css 的網址（和網站上用的是同一份）
 * @returns {Promise<string>} HTML 文件
 */
const buildExportHtmlAsync = async (source, title, urls) => {
  const [core, view, css] = await Promise.all(urls.map(async (url) => {
    const response = await fetch(url, { cache: 'no-cache' });
    if (!response.ok) {
      throw new Error(`${url} ${response.status}`);
    }
    return response.text();
  }));
  // JSON 字串裡的 < 改成 <，內容不會提早結束 <script>
  const json = JSON.stringify(source).replace(/</g, '\\u003c');
  const timestamp = new Date().toLocaleString('zh-TW', { hour12: false });
  return `<!DOCTYPE html>
<html lang="zh-Hant" data-bs-theme="light">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${escapeHtml(title)}</title>
<script>
(() => {
  const media = window.matchMedia('(prefers-color-scheme: dark)');
  const apply = () => { document.documentElement.dataset.bsTheme = media.matches ? 'dark' : 'light'; };
  apply();
  media.addEventListener('change', apply);
})();
</script>
<style>${EXPORT_BASE_CSS}
${css}</style>
</head>
<body>
<h1>${escapeHtml(title)}</h1>
<p class="export-meta">匯出於 ${escapeHtml(timestamp)}・可以離線開啟。要修改內容，請改原本的 Markdown 檔後重新匯出；把這個檔案拖回時間軸檢視器也能取回 Markdown。</p>
<div id="timeline"></div>
<p class="export-footer">由 Involver 時間軸檢視器（https://involver.tw/Functions/Timeline）匯出</p>
<script type="application/json" id="timeline-source">${json}</script>
<script type="module">
${bundleModules([core, view])}
const source = JSON.parse(document.getElementById('timeline-source').textContent);
mountTimelineViewer(document.getElementById('timeline'), parseTimeline(source));
</script>
</body>
</html>
`;
};

const app = createApp({
  data() {
    return {
      exportUrls: [],
      fileName: '',
      formatUrl: '',
      isDragging: false,
      isPasting: false,
      notice: null,
      pasteText: '',
      sampleUrl: '',
      source: '',
      summary: null
    };
  },
  mounted() {
    const { dataset } = document.getElementById('timeline-tool');
    this.sampleUrl = dataset.sampleUrl;
    this.formatUrl = dataset.formatUrl;
    this.exportUrls = [dataset.coreUrl, dataset.viewUrl, dataset.cssUrl];
    // 檢視器的 DOM 不交給 Vue 管理，避免被重新繪製時清掉
    this.viewer = null;
    this.viewState = {};
    const saved = loadSaved();
    if (saved) {
      this.viewState = saved.state ?? {};
      this.load(saved.source, saved.fileName, { quiet: true });
    }
  },
  methods: {
    /**
     * 解析並顯示時間軸。
     * @param {string} source - Markdown
     * @param {string} fileName - 檔名
     * @param {{quiet?: boolean}} [options] - quiet 時不顯示開啟成功的提示
     * @returns {boolean} 是否成功開啟
     */
    load(source, fileName, options = {}) {
      const model = parseTimeline(source);
      if (!model.times.length) {
        const error = model.issues.find((i) => i.level === 'error');
        this.notice = { text: `「${fileName}」裡沒有可以顯示的時間點。${error ? error.message : ''}請對照格式說明檢查。`, isError: true };
        return false;
      }
      this.source = source;
      this.fileName = fileName;
      this.summary = {
        title: model.meta.title || fileName,
        people: model.people.length,
        times: model.times.length,
        events: model.events.length,
        problems: model.issues.filter((i) => i.level !== 'info').length,
        todos: model.todos.length
      };
      if (this.viewer) {
        this.viewer.update(model);
      } else {
        this.viewer = mountTimelineViewer(this.$refs.viewer, model, {
          state: this.viewState,
          onStateChange: (state) => {
            this.viewState = state;
            this.persist();
          }
        });
      }
      this.persist();
      if (!options.quiet) {
        this.notice = this.summary.problems
          ? { text: `已開啟「${this.summary.title}」，有 ${this.summary.problems} 個問題，請看「檢查」。`, isError: false }
          : { text: `已開啟「${this.summary.title}」。`, isError: false };
      }
      return true;
    },

    /** 把目前的檔案與檢視狀態存到瀏覽器 */
    persist() {
      save(this.source ? { source: this.source, fileName: this.fileName, state: this.viewState } : null);
    },

    /**
     * 讀取使用者選的檔案：Markdown 直接開啟，匯出的 HTML 取回裡面的 Markdown。
     * @param {File} file - 檔案
     */
    async readFileAsync(file) {
      if (!file) {
        return;
      }
      if (file.size > MAX_FILE_SIZE) {
        this.notice = { text: `「${file.name}」超過 5 MB，不像是時間軸檔案。`, isError: true };
        return;
      }
      const text = await file.text();
      if (/\.html?$/i.test(file.name) || /^\s*<!DOCTYPE html/i.test(text)) {
        const source = extractSourceFromHtml(text);
        if (source === null) {
          this.notice = { text: `「${file.name}」不是時間軸檢視器匯出的 HTML。`, isError: true };
          return;
        }
        this.load(source, file.name.replace(/\.html?$/i, '.md'));
        return;
      }
      this.load(text, file.name);
    },

    /**
     * 「開啟檔案」按鈕。
     * @param {Event} event - change 事件
     */
    async openFileAsync(event) {
      await this.readFileAsync(event.target.files?.[0]);
      event.target.value = '';
    },

    /**
     * 拖放檔案到頁面上。
     * @param {DragEvent} event - drop 事件
     */
    async dropFileAsync(event) {
      this.isDragging = false;
      await this.readFileAsync(event.dataTransfer?.files?.[0]);
    },

    /** 開啟虛構世界的範例檔 */
    async openSampleAsync() {
      try {
        const response = await fetch(this.sampleUrl);
        if (!response.ok) {
          throw new Error(String(response.status));
        }
        this.load(await response.text(), 'timeline-sample.md');
      } catch {
        this.notice = { text: '範例檔載入失敗，請稍後再試。', isError: true };
      }
    },

    /** 開啟貼上的文字 */
    applyPaste() {
      if (this.load(this.pasteText, '貼上的時間軸.md')) {
        this.isPasting = false;
        this.pasteText = '';
      }
    },

    /** 匯出可以離線開啟的 HTML */
    async exportHtmlAsync() {
      try {
        const html = await buildExportHtmlAsync(this.source, this.summary.title, this.exportUrls);
        downloadText(html, `${toFileName(this.summary.title)}.html`, 'text/html');
      } catch {
        this.notice = { text: '匯出失敗，請重新整理頁面後再試。', isError: true };
      }
    },

    /** 關閉檔案，並清除瀏覽器裡的暫存 */
    clear() {
      this.viewer?.destroy();
      this.viewer = null;
      this.source = '';
      this.fileName = '';
      this.summary = null;
      this.notice = null;
      save(null);
    }
  }
});

app.mount('#timeline-tool');
