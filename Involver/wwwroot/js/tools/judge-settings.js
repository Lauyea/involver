/**
 * 判定助手的參數：預設值、範本、整理讀進來的資料，以及參數檔的匯出與匯入檢查。
 * 不碰 DOM 也不依賴 Vue，頁面（judge-helper.js）與 node 的測試（Tools/JudgeTrial/tests）共用同一份。
 */

/** 參數檔的版本；格式改變時加一，舊版的檔案仍要能匯入 */
export const EXPORT_VERSION = 1;

/** 結果表與傷害-迴避表可選的骰子 */
export const TABLE_SIDES = [4, 6, 8, 10, 12, 20, 100];

/** 參數檔最大的大小（位元組）；正常的參數檔只有幾 KB */
export const MAX_FILE_BYTES = 1024 * 1024;

/** 結果表最多幾個結果 */
export const MAX_OPTIONS = 20;

/** 每一方最多幾個技能 */
export const MAX_SKILLS = 8;

/** 參數檔的三個區塊，依分頁的順序 */
export const SECTIONS = [
  { key: 'check', label: '判定機率' },
  { key: 'table', label: '結果表' },
  { key: 'battle', label: '對戰模擬' }
];

/** 對戰雙方的稱呼 */
const SIDE_LABELS = ['第一方', '第二方'];

/** 給選項、技能用的本機編號，只用來當 Vue 的 key 與 label 的 id */
let nextLocalId = 1;

/**
 * 參數檔不能匯入時的錯誤，message 是給使用者看的說明
 */
export class JudgeSettingsError extends Error {
  /**
   * @param {string} message - 給使用者看的說明
   */
  constructor(message) {
    super(message);
    this.name = 'JudgeSettingsError';
  }
}

/**
 * 建立結果表的一個選項
 * @param {string} [label] - 結果
 * @param {number} [weight] - 權重
 * @returns {Object} 選項
 */
export const createOption = (label = '', weight = 1) => ({ id: nextLocalId++, label, weight });

/**
 * 建立一個技能
 * @param {Object} [values] - 預設值
 * @returns {Object} 技能
 */
export const createSkill = (values = {}) => ({
  id: nextLocalId++,
  name: '',
  startRound: 1,
  duration: 1,
  combatBonus: 0,
  combatPercent: 100,
  damageBonus: '',
  extraHits: '',
  ...values
});

/**
 * 對戰範本：作者在《Fate/ if Somewhere》用過的規則，以及「用小的數字」的版本
 * @param {string} key - 範本名稱
 * @returns {Object} 對戰設定
 */
export const createBattlePreset = (key) => {
  if (key === 'fis') {
    return {
      combatants: [
        {
          name: 'Saber',
          hp: 400,
          combat: '200+10D10',
          damage: '11D10',
          skills: [createSkill({ name: '煽動', startRound: 3, duration: 3, combatBonus: 60, damageBonus: '3D10' })]
        },
        {
          name: 'Rider',
          hp: 400,
          combat: '190+10D10',
          damage: '11D10',
          skills: [createSkill({ name: '布西法拉斯', startRound: 4, duration: 3, combatBonus: 105, damageBonus: '6D10' })]
        }
      ],
      table: { sides: 10, evadeFaces: 1, criticalFaces: 1, criticalSuccessCounters: true, criticalFailDoubles: true },
      tieRule: 'NoDamage',
      maxRounds: 20,
      iterations: 5000
    };
  }

  return {
    combatants: [
      { name: '主角', hp: 10, combat: '2D6+1', damage: '1D6', skills: [createSkill({ name: '必殺技', startRound: 3, duration: 1, combatBonus: 2, damageBonus: '1D6' })] },
      { name: '魔獸', hp: 14, combat: '2D6', damage: '1D6+1', skills: [] }
    ],
    table: { sides: 6, evadeFaces: 1, criticalFaces: 1, criticalSuccessCounters: true, criticalFailDoubles: true },
    tieRule: 'NoDamage',
    maxRounds: 20,
    iterations: 5000
  };
};

/**
 * 預設的輸入
 * @returns {Object} 判定機率、結果表、對戰的輸入
 */
