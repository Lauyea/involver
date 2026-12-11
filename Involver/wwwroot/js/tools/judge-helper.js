import { createApp } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';
import { MAX_ITERATIONS, MAX_ROUNDS_LIMIT, MIN_ITERATIONS, nameOf } from '/js/tools/judge-engine.js';
import {
  JudgeSettingsError,
  MAX_FILE_BYTES,
  SECTIONS,
  TABLE_SIDES,
  createBattlePreset,
  createDefaults,
  createOption,
  createSettingsFile,
  createSettingsFileName,
  createSkill,
  describeSection,
  normalizeSettings,
  parseSettingsFile,
  toPlainSettings
} from '/js/tools/judge-settings.js';

/** 輸入存在瀏覽器的 key */
const STORAGE_KEY = 'involver.judgeHelper.v1';

/** 模擬失敗、又不是輸入錯誤時的訊息 */
const SIMULATION_FAILED = '模擬失敗，請重新整理頁面後再試一次。';

/** 對戰模擬的 Web Worker，第一次模擬時才建立 */
let simulationWorker = null;

/** 送給 Worker 的請求編號 */
let nextRequestId = 1;

/** 還在等 Worker 回覆的模擬：編號 → { resolve, reject } */
const pendingSimulations = new Map();

/**
 * 取得對戰模擬的 Worker；Worker 出錯時讓等待中的模擬失敗，下次再重新建立
 * @returns {Worker} Worker
 */
const getSimulationWorker = () => {
  if (simulationWorker) {
    return simulationWorker;
  }

  // import.meta.resolve 依 import map 取得帶版本號的網址
  simulationWorker = new Worker(import.meta.resolve('/js/tools/judge-worker.js'), { type: 'module' });
  simulationWorker.addEventListener('message', (event) => {
    const { id, result, error } = event.data ?? {};
    const pending = pendingSimulations.get(id);
    if (!pending) {
      return;
    }

    pendingSimulations.delete(id);
    if (error) {
      pending.reject(new Error(error));
    } else {
      pending.resolve(result);
    }
  });
  simulationWorker.addEventListener('error', (event) => {
    event.preventDefault();
    pendingSimulations.forEach((pending) => pending.reject(new Error(SIMULATION_FAILED)));
    pendingSimulations.clear();
    simulationWorker.terminate();
    simulationWorker = null;
  });
  return simulationWorker;
};

/**
 * 在使用者的瀏覽器背景執行對戰模擬（不經過伺服器）
 * @param {Object} request - 對戰設定
 * @returns {Promise<Object>} 模擬結果；輸入不合法時丟出說明
 */
const simulateInWorkerAsync = (request) => new Promise((resolve, reject) => {
  const id = nextRequestId++;
  pendingSimulations.set(id, { resolve, reject });
  getSimulationWorker().postMessage({ id, engineUrl: import.meta.resolve('/js/tools/judge-engine.js'), request });
});

/**
 * 讀取瀏覽器中儲存的輸入；無痕模式或資料損毀時回傳預設值
 * @returns {Object} 輸入
 */
const loadSaved = () => {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    return raw ? normalizeSettings(JSON.parse(raw)) : createDefaults();
  } catch {
    return createDefaults();
  }
};

/**
 * 呼叫判定 API（判定機率、結果表）；輸入不合法時丟出伺服器的說明
 * @param {string} path - /api/v1/judge 底下的路徑
 * @param {Object} body - 請求內容
 * @returns {Promise<Object>} 計算結果
 */