export const createDefaults = () => ({
  check: { expression: '2D6', comparison: 'AtLeast', target: 8, opponent: '' },
  table: {
    title: '結果呢？',
    sides: 10,
    includeCritical: true,
    options: [createOption('成功', 6), createOption('成功，但付出代價', 2), createOption('失敗', 1)]
  },
  battle: createBattlePreset('small')
});

/**
 * 是否為一般物件（不是陣列或 null）
 * @param {*} value - 值
 * @returns {boolean} 是否為物件
 */
const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);

/**
 * 建立讀取欄位的小工具：欄位缺少或型別不對時回傳預設值，並把欄位名稱交給 report
 * @param {Function} report - 記下有問題的欄位名稱
 * @returns {Object} 讀取各種型別的函式
 */
const createReader = (report) => {
  const read = (isValid) => (value, fallback, label) => {
    if (isValid(value)) {
      return value;
    }

    report(label);
    return fallback;
  };

  return {
    text: read((value) => typeof value === 'string'),
    number: read(Number.isFinite),
    flag: read((value) => typeof value === 'boolean'),
    oneOf: (value, allowed, fallback, label) => read((v) => allowed.includes(v))(value, fallback, label),
    /** 可以不填（null）的數字 */
    optionalNumber: (value, isValid, label) => {
      if (value === undefined || value === null) {
        return null;
      }

      return read(isValid)(value, null, label);
    }
  };
};

/**
 * 整理判定機率的輸入
 * @param {Object} raw - 讀進來的資料
 * @param {Object} defaults - 預設值
 * @param {Object} reader - createReader 的結果
 * @returns {Object} 判定機率的輸入
 */
const normalizeCheck = (raw, defaults, reader) => ({
  expression: reader.text(raw.expression, defaults.expression, '判定機率的算式'),
  comparison: reader.oneOf(raw.comparison, ['AtLeast', 'AtMost'], defaults.comparison, '判定機率的成功條件'),
  target: reader.optionalNumber(raw.target, Number.isFinite, '判定機率的門檻'),
  opponent: raw.opponent === undefined || raw.opponent === null ? '' : reader.text(raw.opponent, '', '判定機率的對手')
});

/**
 * 整理結果表的輸入
 * @param {Object} raw - 讀進來的資料
 * @param {Object} defaults - 預設值
 * @param {Object} reader - createReader 的結果
 * @param {Function} report - 記下有問題的欄位名稱
 * @returns {Object} 結果表的輸入
 */
const normalizeTable = (raw, defaults, reader, report) => {
  let options = defaults.options;
  if (Array.isArray(raw.options) && raw.options.length > 0) {
    if (raw.options.length > MAX_OPTIONS) {
      report(`結果表的結果（最多 ${MAX_OPTIONS} 個，之後的沒有匯入）`);
    }

    options = raw.options.slice(0, MAX_OPTIONS).map((o, index) => {
      const option = isObject(o) ? o : {};
      return createOption(
        reader.text(option.label, '', `結果表第 ${index + 1} 個結果的名稱`),
        reader.number(option.weight, 1, `結果表第 ${index + 1} 個結果的權重`));
    });
  } else {
    report('結果表的結果');
  }

  return {
    title: raw.title === undefined || raw.title === null ? '' : reader.text(raw.title, '', '結果表的標題'),
    sides: reader.oneOf(raw.sides, TABLE_SIDES, defaults.sides, '結果表的骰子'),
    includeCritical: reader.flag(raw.includeCritical, defaults.includeCritical, '結果表的大成功／大失敗'),
    options
  };
};

/**
 * 整理對戰的一方
 * @param {Object} raw - 讀進來的資料
 * @param {Object} defaults - 這一方的預設值
 * @param {string} side - 「第一方」或「第二方」
 * @param {Object} reader - createReader 的結果
 * @param {Function} report - 記下有問題的欄位名稱
 * @returns {Object} 這一方的設定
 */
const normalizeCombatant = (raw, defaults, side, reader, report) => {
  let skills = [];
  if (Array.isArray(raw.skills)) {
    if (raw.skills.length > MAX_SKILLS) {
      report(`${side}的技能（最多 ${MAX_SKILLS} 個，之後的沒有匯入）`);
    }

    skills = raw.skills.slice(0, MAX_SKILLS).map((s, index) => {
      const skill = isObject(s) ? s : {};
      const label = `${side}技能 ${index + 1} 的`;
      return createSkill({
        name: reader.text(skill.name, '', `${label}名稱`),
        startRound: reader.number(skill.startRound, 1, `${label}第幾回合`),
        duration: reader.number(skill.duration, 1, `${label}持續回合`),
        combatBonus: reader.number(skill.combatBonus, 0, `${label}戰鬥 +`),
        combatPercent: reader.number(skill.combatPercent, 100, `${label}戰鬥倍率`),
        damageBonus: reader.text(skill.damageBonus, '', `${label}傷害 +`),
        extraHits: reader.text(skill.extraHits, '', `${label}額外判定`)
      });
    });
  } else if (raw.skills !== undefined) {
    report(`${side}的技能`);
  }

  return {
    name: reader.text(raw.name, defaults.name, `${side}的名稱`),
    hp: reader.number(raw.hp, defaults.hp, `${side}的體力`),
    combat: reader.text(raw.combat, defaults.combat, `${side}的戰鬥`),
    damage: reader.text(raw.damage, defaults.damage, `${side}的傷害`),
    skills
  };
};

/**
 * 整理對戰模擬的輸入
 * @param {Object} raw - 讀進來的資料
 * @param {Object} defaults - 預設值
 * @param {Object} reader - createReader 的結果
 * @param {Function} report - 記下有問題的欄位名稱
 * @returns {Object} 對戰模擬的輸入
 */
const normalizeBattle = (raw, defaults, reader, report) => {
  let combatants = defaults.combatants;
  if (Array.isArray(raw.combatants) && raw.combatants.length === 2) {
    combatants = raw.combatants.map((c, index) =>
      normalizeCombatant(isObject(c) ? c : {}, defaults.combatants[index], SIDE_LABELS[index], reader, report));
  } else {
    report('對戰模擬的雙方（要剛好兩方）');
  }

  const table = isObject(raw.table) ? raw.table : {};
  if (!isObject(raw.table)) {
    report('傷害-迴避表');
  }

  return {
    combatants,
    table: {
      sides: reader.oneOf(table.sides, TABLE_SIDES, defaults.table.sides, '傷害-迴避表的骰子'),
      evadeFaces: reader.number(table.evadeFaces, defaults.table.evadeFaces, '迴避幾面'),
      criticalFaces: reader.number(table.criticalFaces, defaults.table.criticalFaces, '大成功／失敗幾面'),
      criticalSuccessCounters: reader.flag(table.criticalSuccessCounters, defaults.table.criticalSuccessCounters, '大成功時反擊'),
      criticalFailDoubles: reader.flag(table.criticalFailDoubles, defaults.table.criticalFailDoubles, '大失敗時傷害加倍')
    },
    tieRule: reader.oneOf(raw.tieRule, ['NoDamage', 'Reroll'], defaults.tieRule, '戰鬥平手'),
    maxRounds: reader.number(raw.maxRounds, defaults.maxRounds, '回合上限'),
    iterations: reader.number(raw.iterations, defaults.iterations, '模擬場數'),
    seed: reader.optionalNumber(raw.seed, Number.isInteger, '亂數種子')
  };
};

/**
 * 把參數檔或瀏覽器儲存的資料整理成可以用的輸入；缺少的區塊整個用預設值，
 * 檔案裡有的區塊中，欄位缺少或型別不對時用預設值，並把欄位名稱放進 issues
 * @param {Object} raw - 讀進來的資料
 * @param {string[]} [issues] - 收集有問題的欄位名稱
 * @returns {Object} 判定機率、結果表、對戰的輸入
 */
export const normalizeSettings = (raw, issues = []) => {
  const defaults = createDefaults();
  const source = isObject(raw) ? raw : {};
  const report = (label) => {
    if (!issues.includes(label)) {
      issues.push(label);
    }
  };

  const normalizers = { check: normalizeCheck, table: normalizeTable, battle: normalizeBattle };
  const settings = {};
  for (const { key } of SECTIONS) {
    const section = source[key];
    settings[key] = isObject(section) ? normalizers[key](section, defaults[key], createReader(report), report) : defaults[key];
  }

  return settings;
};