const createJudgeAsync = async (path, body) => {
  const response = await fetch(`/api/v1/judge/${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
    credentials: 'same-origin',
    body: JSON.stringify(body)
  });

  if (response.ok) {
    return response.json();
  }

  let message = '計算失敗，請稍後再試。';
  try {
    const data = await response.json();
    if (data && typeof data.message === 'string') {
      message = data.message;
    } else if (data && data.errors) {
      message = '輸入的格式不正確，請檢查數字欄位。';
    }
  } catch {
    // 回應不是 JSON 時用預設訊息
  }

  throw new Error(message);
};

/** 複製按鈕的提示計時器 */
const copyTimers = new WeakMap();

const root = document.getElementById('judge-helper');

const app = createApp({
  data() {
    const saved = loadSaved();
    return {
      tabs: [
        { key: 'check', label: '判定機率', icon: 'fa-solid fa-percent' },
        { key: 'table', label: '結果表', icon: 'fa-solid fa-table-list' },
        { key: 'battle', label: '對戰模擬', icon: 'fa-solid fa-khanda' }
      ],
      activeTab: 'check',
      check: saved.check,
      table: saved.table,
      battle: saved.battle,
      checkResult: null,
      checkedSettings: null,
      tableResult: null,
      battleResult: null,
      ruleCardWithOdds: false,
      isBusy: false,
      notice: null,
      pendingImport: null,
      minIterations: MIN_ITERATIONS,
      maxIterations: MAX_ITERATIONS,
      maxRounds: MAX_ROUNDS_LIMIT,
      tableSides: TABLE_SIDES,
      checkPresets: [
        { label: '2D6 ≥ 8', expression: '2D6', comparison: 'AtLeast', target: 8, opponent: '' },
        { label: '1D20 ≥ 15', expression: '1D20', comparison: 'AtLeast', target: 15, opponent: '' },
        { label: '2D50 ≥ 90', expression: '2D50', comparison: 'AtLeast', target: 90, opponent: '' },
        { label: '1D100 ≥ 90', expression: '1D100', comparison: 'AtLeast', target: 90, opponent: '' },
        { label: '200+10D10 對 190+10D10', expression: '200+10D10', comparison: 'AtLeast', target: null, opponent: '190+10D10' }
      ],
      battlePresets: [
        { key: 'small', label: '小數字（2D6）' },
        { key: 'fis', label: 'FIS 安科戰鬥（Saber 對 Rider）' }
      ]
    };
  },
  watch: {
    check: { deep: true, handler() { this.saveSettings(); } },
    table: { deep: true, handler() { this.saveSettings(); } },
    battle: { deep: true, handler() { this.saveSettings(); } }
  },
  computed: {
    /** 分布圖的替代文字 */
    chartLabel() {
      const result = this.checkResult;
      if (!result) {
        return '';
      }

      const top = [...result.bars].sort((a, b) => b.probability - a.probability)[0];
      const range = top.from === top.to ? `${top.from}` : `${top.from} 到 ${top.to}`;
      return `${result.expression} 的機率分布，從 ${result.min} 到 ${result.max}，最常出現 ${range}（${this.formatPercent(top.probability)}）`;
    },
    /** 下一次模擬要用的亂數種子（來自參數檔）；沒有時是 null */
    pendingSeed() {
      return Number.isInteger(this.battle.seed) ? this.battle.seed : null;
    },
    /** 只顯示到最後一個有機率的回合 */
    visibleRounds() {
      const histogram = this.battleResult?.roundHistogram ?? [];
      let last = histogram.length;
      while (last > 1 && histogram[last - 1].rate === 0) {
        last--;
      }

      return histogram.slice(0, last);
    },
    /** 回合數分布中最高的比例 */
    maxRoundRate() {
      return Math.max(...this.visibleRounds.map((b) => b.rate), 0);
    },
    /** 回合數分布的替代文字 */
    roundChartLabel() {
      if (!this.battleResult) {
        return '';
      }

      const top = [...this.visibleRounds].sort((a, b) => b.rate - a.rate)[0];
      return top ? `最常在第 ${top.round} 回合分出勝負（${this.formatPercent(top.rate)}），平均 ${this.formatNumber(this.battleResult.averageRounds)} 回合` : '';
    },
    /** 對戰結果的留言範本 */
    battleSnippets() {
      const comments = this.battleResult?.comments;
      if (!comments) {
        return [];
      }

      const names = this.battleResult.combatants.map((c) => c.name);
      return [
        { label: '每回合的戰鬥判定', text: comments.combat },
        { label: `${nameOf(names[0])}輸的時候`, text: comments.tableA },
        { label: `${nameOf(names[1])}輸的時候`, text: comments.tableB }
      ];
    },
    /** 給讀者看的規則說明（HTML 與純文字），依模擬當下的設定產生 */
    ruleCard() {
      const result = this.battleResult;
      if (!result) {
        return null;
      }

      return this.ruleCardWithOdds ? result.ruleCardWithOdds : result.ruleCard;
    }
  },
  mounted() {
    // 確認視窗關閉後（匯入或取消）清掉暫存的檔案內容，焦點回到「匯入參數檔」按鈕
    this.$refs.importModal.addEventListener('hidden.bs.modal', () => {
      this.pendingImport = null;
      this.$refs.importButton?.focus();
    });
  },
  methods: {
    /**
     * 切換分頁
     * @param {string} key - 分頁
     */
    selectTab(key) {
      this.activeTab = key;
      this.notice = null;
    },
    /**
     * 分頁的鍵盤操作：左右鍵、Home、End 切換並移動焦點
     * @param {KeyboardEvent} event - 鍵盤事件
     * @param {string} key - 目前的分頁
     */
    onTabKeydown(event, key) {
      const keys = this.tabs.map((t) => t.key);
      const index = keys.indexOf(key);
      const moves = { ArrowRight: index + 1, ArrowLeft: index - 1, Home: 0, End: keys.length - 1 };
      if (!(event.key in moves)) {
        return;
      }

      event.preventDefault();
      const next = keys[(moves[event.key] + keys.length) % keys.length];
      this.selectTab(next);
      this.$nextTick(() => document.getElementById(`judge-tab-${next}`)?.focus());
    },
    /** 把目前的輸入存到瀏覽器 */
    saveSettings() {
      try {
        window.localStorage.setItem(STORAGE_KEY, JSON.stringify(this.getPlainSettings()));
      } catch {
        // 儲存空間被封鎖時仍可正常使用，只是重新整理後不會保留
      }
    },
    /**
     * 目前的輸入（不含本機編號）
     * @returns {Object} 輸入
     */
    getPlainSettings() {
      return toPlainSettings({ check: this.check, table: this.table, battle: this.battle });
    },
    /**
     * 執行計算並處理忙碌狀態與錯誤
     * @param {Function} run - 實際的計算
     * @returns {Promise<void>}
     */
    async runAsync(run) {
      this.isBusy = true;
      this.notice = null;
      try {
        await run();
      } catch (error) {
        this.notice = { text: error.message, isError: true };
      } finally {
        this.isBusy = false;
      }
    },
    /**
     * 計算判定機率
     * @returns {Promise<void>}
     */
    async calculateCheckAsync() {
      await this.runAsync(async () => {
        const request = {
          expression: this.check.expression,
          comparison: this.check.comparison,
          target: Number.isFinite(this.check.target) ? this.check.target : null,
          opponentExpression: this.check.opponent || null
        };
        this.checkResult = await createJudgeAsync('probabilities', request);
        this.checkedSettings = request;
      });
    },
    /**
     * 套用判定機率的範例並計算
     * @param {Object} preset - 範例
     * @returns {Promise<void>}
     */
    async applyCheckPreset(preset) {
      this.check = { expression: preset.expression, comparison: preset.comparison, target: preset.target, opponent: preset.opponent };
      await this.calculateCheckAsync();
    },
    /**
     * 產生結果表
     * @returns {Promise<void>}
     */
    async buildTableAsync() {
      await this.runAsync(async () => {
        this.tableResult = await createJudgeAsync('tables', toPlainSettings(this.table));
      });
    },
    /** 新增一個結果 */
    addOption() {
      this.table.options.push(createOption('', 1));
    },
    /**
     * 刪除一個結果
     * @param {number} index - 第幾個
     */
    removeOption(index) {
      this.table.options.splice(index, 1);
    },
    /**
     * 新增一個技能
     * @param {number} side - 哪一方
     */
    addSkill(side) {
      this.battle.combatants[side].skills.push(createSkill({ name: `技能 ${this.battle.combatants[side].skills.length + 1}` }));
    },
    /**
     * 刪除一個技能
     * @param {number} side - 哪一方
     * @param {number} index - 第幾個
     */
    removeSkill(side, index) {
      this.battle.combatants[side].skills.splice(index, 1);
    },
    /**
     * 套用對戰範本
     * @param {string} key - 範本名稱
     */
    applyBattlePreset(key) {
      this.battle = createBattlePreset(key);
      this.battleResult = null;
    },
    /**
     * 執行對戰模擬：在這台裝置的瀏覽器背景計算，不經過伺服器
     * @returns {Promise<void>}
     */
    async simulateBattleAsync() {
      await this.runAsync(async () => {
        this.battleResult = await simulateInWorkerAsync(toPlainSettings(this.battle));
        // 參數檔的亂數種子只用來重現一次匯出時的結果，之後的模擬改回隨機
        this.battle.seed = null;
      });
    },
    /** 不用參數檔的亂數種子，下一次模擬改用隨機；按鈕會跟著消失，焦點移到「模擬」 */
    clearSeed() {
      this.battle.seed = null;
      this.$nextTick(() => this.$refs.simulateButton?.focus());
    },
    /** 把三個分頁目前的輸入下載成參數檔；模擬過的話一併記下亂數種子 */
    exportSettings() {
      const text = createSettingsFile(this.getPlainSettings(), this.battleResult?.seed ?? null);
      const url = URL.createObjectURL(new Blob([text], { type: 'application/json;charset=utf-8' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = createSettingsFileName();
      document.body.appendChild(link);
      link.click();
      link.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    },
    /** 打開選擇參數檔的視窗 */
    openImportPicker() {
      this.$refs.importInput.click();
    },
    /**
     * 讀取選好的參數檔，檢查後先顯示確認視窗，按「匯入」才套用
     * @param {Event} event - 檔案選擇事件
     * @returns {Promise<void>}
     */
    async readImportFileAsync(event) {
      const file = event.target.files?.[0];
      event.target.value = '';
      if (!file) {
        return;
      }

      this.notice = null;
      try {
        if (file.size > MAX_FILE_BYTES) {
          throw new JudgeSettingsError('這個檔案太大，不是判定助手的參數檔。');
        }

        const { settings, sections, issues } = parseSettingsFile(await file.text());
        this.pendingImport = {
          fileName: file.name,
          settings,
          issues,
          rows: SECTIONS.map(({ key, label }) => {
            const included = sections.includes(key);
            return {
              key,
              label,
              included,
              summary: included ? describeSection(key, settings) : '檔案裡沒有，保留目前的輸入'
            };
          })
        };
        bootstrap.Modal.getOrCreateInstance(this.$refs.importModal).show();
      } catch (error) {
        const text = error instanceof JudgeSettingsError ? error.message : '無法讀取這個檔案，請重新選擇。';
        this.notice = { text, isError: true };
      }
    },
    /** 套用確認視窗裡的參數檔：只取代檔案裡有的分頁，並清掉那些分頁的舊結果 */
    confirmImport() {
      const pending = this.pendingImport;
      if (!pending) {
        return;
      }

      const replaced = pending.rows.filter((row) => row.included);
      replaced.forEach(({ key }) => {
        this[key] = pending.settings[key];
      });
      if (replaced.some((row) => row.key === 'check')) {
        this.checkResult = null;
        this.checkedSettings = null;
      }

      if (replaced.some((row) => row.key === 'table')) {
        this.tableResult = null;
      }

      if (replaced.some((row) => row.key === 'battle')) {
        this.battleResult = null;
      }

      this.notice = { text: `已匯入「${pending.fileName}」：${replaced.map((row) => row.label).join('、')}。`, isError: false };
      bootstrap.Modal.getInstance(this.$refs.importModal)?.hide();
    },
    /**
     * 複製文字，並在按鈕旁顯示結果（同時是螢幕閱讀器的 live region）。
     * 有 HTML 時一併複製，貼進章節編輯器會保留表格；瀏覽器不支援時只複製純文字
     * @param {MouseEvent} event - 點擊事件
     * @param {string} text - 要複製的文字
     * @param {string} [html] - 同一段內容的 HTML
     * @returns {Promise<void>}
     */
    async copyTextAsync(event, text, html) {
      const button = event.currentTarget;
      const tip = button.nextElementSibling;
      let ok = false;
      if (html && typeof ClipboardItem === 'function' && navigator.clipboard?.write) {
        try {
          await navigator.clipboard.write([new ClipboardItem({
            'text/html': new Blob([html], { type: 'text/html' }),
            'text/plain': new Blob([text], { type: 'text/plain' })
          })]);
          ok = true;
        } catch {
          // 不支援 HTML 時改複製純文字
        }
      }

      if (!ok) {
        try {
          await navigator.clipboard.writeText(text);
          ok = true;
        } catch {
          ok = false;
        }
      }

      clearTimeout(copyTimers.get(button));
      tip.textContent = '';
      requestAnimationFrame(() => {
        tip.textContent = ok ? '已複製' : '無法複製，請手動選取';
      });
      copyTimers.set(button, setTimeout(() => {
        tip.textContent = '';
      }, 2000));
    },
    /**
     * 判斷長條是否在成功的範圍
     * @param {Object} bar - 長條
     * @returns {boolean} 是否成功
     */
    isBarSuccess(bar) {
      const target = this.checkedSettings?.target;
      if (!Number.isFinite(this.checkResult?.successProbability) || !Number.isFinite(target)) {
        return false;
      }

      return this.checkedSettings.comparison === 'AtLeast' ? bar.from >= target : bar.to <= target;
    },
    /**
     * 長條的高度
     * @param {number} value - 機率
     * @param {number} [max] - 最高的機率；不填時用分布圖的最高值
     * @returns {string} CSS 高度
     */
    barHeight(value, max) {
      const top = max ?? Math.max(...(this.checkResult?.bars ?? []).map((b) => b.probability), 0);
      return top > 0 ? `${Math.max(2, (value / top) * 100)}%` : '0';
    },
    /**
     * 長條的提示文字
     * @param {Object} bar - 長條
     * @returns {string} 提示文字
     */
    barTitle(bar) {
      const range = bar.from === bar.to ? `${bar.from}` : `${bar.from}～${bar.to}`;
      return `${range}：${this.formatPercent(bar.probability)}`;
    },
    /**
     * 百分比
     * @param {number} value - 0 到 1 的機率
     * @param {number} [digits=1] - 小數位數
     * @returns {string} 例如「76.9%」
     */
    formatPercent(value, digits = 1) {
      if (!Number.isFinite(value)) {
        return '—';
      }

      return `${(value * 100).toFixed(digits)}%`;
    },
    /**
     * 一般數字，最多一位小數
     * @param {number} value - 數字
     * @returns {string} 例如「6.2」
     */
    formatNumber(value) {
      return Number.isFinite(value) ? value.toLocaleString('zh-TW', { maximumFractionDigits: 1 }) : '—';
    }
  }
});

app.mount(root);