/**
 * 去掉只在畫面上用的本機編號，給儲存、匯出與 API 使用
 * @param {Object} settings - 輸入
 * @returns {Object} 可以序列化的輸入
 */
export const toPlainSettings = (settings) => JSON.parse(JSON.stringify(settings, (key, value) => (key === 'id' ? undefined : value)));

/**
 * 建立參數檔的內容
 * @param {Object} settings - 目前的輸入（toPlainSettings 的結果）
 * @param {number|null} [seed] - 最近一次模擬的亂數種子，記下來可以重現同樣的結果
 * @returns {string} JSON 文字
 */
export const createSettingsFile = (settings, seed = null) => {
  const file = { version: EXPORT_VERSION, ...settings };
  if (Number.isInteger(seed)) {
    file.battle = { ...file.battle, seed };
  }

  return JSON.stringify(file, null, 2);
};

/**
 * 參數檔的檔名，加上日期時間，同一天匯出多次也不會互相覆蓋
 * @param {Date} [now] - 現在的時間
 * @returns {string} 例如「判定助手參數-20261211-1530.json」
 */
export const createSettingsFileName = (now = new Date()) => {
  const pad = (value) => String(value).padStart(2, '0');
  const date = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}`;
  return `判定助手參數-${date}-${pad(now.getHours())}${pad(now.getMinutes())}.json`;
};

/**
 * 讀取參數檔：檢查格式，整理成可以用的輸入，並列出檔案裡有哪些區塊
 * @param {string} text - 檔案的內容
 * @returns {{ settings: Object, sections: string[], issues: string[] }} 輸入、檔案裡有的區塊、改用預設值的欄位
 * @throws {JudgeSettingsError} 不是判定助手的參數檔，或來自較新的版本
 */
export const parseSettingsFile = (text) => {
  let raw;
  try {
    raw = JSON.parse(String(text).replace(/^﻿/, ''));
  } catch {
    throw new JudgeSettingsError('這個檔案不是判定助手的參數檔（內容不是 JSON 格式）。');
  }

  const sections = isObject(raw) ? SECTIONS.map((s) => s.key).filter((key) => isObject(raw[key])) : [];
  if (sections.length === 0) {
    throw new JudgeSettingsError('這個檔案不是判定助手的參數檔（找不到判定機率、結果表或對戰模擬的設定）。');
  }

  // 早期的檔案可能沒有版本號，當成第 1 版
  const version = raw.version ?? 1;
  if (!Number.isInteger(version) || version < 1) {
    throw new JudgeSettingsError('這個參數檔的版本號不正確，請重新匯出一次。');
  }

  if (version > EXPORT_VERSION) {
    throw new JudgeSettingsError('這個參數檔來自較新版本的判定助手，請重新整理頁面後再匯入。');
  }

  const issues = [];
  const settings = normalizeSettings(raw, issues);
  return { settings, sections, issues };
};

/**
 * 一句話說明一個區塊的內容，給匯入前的確認畫面使用
 * @param {string} key - 區塊（check、table、battle）
 * @param {Object} settings - normalizeSettings 的結果
 * @returns {string} 說明
 */
export const describeSection = (key, settings) => {
  if (key === 'check') {
    const { expression, comparison, target, opponent } = settings.check;
    const parts = [Number.isFinite(target) ? `${expression} ${comparison === 'AtMost' ? '≤' : '≥'} ${target}` : expression];
    if (opponent) {
      parts.push(`對手 ${opponent}`);
    }

    return parts.join('，');
  }

  if (key === 'table') {
    const { title, sides, includeCritical, options } = settings.table;
    const parts = [`1D${sides}`, `${options.length} 個結果`];
    if (title) {
      parts.unshift(`「${title}」`);
    }

    if (includeCritical) {
      parts.push('含大成功／大失敗');
    }

    return parts.join('，');
  }

  const { combatants, iterations, seed } = settings.battle;
  const side = (c) => `${c.name || '（未命名）'}（體力 ${c.hp}${c.skills.length > 0 ? `、${c.skills.length} 個技能` : ''}）`;
  const parts = [`${side(combatants[0])}對 ${side(combatants[1])}`, `模擬 ${iterations} 場`];
  if (Number.isInteger(seed)) {
    parts.push(`亂數種子 ${seed}`);
  }

  return parts.join('，');
};
