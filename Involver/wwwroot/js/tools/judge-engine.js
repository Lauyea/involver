/**
 * 判定助手的對戰模擬引擎：算式解析、分布、對戰模擬、規則說明與留言範本。
 * 不碰 DOM，瀏覽器的 Web Worker（judge-worker.js）與 node（Tools/JudgeTrial）共用同一份，
 * 模擬在使用者的裝置上執行，不佔用伺服器。判定機率與結果表仍由 /api/v1/judge 計算（Services/Judge）。
 */

/** 一個算式最多幾顆骰子 */
export const MAX_DICE_COUNT = 100;

/** 骰子最多幾面 */
export const MAX_SIDES = 1000;

/** 一個算式最多幾個項目 */
export const MAX_TERMS = 10;

/** 常數上限 */
export const MAX_CONSTANT = 100000;

/** 倍率上限 */
export const MAX_MULTIPLIER = 10;

/** 算式長度上限 */
export const MAX_EXPRESSION_LENGTH = 60;

/**
 * 原始輸入的長度上限（UTF-16 的單位數），超過就不整理、直接回報太長。
 * 伺服器（Services/Judge/DiceExpression.cs 的 MaxInputLength）用同一個值並說明算法，要一起修改
 */
export const MAX_INPUT_LENGTH = MAX_EXPRESSION_LENGTH * 4;

/** 網站留言文字擲骰（DiceNNDSS）的次數與面數上限 */
export const MAX_COMMENT_DICE_VALUE = 99;

/** 傷害-迴避表的骰子最多幾面 */
export const MAX_TABLE_SIDES = 100;

/** 模擬場數的上下限 */
export const MAX_ITERATIONS = 10000;
export const MIN_ITERATIONS = 100;

/** 回合上限的上限 */
export const MAX_ROUNDS_LIMIT = 50;

/** 每方最多幾個技能 */
export const MAX_SKILLS = 8;

/** 體力上限 */
export const MAX_HP = 1000000;

/** 一次最多額外判定幾次 */
export const MAX_EXTRA_HITS = 20;

/** 名稱長度上限 */
export const MAX_NAME_LENGTH = 30;

/** 大成功、大失敗最多連鎖幾次，超過就當成一般傷害 */
const MAX_CHAIN_DEPTH = 20;

/** 平手重擲的次數上限 */
const MAX_REROLLS = 20;

/** 試跑紀錄最多幾行 */
const MAX_LOG_LINES = 400;

/** 浮點誤差的容許值：倍率相乘後無條件捨去前先加上，避免 29 算成 28.999… */
const EPSILON = 1e-7;

/**
 * 輸入不合法時丟出的錯誤，訊息可以直接顯示給使用者
 */
export class JudgeError extends Error {
  /**
   * @param {string} message - 給使用者看的說明
   */
  constructor(message) {
    super(message);
    this.name = 'JudgeError';
  }
}

// ── 文字 ──────────────────────────────

/**
 * 跳脫 HTML
 * @param {string} value - 文字
 * @returns {string} 可以放進 HTML 的文字
 */
export const escapeHtml = (value) => String(value)
  .replaceAll('&', '&amp;')
  .replaceAll('<', '&lt;')
  .replaceAll('>', '&gt;')
  .replaceAll('"', '&quot;')
  .replaceAll('\'', '&#39;');

/**
 * 名稱接中文：英數字結尾的名稱後面加空格，中文名稱直接接（「Rider 的」、「騎士的」）
 * @param {string} name - 名稱
 * @returns {string} 名稱與適當的空白
 */
export const nameOf = (name) => (/[A-Za-z0-9]$/.test(name) ? `${name} ` : name);

/**
 * 百分比
 * @param {number} value - 0 到 1
 * @param {number} [digits=0] - 小數位數
 * @returns {string} 例如「64%」
 */
export const formatPercent = (value, digits = 0) => `${(value * 100).toFixed(digits)}%`;

/**
 * 點數範圍
 * @param {number} from - 第一個點數
 * @param {number} to - 最後一個點數
 * @returns {string} 例如「2–9」
 */
const faceRange = (from, to) => (from === to ? `${from}` : `${from}–${to}`);

/**
 * 倍率的文字
 * @param {number} multiplier - 倍率
 * @returns {string} 例如「1.5」
 */
const formatMultiplier = (multiplier) => `${Math.round(multiplier * 100) / 100}`;

// ── 算式 ──────────────────────────────

/**
 * 把全形符號換成半形、移除空白、統一大寫 D
 * @param {string} input - 輸入
 * @returns {string} 整理後的算式
 */
const normalize = (input) => String(input ?? '')
  .normalize('NFKC')
  .replace(/[\s　]/g, '')
  .replaceAll('d', 'D')
  .replace(/[×xX]/g, '*')
  .replace(/[−–—]/g, '-');

/**
 * 解析算式；格式錯誤或超過上限時丟出 JudgeError
 * @param {string} input - 算式，例如 2D6+3、200+10D10×1.5
 * @param {string} [fieldName='算式'] - 錯誤訊息裡的欄位名稱
 * @returns {{text: string, terms: Array<{sign: number, count: number, sides: number}>, multiplier: number}} 算式
 */
export const parseExpression = (input, fieldName = '算式') => {
  const fail = (message) => {
    throw new JudgeError(`${fieldName}：${message}`);
  };

  // 先看原始輸入的長度，太長的不整理：要處理的文字長度因此有上限
  const raw = String(input ?? '');
  if (raw.length > MAX_INPUT_LENGTH) {
    fail(`算式最長 ${MAX_EXPRESSION_LENGTH} 個字。`);
  }

  const normalized = normalize(raw);
  if (normalized.length === 0) {
    fail('請輸入算式，例如 2D6+3。');
  }

  if (normalized.length > MAX_EXPRESSION_LENGTH) {
    fail(`算式最長 ${MAX_EXPRESSION_LENGTH} 個字。`);
  }

  let body = normalized;
  let multiplier = 1;
  const star = normalized.indexOf('*');
  if (star >= 0) {
    body = normalized.slice(0, star);
    let text = normalized.slice(star + 1);
    const isPercent = text.endsWith('%');
    if (isPercent) {
      text = text.slice(0, -1);
    }

    if (!/^\d+(\.\d+)?$/.test(text)) {
      fail('倍率要寫在最後，例如 ×2、×1.5 或 ×150%。');
    }

    multiplier = Number(text) / (isPercent ? 100 : 1);
    if (multiplier <= 0 || multiplier > MAX_MULTIPLIER) {
      fail(`倍率要大於 0、最多 ${MAX_MULTIPLIER} 倍。`);
    }
  }

  // 第一項之後的每一項一定以正負號或 D 開頭，所以一串數字只有一種切法，比對的時間和長度成正比。
  // 伺服器（Services/Judge/DiceExpression.cs 的 TermsRegex）用同一個樣式，要一起修改
  if (body.length === 0 || !/^[+-]?D?[0-9]+(?:(?:[+-]D?|D)[0-9]+)*$/.test(body)) {
    fail('看不懂這個算式。可以用骰子（2D6）、整數（+3）和加減號，最後可以接倍率（×2）。');
  }

  const bounded = (digits) => (digits.length > 7 ? Number.MAX_SAFE_INTEGER : Number.parseInt(digits, 10));
  const terms = [];
  for (const match of body.matchAll(/(?<sign>[+-]?)(?:(?<count>\d+)?D(?<sides>\d+)|(?<number>\d+))/g)) {
    const sign = match.groups.sign === '-' ? -1 : 1;
    if (match.groups.sides !== undefined) {
      const count = match.groups.count === undefined ? 1 : bounded(match.groups.count);
      const sides = bounded(match.groups.sides);
      if (count < 1 || count > MAX_DICE_COUNT) {
        fail(`骰子的數量要在 1 到 ${MAX_DICE_COUNT} 之間。`);
      }

      if (sides < 2 || sides > MAX_SIDES) {
        fail(`骰子的面數要在 2 到 ${MAX_SIDES} 之間。`);
      }

      terms.push({ sign, count, sides });
    } else {
      const value = bounded(match.groups.number);
      if (value > MAX_CONSTANT) {
        fail(`數字最大 ${MAX_CONSTANT}。`);
      }

      terms.push({ sign, count: value, sides: 0 });
    }
  }

  if (terms.length > MAX_TERMS) {
    fail(`算式最多 ${MAX_TERMS} 個項目。`);
  }

  if (terms.reduce((sum, t) => sum + (t.sides > 0 ? t.count : 0), 0) > MAX_DICE_COUNT) {
    fail(`一個算式最多 ${MAX_DICE_COUNT} 顆骰子。`);
  }

  const text = terms
    .map((t, i) => `${t.sign < 0 ? '-' : (i > 0 ? '+' : '')}${t.sides > 0 ? `${t.count}D${t.sides}` : t.count}`)
    .join('') + (multiplier === 1 ? '' : `×${formatMultiplier(multiplier)}`);
  return { text, terms, multiplier };
};

/**
 * 套用倍率，無條件捨去
 * @param {number} value - 數值
 * @param {number} multiplier - 倍率
 * @returns {number} 整數
 */
export const applyMultiplier = (value, multiplier) => (multiplier === 1 ? value : Math.floor((value * multiplier) + EPSILON));

/**
 * 給人看的算式，項目之間有空格，例如「200 + 10D10」
 * @param {Object} expression - parseExpression 的結果
 * @returns {string} 算式
 */
export const formulaText = (expression) => {
  const body = expression.terms
    .map((t, i) => `${i > 0 ? (t.sign < 0 ? ' - ' : ' + ') : (t.sign < 0 ? '-' : '')}${t.sides > 0 ? `${t.count}D${t.sides}` : t.count}`)
    .join('');
  return expression.multiplier === 1 ? body : `(${body}) ×${formatMultiplier(expression.multiplier)}`;
};

/**
 * 轉成網站留言的擲骰指令。只有一顆骰子時直接寫 Dice11D10；有其他項目時每顆骰子加括號，
 * 擲完會變成「200 + (10D10: 55)」，一眼看得出哪個數字是擲出來的
 * @param {Object} expression - parseExpression 的結果
 * @param {boolean} [forceParens=false] - 後面還要接其他項目時，單顆骰子也加括號
 * @returns {{text: string, supported: boolean}} 留言文字；有骰子超過 99D99 時 supported 為 false
 */
export const toCommentRoll = (expression, forceParens = false) => {
  let supported = true;
  const single = expression.terms.length === 1 && (!forceParens || expression.multiplier !== 1);
  const body = expression.terms
    .map((t, i) => {
      const sign = i > 0 ? (t.sign < 0 ? ' - ' : ' + ') : (t.sign < 0 ? '-' : '');
      if (t.sides === 0) {
        return `${sign}${t.count}`;
      }

      if (t.count > MAX_COMMENT_DICE_VALUE || t.sides > MAX_COMMENT_DICE_VALUE) {
        supported = false;
        return `${sign}${t.count}D${t.sides}`;
      }

      const command = `Dice${String(t.count).padStart(2, '0')}D${String(t.sides).padStart(2, '0')}`;
      return `${sign}${single ? command : `(${command})`}`;
    })
    .join('');
  const text = expression.multiplier === 1 ? body : `(${body}) ×${formatMultiplier(expression.multiplier)}`;
  return { text, supported };
};

/**
 * 和 1..sides 的均勻分布做卷積，用前綴和讓每一格只要 O(1)
 * @param {Float64Array} source - 原本的分布
 * @param {number} sides - 面數
 * @returns {Float64Array} 加上一顆骰子後的分布
 */
const convolveUniform = (source, sides) => {
  const result = new Float64Array(source.length + sides - 1);
  const prefix = new Float64Array(source.length + 1);
  for (let i = 0; i < source.length; i++) {
    prefix[i + 1] = prefix[i] + source[i];
  }

  for (let k = 0; k < result.length; k++) {
    const from = Math.max(0, k - sides + 1);
    const to = Math.min(source.length - 1, k);
    result[k] = (prefix[to + 1] - prefix[from]) / sides;
  }

  return result;
};

/**
 * 建立分布物件
 * @param {number[]} values - 由小到大的數值
 * @param {number[]} probabilities - 對應的機率
 * @returns {Object} 分布
 */
const createDistribution = (values, probabilities) => {
  const cumulative = new Float64Array(values.length);
  let sum = 0;
  let mean = 0;
  for (let i = 0; i < values.length; i++) {
    sum += probabilities[i];
    cumulative[i] = sum;
    mean += values[i] * probabilities[i];
  }

  let variance = 0;
  for (let i = 0; i < values.length; i++) {
    variance += ((values[i] - mean) ** 2) * probabilities[i];
  }

  return {
    values,
    probabilities,
    cumulative,
    min: values[0],
    max: values[values.length - 1],
    mean,
    standardDeviation: Math.sqrt(variance)
  };
};

/**
 * 精確的機率分布
 * @param {Object} expression - parseExpression 的結果
 * @returns {Object} 分布（values、probabilities、cumulative、min、max、mean、standardDeviation）
 */
export const getDistribution = (expression) => {
  let offset = 0;
  let probabilities = new Float64Array([1]);
  for (const term of expression.terms) {
    if (term.sides === 0) {
      offset += term.sign * term.count;
      continue;
    }

    // 減一顆骰子是 -S..-1，和加一顆的卷積相同，只差最小值
    for (let i = 0; i < term.count; i++) {
      probabilities = convolveUniform(probabilities, term.sides);
      offset += term.sign > 0 ? 1 : -term.sides;
    }
  }

  if (expression.multiplier === 1) {
    return createDistribution(Array.from(probabilities, (_, i) => offset + i), Array.from(probabilities));
  }

  const scaled = new Map();
  probabilities.forEach((p, i) => {
    const value = applyMultiplier(offset + i, expression.multiplier);
    scaled.set(value, (scaled.get(value) ?? 0) + p);
  });
  const values = [...scaled.keys()].sort((a, b) => a - b);
  return createDistribution(values, values.map((v) => scaled.get(v)));
};

/**
 * 小於等於 target 的機率
 * @param {Object} distribution - 分布
 * @param {number} target - 門檻
 * @returns {number} 機率
 */
export const probabilityAtMost = (distribution, target) => {
  let low = 0;
  let high = distribution.values.length - 1;
  let index = -1;
  while (low <= high) {
    const mid = (low + high) >> 1;
    if (distribution.values[mid] <= target) {
      index = mid;
      low = mid + 1;
    } else {
      high = mid - 1;
    }
  }

  return index < 0 ? 0 : Math.min(1, distribution.cumulative[index]);
};

/**
 * 依分布抽一個數值（逆累積分布，二分搜尋）
 * @param {Object} distribution - 分布
 * @param {Function} random - 回傳 0 到 1 的亂數
 * @returns {number} 擲出的數值
 */
const sample = (distribution, random) => {
  const u = random();
  const { cumulative, values } = distribution;
  let low = 0;
  let high = cumulative.length - 1;
  while (low < high) {
    const mid = (low + high) >> 1;
    if (cumulative[mid] > u) {
      high = mid;
    } else {
      low = mid + 1;
    }
  }

  return values[low];
};

/**
 * 逐項擲骰（寫試跑紀錄用，看得到每顆骰子擲了多少）
 * @param {Object} expression - parseExpression 的結果
 * @param {Function} random - 亂數
 * @param {boolean} [forceParens=false] - 後面還要接其他項目時，單顆骰子也加括號
 * @returns {{total: number, text: string}} 總和與「200 + (10D10: 55)」這樣的過程
 */
const rollDetailed = (expression, random, forceParens = false) => {
  let sum = 0;
  const single = expression.terms.length === 1 && (!forceParens || expression.multiplier !== 1);
  const parts = expression.terms.map((t, i) => {
    const sign = i > 0 ? (t.sign < 0 ? ' - ' : ' + ') : (t.sign < 0 ? '-' : '');
    if (t.sides === 0) {
      sum += t.sign * t.count;
      return `${sign}${t.count}`;
    }

    let rolled = 0;
    for (let d = 0; d < t.count; d++) {
      rolled += 1 + Math.floor(random() * t.sides);
    }

    sum += t.sign * rolled;
    const shown = `${t.count}D${t.sides}: ${rolled}`;
    return `${sign}${single ? shown : `(${shown})`}`;
  });
  const body = parts.join('');
  if (expression.multiplier === 1) {
    return { total: sum, text: body };
  }

  return { total: applyMultiplier(sum, expression.multiplier), text: `(${body}) ×${formatMultiplier(expression.multiplier)}` };
};

/**
 * 有種子的亂數（mulberry32），同一個種子每次結果相同
 * @param {number} seed - 種子
 * @returns {Function} 回傳 0 到 1 的亂數
 */
export const createRandom = (seed) => {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6D2B79F5) >>> 0;
    let t = state;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
};

// ── 對抗判定 ──────────────────────────────

/**
 * 對抗判定：雙方各擲一次比大小
 * @param {Object} mine - 我方的分布
 * @param {Object} opponent - 對手的分布
 * @returns {{winProbability: number, tieProbability: number, loseProbability: number, plusOneWinProbability: number}} 勝、平、負與我方 +1 時的勝率
 */
export const calculateOpposed = (mine, opponent) => {
  let win = 0;
  let tie = 0;
  let plusOneWin = 0;
  mine.values.forEach((value, i) => {
    const p = mine.probabilities[i];
    const below = probabilityAtMost(opponent, value - 1);
    const atMost = probabilityAtMost(opponent, value);
    win += p * below;
    tie += p * (atMost - below);
    plusOneWin += p * atMost;
  });
  return { winProbability: win, tieProbability: tie, loseProbability: Math.max(0, 1 - win - tie), plusOneWinProbability: plusOneWin };
};

// ── 留言的結果表 ──────────────────────────────

/**
 * 結果表的留言文字：第一行是選結果的擲骰，接著每一列一行
 * @param {string} title - 標題，可以是空白
 * @param {number} sides - 骰子面數
 * @param {Array<{from: number, to: number, label: string, isCritical: boolean}>} rows - 每一列
 * @param {string[]} [warnings] - 留言擲骰不支援時加入提醒
 * @returns {string} 留言文字
 */
export const buildTableCommentText = (title, sides, rows, warnings) => {
  let head = title ? `${title}：` : '';
  if (sides <= MAX_COMMENT_DICE_VALUE) {
    head += `【Dice01D${String(sides).padStart(2, '0')}】`;
  } else {
    head += '【DiceTotal】';
    warnings?.push(`網站留言的文字擲骰最多 99 面。請用留言下方的介面擲骰（1 次、${sides} 面），【DiceTotal】會換成擲出的點數。`);
  }

  const lines = rows.map((row) => `${faceRange(row.from, row.to)}. ${row.isCritical ? '【Dice01D02】（1. 大成功　2. 大失敗）' : row.label}`);
  return [head, ...lines].join('\n');
};

// ── 對戰模擬：設定 ──────────────────────────────

/**
 * 解析算式並算好分布
 * @param {string} text - 算式
 * @param {string} fieldName - 欄位名稱
 * @returns {{expression: Object, distribution: Object}} 算式與分布
 */
const cached = (text, fieldName) => {
  const expression = parseExpression(text, fieldName);
  return { expression, distribution: getDistribution(expression) };
};

/**
 * 整數欄位
 * @param {*} value - 輸入
 * @param {number} fallback - 沒填時的值
 * @returns {number} 整數；不是整數時回傳 NaN
 */
const integerOr = (value, fallback) => {
  if (value === undefined || value === null || value === '') {
    return fallback;
  }

  return Number.isInteger(value) ? value : Number.NaN;
};

/**
 * 驗證一個技能
 * @param {Object} skill - 技能
 * @param {string} owner - 擁有者名稱
 * @returns {Object} 技能設定
 */
const createSkillSetup = (skill, owner) => {
  const name = String(skill?.name ?? '').trim() || '技能';
  const label = `${nameOf(owner)}的「${name}」`;
  if (name.length > MAX_NAME_LENGTH) {
    throw new JudgeError(`${nameOf(owner)}的技能名稱最長 ${MAX_NAME_LENGTH} 個字。`);
  }

  const startRound = integerOr(skill?.startRound, 1);
  const duration = integerOr(skill?.duration, 1);
  const combatBonus = integerOr(skill?.combatBonus, 0);
  const combatPercent = integerOr(skill?.combatPercent, 100);
  if (!(startRound >= 1 && startRound <= MAX_ROUNDS_LIMIT)) {
    throw new JudgeError(`${label}開始回合要在 1 到 ${MAX_ROUNDS_LIMIT} 之間。`);
  }

  if (!(duration >= 0 && duration <= MAX_ROUNDS_LIMIT)) {
    throw new JudgeError(`${label}持續回合要在 0 到 ${MAX_ROUNDS_LIMIT} 之間（0 表示到戰鬥結束）。`);
  }

  if (!(Math.abs(combatBonus) <= MAX_CONSTANT)) {
    throw new JudgeError(`${label}戰鬥加成要是整數，最大 ${MAX_CONSTANT}。`);
  }

  if (!(combatPercent >= 1 && combatPercent <= 1000)) {
    throw new JudgeError(`${label}戰鬥倍率要在 1% 到 1000% 之間。`);
  }

  const damageBonus = String(skill?.damageBonus ?? '').trim();
  const extraHits = String(skill?.extraHits ?? '').trim();
  return {
    name,
    startRound,
    duration,
    combatBonus,
    combatPercent,
    damageBonus: damageBonus ? cached(damageBonus, `${label}傷害加成`) : null,
    extraHits: extraHits ? cached(extraHits, `${label}額外判定次數`) : null
  };
};

/**
 * 技能在這一回合是否發動中
 * @param {Object} skill - 技能設定
 * @param {number} round - 回合
 * @returns {boolean} 是否發動中
 */
const isSkillActive = (skill, round) => round >= skill.startRound && (skill.duration === 0 || round < skill.startRound + skill.duration);

/**
 * 驗證對戰設定；不合法時丟出 JudgeError
 * @param {Object} request - 雙方數值、傷害-迴避表與模擬設定
 * @returns {Object} 驗證過、算好分布的設定
 */
export const createBattleSetup = (request) => {
  if (!Array.isArray(request?.combatants) || request.combatants.length !== 2) {
    throw new JudgeError('對戰模擬需要兩方。');
  }

  const iterations = integerOr(request.iterations, 5000);
  if (!(iterations >= MIN_ITERATIONS && iterations <= MAX_ITERATIONS)) {
    throw new JudgeError(`模擬場數要在 ${MIN_ITERATIONS} 到 ${MAX_ITERATIONS} 之間。`);
  }

  const maxRounds = integerOr(request.maxRounds, 20);
  if (!(maxRounds >= 1 && maxRounds <= MAX_ROUNDS_LIMIT)) {
    throw new JudgeError(`回合上限要在 1 到 ${MAX_ROUNDS_LIMIT} 之間。`);
  }

  const rawTable = request.table ?? {};
  const table = {
    sides: integerOr(rawTable.sides, 10),
    evadeFaces: integerOr(rawTable.evadeFaces, 1),
    criticalFaces: integerOr(rawTable.criticalFaces, 1),
    criticalSuccessCounters: rawTable.criticalSuccessCounters !== false,
    criticalFailDoubles: rawTable.criticalFailDoubles !== false
  };
  if (!(table.sides >= 2 && table.sides <= MAX_TABLE_SIDES)) {
    throw new JudgeError(`傷害-迴避表的面數要在 2 到 ${MAX_TABLE_SIDES} 之間。`);
  }

  if (!(table.evadeFaces >= 0 && table.criticalFaces >= 0 && table.evadeFaces + table.criticalFaces < table.sides)) {
    throw new JudgeError('傷害-迴避表至少要留一面給「受到傷害」。');
  }

  if (!table.criticalSuccessCounters && !table.criticalFailDoubles) {
    // 大成功、大失敗都沒有效果時，那幾面就是一般的傷害：規則說明、留言範本與機率都不再提到它們，和模擬的結果一致
    table.criticalFaces = 0;
  }

  const warnings = [];
  const sides = request.combatants.map((combatant, index) => {
    const name = String(combatant?.name ?? '').trim() || (index === 0 ? '甲方' : '乙方');
    if (name.length > MAX_NAME_LENGTH) {
      throw new JudgeError(`名稱最長 ${MAX_NAME_LENGTH} 個字。`);
    }

    const hp = integerOr(combatant?.hp, Number.NaN);
    if (!(hp >= 1 && hp <= MAX_HP)) {
      throw new JudgeError(`${nameOf(name)}的體力要是 1 到 ${MAX_HP} 的整數。`);
    }

    const skills = Array.isArray(combatant?.skills) ? combatant.skills : [];
    if (skills.length > MAX_SKILLS) {
      throw new JudgeError(`${nameOf(name)}的技能最多 ${MAX_SKILLS} 個。`);
    }

    const combat = cached(combatant?.combat, `${nameOf(name)}的戰鬥`);
    const damage = cached(combatant?.damage, `${nameOf(name)}的傷害`);
    if (damage.distribution.max <= 0) {
      throw new JudgeError(`${nameOf(name)}的傷害最大值要大於 0。`);
    }

    for (const item of [combat, damage]) {
      if (!toCommentRoll(item.expression).supported) {
        warnings.push(`${nameOf(name)}的「${item.expression.text}」超過留言文字擲骰的 99D99，留言範本裡這一項要改用介面擲骰。`);
      }
    }

    return { name, hp, combat, damage, skills: skills.map((s) => createSkillSetup(s, name)), combatBonus: 0 };
  });

  if (sides[0].name === sides[1].name) {
    throw new JudgeError('兩方的名稱不能相同。');
  }

  const seed = Number.isInteger(request.seed) ? request.seed >>> 0 : Math.floor(Math.random() * 4294967296);
  return { sides, table, tieRule: request.tieRule === 'Reroll' ? 'Reroll' : 'NoDamage', maxRounds, iterations, seed, warnings };
};

/**
 * 複製設定，某一方的戰鬥加上固定值（算「戰鬥 +1 時」的勝率用）
 * @param {Object} setup - 設定
 * @param {number} side - 哪一方
 * @param {number} bonus - 加值
 * @returns {Object} 新的設定
 */
const withCombatBonus = (setup, side, bonus) => ({
  ...setup,
  sides: setup.sides.map((s, i) => (i === side ? { ...s, combatBonus: s.combatBonus + bonus } : s))
});

// ── 對戰模擬：規則 ──────────────────────────────

/**
 * 依傷害-迴避表的點數決定結果；模擬與 Tools/JudgeTrial 的實際對戰共用，確保規則一致
 * @param {Object} table - 傷害-迴避表的規則
 * @param {number} face - 表的點數
 * @param {boolean} isSuccess - 大成功／大失敗的 1D2 是否為大成功
 * @param {number} multiplier - 目前的傷害倍率；大於 1 表示正在擲加倍的傷害表
 * @param {number} depth - 連鎖深度
 * @returns {{kind: string, multiplier?: number, critical: boolean}} evade 迴避、damage 受傷、counter 反擊、double 改擲加倍的表
 */
export const resolveFace = (table, face, isSuccess, multiplier, depth) => {
  const isDoubled = multiplier > 1;
  const isCritical = face > table.sides - table.criticalFaces && depth < MAX_CHAIN_DEPTH;
  if (!isDoubled && !isCritical && face <= table.evadeFaces) {
    return { kind: 'evade', critical: false };
  }

  if (!isCritical || (!isDoubled && !table.criticalSuccessCounters && !table.criticalFailDoubles)) {
    return { kind: 'damage', multiplier, critical: isCritical };
  }

  if (isDoubled) {
    return isSuccess
      ? { kind: 'damage', multiplier: multiplier / 2, critical: true, note: '大成功，傷害減半' }
      : { kind: 'double', multiplier: multiplier * 2, critical: true, note: '大失敗，傷害再加倍' };
  }

  if (isSuccess) {
    return table.criticalSuccessCounters
      ? { kind: 'counter', critical: true, note: '大成功，反擊' }
      : { kind: 'evade', critical: true, note: '大成功，迴避' };
  }

  return table.criticalFailDoubles
    ? { kind: 'double', multiplier: 2, critical: true, note: '大失敗，改擲加倍的傷害表' }
    : { kind: 'damage', multiplier: 1, critical: true, note: '大失敗' };
};

/**
 * 這一回合發動中的技能
 * @param {Object} setup - 設定
 * @param {number} round - 回合
 * @returns {Object[][]} 雙方發動中的技能
 */
const activeSkillsOf = (setup, round) => setup.sides.map((s) => s.skills.filter((k) => isSkillActive(k, round)));

/**
 * 技能讓戰鬥加減的值與倍率
 * @param {Object} side - 一方
 * @param {Object[]} active - 發動中的技能
 * @returns {{bonus: number, percent: number}} 加值與倍率
 */
const combatModifiers = (side, active) => ({
  bonus: side.combatBonus + active.reduce((sum, k) => sum + k.combatBonus, 0),
  percent: active.reduce((product, k) => (product * k.combatPercent) / 100, 1)
});

/**
 * 技能的說明，例如「戰鬥 +3、傷害 +1D6」
 * @param {Object} skill - 技能設定
 * @returns {string} 效果
 */
const describeSkillEffects = (skill) => {
  const effects = [];
  if (skill.combatBonus) {
    effects.push(`戰鬥 ${skill.combatBonus > 0 ? '+' : ''}${skill.combatBonus}`);
  }

  if (skill.combatPercent !== 100) {
    effects.push(`戰鬥 ×${skill.combatPercent}%`);
  }

  if (skill.damageBonus) {
    effects.push(`傷害 +${formulaText(skill.damageBonus.expression)}`);
  }

  if (skill.extraHits) {
    effects.push(`多判定 ${formulaText(skill.extraHits.expression)} 次`);
  }

  return effects.length > 0 ? effects.join('、') : '沒有數值效果';
};

/**
 * 技能的時機，例如「第 3 回合起 2 回合」
 * @param {Object} skill - 技能設定
 * @returns {string} 時機
 */
const describeSkillTiming = (skill) => `第 ${skill.startRound} 回合起${skill.duration === 0 ? '到戰鬥結束' : ` ${skill.duration} 回合`}`;

/**
 * 寫一行試跑紀錄
 * @param {string[]|null} log - 紀錄
 * @param {string} line - 一行
 */
const writeLog = (log, line) => {
  if (log && log.length < MAX_LOG_LINES) {
    log.push(line);
  }
};

/**
 * 擲一方的戰鬥
 * @param {Object} side - 一方
 * @param {Object[]} active - 發動中的技能
 * @param {Function} random - 亂數
 * @param {boolean} withDetail - 是否需要過程
 * @returns {{total: number, text: string}} 戰鬥值與過程
 */
const rollCombat = (side, active, random, withDetail) => {
  const { bonus, percent } = combatModifiers(side, active);
  if (!withDetail) {
    return { total: applyMultiplier(sample(side.combat.distribution, random) + bonus, percent), text: '' };
  }

  const extras = active.filter((k) => k.combatBonus).map((k) => ` ${k.combatBonus > 0 ? '+' : '-'} ${Math.abs(k.combatBonus)}（${k.name}）`);
  if (side.combatBonus) {
    extras.push(` + ${side.combatBonus}`);
  }

  const rolled = rollDetailed(side.combat.expression, random, extras.length > 0);
  const total = applyMultiplier(rolled.total + bonus, percent);
  const sum = `${rolled.text}${extras.join('')}`;
  const text = percent === 1 ? sum : `(${sum}) ×${formatMultiplier(percent * 100)}%`;
  return { total, text: `${text} = ${total}` };
};

/**
 * 擲傷害（基本傷害加上技能的傷害加成）
 * @param {Object} side - 攻擊方
 * @param {Object[]} active - 發動中的技能
 * @param {Function} random - 亂數
 * @param {boolean} withDetail - 是否需要過程
 * @returns {{total: number, text: string}} 傷害與過程
 */
const rollDamage = (side, active, random, withDetail) => {
  const bonuses = active.filter((k) => k.damageBonus);
  if (!withDetail) {
    return {
      total: bonuses.reduce((sum, k) => sum + sample(k.damageBonus.distribution, random), sample(side.damage.distribution, random)),
      text: ''
    };
  }

  const many = bonuses.length > 0;
  const base = rollDetailed(side.damage.expression, random, many);
  let total = base.total;
  const parts = [base.text];
  for (const skill of bonuses) {
    const rolled = rollDetailed(skill.damageBonus.expression, random, true);
    total += rolled.total;
    parts.push(` + ${rolled.text}（${skill.name}）`);
  }

  return { total, text: parts.join('') };
};

/**
 * 被攻擊的一方擲傷害-迴避表；回傳擲到大成功或大失敗的次數
 * @param {Object} setup - 設定
 * @param {Function} random - 亂數
 * @param {number} attacker - 攻擊方
 * @param {Object[][]} active - 雙方發動中的技能
 * @param {number[]} hp - 雙方體力，會直接扣除
 * @param {number} multiplier - 傷害倍率
 * @param {number} depth - 連鎖深度
 * @param {string[]|null} log - 試跑紀錄
 * @returns {number} 大成功、大失敗的次數
 */
const resolveHit = (setup, random, attacker, active, hp, multiplier, depth, log) => {
  const { table } = setup;
  const defender = 1 - attacker;
  const defenderName = nameOf(setup.sides[defender].name);
  const face = 1 + Math.floor(random() * table.sides);
  const crit = face > table.sides - table.criticalFaces && depth < MAX_CHAIN_DEPTH;
  const isSuccess = crit && random() < 0.5;
  const outcome = resolveFace(table, face, isSuccess, multiplier, depth);
  const faceText = `　${defenderName}擲 1D${table.sides}：${face}${outcome.note ? `→${outcome.note}` : ''}`;
  const count = outcome.critical ? 1 : 0;

  if (outcome.kind === 'evade') {
    writeLog(log, `${faceText}${outcome.note ? '。' : '，迴避。'}`);
    return count;
  }

  if (outcome.kind === 'counter') {
    writeLog(log, `${faceText}！換${nameOf(setup.sides[attacker].name)}擲傷害-迴避表。`);
    return count + resolveHit(setup, random, defender, active, hp, 1, depth + 1, log);
  }

  if (outcome.kind === 'double') {
    writeLog(log, `${faceText}！`);
    return count + resolveHit(setup, random, attacker, active, hp, outcome.multiplier, depth + 1, log);
  }

  const rolled = rollDamage(setup.sides[attacker], active[attacker], random, log !== null);
  const damage = Math.max(0, applyMultiplier(rolled.total, outcome.multiplier));
  hp[defender] -= damage;
  if (log) {
    const multiplierText = outcome.multiplier === 1 ? '' : ` ×${formatMultiplier(outcome.multiplier)}`;
    writeLog(log, `${faceText}，受到傷害：${rolled.text}${multiplierText} = ${damage}，剩 ${Math.max(0, hp[defender])}。`);
  }

  return count;
};

/**
 * 打一場；log 不是 null 時寫下過程
 * @param {Object} setup - 設定
 * @param {Function} random - 亂數
 * @param {string[]|null} log - 試跑紀錄
 * @returns {{winner: number, rounds: number, winnerHp: number, criticals: number}} 結果；winner 為 -1 表示未分勝負
 */
const runBattle = (setup, random, log) => {
  const hp = setup.sides.map((s) => s.hp);
  let criticals = 0;
  for (let round = 1; round <= setup.maxRounds; round++) {
    const active = activeSkillsOf(setup, round);
    if (log) {
      writeLog(log, `－第 ${round} 回合－`);
      active.forEach((skills, s) => skills
        .filter((k) => k.startRound === round)
        .forEach((k) => writeLog(log, `※${nameOf(setup.sides[s].name)}使用「${k.name}」（${k.duration === 0 ? '到戰鬥結束' : `${k.duration} 回合`}）`)));
    }

    let winner = -1;
    for (let rerolls = 0; ; rerolls++) {
      const combat = setup.sides.map((side, s) => rollCombat(side, active[s], random, log !== null));
      if (log) {
        combat.forEach((c, s) => writeLog(log, `${setup.sides[s].name}（體力 ${Math.max(0, hp[s])}）的戰鬥：${c.text}`));
      }

      if (combat[0].total !== combat[1].total) {
        winner = combat[0].total > combat[1].total ? 0 : 1;
        break;
      }

      if (setup.tieRule === 'NoDamage' || rerolls >= MAX_REROLLS) {
        break;
      }

      writeLog(log, '平手，重擲。');
    }

    if (winner < 0) {
      writeLog(log, '平手，雙方都沒有受傷。');
      continue;
    }

    const loser = 1 - winner;
    const extra = active[winner]
      .filter((k) => k.extraHits)
      .reduce((sum, k) => sum + sample(k.extraHits.distribution, random), 0);
    const hits = 1 + Math.min(MAX_EXTRA_HITS, Math.max(0, extra));
    writeLog(log, `${nameOf(setup.sides[winner].name)}贏下這回合，${nameOf(setup.sides[loser].name)}${hits > 1 ? `要擲 ${hits} 次` : '擲'}傷害-迴避表。`);

    for (let h = 0; h < hits; h++) {
      criticals += resolveHit(setup, random, winner, active, hp, 1, 0, log);
      if (hp[0] <= 0 || hp[1] <= 0) {
        const dead = hp[0] <= 0 ? 0 : 1;
        writeLog(log, `${nameOf(setup.sides[dead].name)}體力歸零，${nameOf(setup.sides[1 - dead].name)}獲勝（第 ${round} 回合）。`);
        return { winner: 1 - dead, rounds: round, winnerHp: Math.max(0, hp[1 - dead]), criticals };
      }
    }
  }

  writeLog(log, `打到第 ${setup.maxRounds} 回合仍未分出勝負。`);
  return { winner: -1, rounds: setup.maxRounds, winnerHp: 0, criticals };
};

/**
 * 模擬多場並統計
 * @param {Object} setup - 設定
 * @param {number} iterations - 場數
 * @returns {Object} 統計
 */
const runMany = (setup, iterations) => {
  const random = createRandom(setup.seed);
  const stats = { iterations, wins: [0, 0], remainingHp: [0, 0], draws: 0, totalRounds: 0, criticals: 0, roundCounts: new Array(setup.maxRounds).fill(0) };
  for (let i = 0; i < iterations; i++) {
    const outcome = runBattle(setup, random, null);
    stats.criticals += outcome.criticals;
    if (outcome.winner < 0) {
      stats.draws++;
      continue;
    }

    stats.wins[outcome.winner]++;
    stats.remainingHp[outcome.winner] += outcome.winnerHp;
    stats.totalRounds += outcome.rounds;
    stats.roundCounts[outcome.rounds - 1]++;
  }

  return stats;
};

// ── 留言範本與規則說明 ──────────────────────────────

/**
 * 傷害的公式與留言指令
 * @param {Object} side - 攻擊方
 * @param {Object[]} skills - 要加上的傷害技能
 * @returns {{formula: string, roll: string}} 例如「1D6 + 2 + 1D6（誓約之劍）」與「(Dice01D06) + 2 + (Dice01D06)」
 */
const damageFormula = (side, skills) => {
  const parts = [{ expression: side.damage.expression, label: '' }, ...skills.map((k) => ({ expression: k.damageBonus.expression, label: k.name }))];
  const many = parts.length > 1;
  const formula = parts.map((p) => `${formulaText(p.expression)}${p.label ? `（${p.label}）` : ''}`).join(' + ');
  const roll = parts.map((p) => toCommentRoll(p.expression, many).text).join(' + ');
  return { formula, roll };
};

/**
 * 被攻擊方的傷害-迴避表留言；傷害只擲一次，選到傷害才採用
 * @param {Object} setup - 設定
 * @param {number} defender - 被攻擊方
 * @returns {string} 留言文字
 */
const buildTableTemplate = (setup, defender) => {
  const { table } = setup;
  const attacker = setup.sides[1 - defender];
  const rows = [];
  if (table.evadeFaces > 0) {
    rows.push({ from: 1, to: table.evadeFaces, label: '迴避', isCritical: false });
  }

  const hitTo = table.sides - table.criticalFaces;
  rows.push({ from: table.evadeFaces + 1, to: hitTo, label: '受到傷害', isCritical: false });
  if (table.criticalFaces > 0) {
    rows.push({ from: hitTo + 1, to: table.sides, label: '', isCritical: true });
  }

  const base = damageFormula(attacker, []);
  const lines = [
    buildTableCommentText(`${nameOf(setup.sides[defender].name)}的傷害-迴避表`, table.sides, rows),
    `${nameOf(attacker.name)}造成傷害（${base.formula}）：${base.roll}`
  ];
  for (const skill of attacker.skills.filter((k) => k.damageBonus)) {
    const boosted = damageFormula(attacker, [skill]);
    lines.push(`（「${skill.name}」發動時改用）${nameOf(attacker.name)}造成傷害（${boosted.formula}）：${boosted.roll}`);
  }

  return lines.join('\n');
};

/**
 * 可以貼到留言的戰鬥判定與傷害-迴避表
 * @param {Object} setup - 設定
 * @returns {{combat: string, tableA: string, tableB: string}} 留言範本
 */
const buildCommentTemplates = (setup) => ({
  combat: setup.sides
    .map((s) => `${nameOf(s.name)}的戰鬥（${formulaText(s.combat.expression)}）：${toCommentRoll(s.combat.expression).text}`)
    .join('\n'),
  tableA: buildTableTemplate(setup, 0),
  tableB: buildTableTemplate(setup, 1)
});

/**
 * 傷害-迴避表的每一列（規則說明用）
 * @param {Object} table - 規則
 * @param {Object} odds - 各結果的機率
 * @returns {Array<{faces: string, result: string, probability: string}>} 每一列
 */
const tableRuleRows = (table, odds) => {
  const rows = [];
  if (table.evadeFaces > 0) {
    rows.push({ faces: faceRange(1, table.evadeFaces), result: '迴避，不受傷', probability: formatPercent(odds.evade) });
  }

  rows.push({ faces: faceRange(table.evadeFaces + 1, table.sides - table.criticalFaces), result: '受到傷害', probability: formatPercent(odds.hit) });
  if (table.criticalFaces > 0) {
    const success = table.criticalSuccessCounters ? '大成功：反擊，換對方擲傷害-迴避表' : '大成功：迴避';
    const fail = table.criticalFailDoubles ? '大失敗：改擲加倍的傷害表' : '大失敗：照常受到傷害';
    rows.push({
      faces: faceRange(table.sides - table.criticalFaces + 1, table.sides),
      result: `再擲 1D2。1 ${success}；2 ${fail}`,
      probability: `各 ${formatPercent(odds.criticalSuccess)}`
    });
  }

  return rows;
};

/**
 * 給讀者看的規則說明（HTML，可以貼進章節編輯器）與純文字版本
 * @param {Object} setup - createBattleSetup 的結果
 * @param {Object} result - simulateBattle 的結果
 * @param {boolean} withOdds - 是否附上作者試算的勝率
 * @returns {{html: string, text: string}} 規則說明
 */
export const buildRuleCard = (setup, result, withOdds) => {
  const { table } = setup;
  const tieText = setup.tieRule === 'Reroll' ? '平手時重擲' : '平手時雙方都不受傷';
  const steps = [
    `雙方各擲一次戰鬥，點數大的人贏得這回合（${tieText}）。`,
    `輸的人擲傷害-迴避表（1D${table.sides}），看會不會受傷。`,
    '體力先歸零的人輸。'
  ];
  const fighterRows = setup.sides.map((s) => [s.name, `${s.hp}`, formulaText(s.combat.expression), formulaText(s.damage.expression)]);
  const tableRows = tableRuleRows(table, result.odds);
  const skillRows = setup.sides.flatMap((s) => s.skills.map((k) => [s.name, k.name, describeSkillTiming(k), describeSkillEffects(k)]));
  const doubledNote = table.criticalFaces > 0 && table.criticalFailDoubles
    ? '加倍的傷害表：不能迴避，再擲到大成功時傷害減半，大失敗時再加倍。'
    : '';
  const oddsNote = withOdds
    ? `作者試算 ${result.iterations} 場：${result.combatants.map((c) => `${nameOf(c.name)}勝率 ${formatPercent(c.winRate)}`).join('、')}，平均 ${result.averageRounds.toFixed(1)} 回合分出勝負。`
    : '';

  // 和 CKEditor 存檔的格式相同（<figure class="table">）：章節頁的表格框線只套用在這個格式上，貼進編輯器也不會被改寫
  const htmlTable = (headers, rows) => `<figure class="table"><table><thead><tr>${headers.map((h) => `<th>${escapeHtml(h)}</th>`).join('')}</tr></thead>`
    + `<tbody>${rows.map((r) => `<tr>${r.map((c) => `<td>${escapeHtml(c)}</td>`).join('')}</tr>`).join('')}</tbody></table></figure>`;
  const html = [
    '<h3>戰鬥規則</h3>',
    '<p><strong>一回合怎麼打</strong></p>',
    `<ol>${steps.map((s) => `<li>${escapeHtml(s)}</li>`).join('')}</ol>`,
    '<p><strong>雙方數值</strong></p>',
    htmlTable(['角色', '體力', '戰鬥', '傷害'], fighterRows),
    `<p><strong>傷害-迴避表（1D${table.sides}）</strong></p>`,
    htmlTable(['點數', '結果', '機率'], tableRows.map((r) => [r.faces, r.result, r.probability])),
    doubledNote ? `<p>${escapeHtml(doubledNote)}</p>` : '',
    skillRows.length > 0 ? `<p><strong>技能</strong></p>${htmlTable(['角色', '技能', '時機', '效果'], skillRows)}` : '',
    oddsNote ? `<p>${escapeHtml(oddsNote)}</p>` : ''
  ].join('');

  const text = [
    '【戰鬥規則】',
    '■ 一回合怎麼打',
    ...steps.map((s, i) => `${i + 1}. ${s}`),
    '■ 雙方數值',
    ...fighterRows.map((r) => `${r[0]}：體力 ${r[1]}、戰鬥 ${r[2]}、傷害 ${r[3]}`),
    `■ 傷害-迴避表（1D${table.sides}）`,
    ...tableRows.map((r) => `${r.faces}：${r.result}（${r.probability}）`),
    ...(doubledNote ? [doubledNote] : []),
    ...(skillRows.length > 0 ? ['■ 技能', ...skillRows.map((r) => `${r[0]}「${r[1]}」：${r[2]}，${r[3]}`)] : []),
    ...(oddsNote ? [oddsNote] : [])
  ].join('\n');
  return { html, text };
};

// ── 對戰模擬：執行 ──────────────────────────────

/**
 * 對戰模擬：雙方每回合擲戰鬥比大小，輸的一方擲傷害-迴避表，重複到一方體力歸零。
 * 規則參考作者在《Fate/ if Somewhere》用的安科戰鬥（迴避、傷害、大成功反擊、大失敗加倍）。
 * 「戰鬥 +1 時」用同一個種子重跑，差異來自數值而不是運氣
 * @param {Object} request - 雙方數值、傷害-迴避表與模擬設定
 * @returns {Object} 勝率、回合數分布、試跑紀錄、留言範本與規則說明
 */
export const simulateBattle = (request) => {
  const setup = createBattleSetup(request);
  const main = runMany(setup, setup.iterations);
  const plusOne = [0, 1].map((side) => runMany(withCombatBonus(setup, side, 1), setup.iterations));
  const log = [];
  runBattle(setup, createRandom(setup.seed), log);

  const opposed = calculateOpposed(setup.sides[0].combat.distribution, setup.sides[1].combat.distribution);
  const decided = main.wins[0] + main.wins[1];
  const critical = setup.table.criticalFaces / setup.table.sides;
  const result = {
    iterations: main.iterations,
    seed: setup.seed,
    combatants: setup.sides.map((s, i) => ({
      name: s.name,
      winRate: main.wins[i] / main.iterations,
      plusOneWinRate: plusOne[i].wins[i] / plusOne[i].iterations,
      averageRemainingHp: main.wins[i] === 0 ? 0 : main.remainingHp[i] / main.wins[i],
      roundWinProbability: i === 0 ? opposed.winProbability : opposed.loseProbability
    })),
    drawRate: main.draws / main.iterations,
    averageRounds: decided === 0 ? 0 : main.totalRounds / decided,
    roundHistogram: main.roundCounts.map((count, index) => ({ round: index + 1, rate: count / main.iterations })),
    averageCriticalsPerBattle: main.criticals / main.iterations,
    odds: {
      evade: setup.table.evadeFaces / setup.table.sides,
      hit: (setup.table.sides - setup.table.evadeFaces - setup.table.criticalFaces) / setup.table.sides,
      criticalSuccess: critical / 2,
      criticalFail: critical / 2
    },
    sampleLog: log,
    comments: buildCommentTemplates(setup),
    warnings: setup.warnings
  };
  result.ruleCard = buildRuleCard(setup, result, false);
  result.ruleCardWithOdds = buildRuleCard(setup, result, true);
  return result;
};

// ── 用網站的留言擲骰實際打一場（Tools/JudgeTrial） ──────────────────────────────

/**
 * 用網站的留言擲骰實際打一場：每則留言交給 rollAsync（網站的 DiceHelper）擲骰，讀回點數再決定下一步。
 * 規則與 simulateBattle 共用 resolveFace，結果寫在下一則留言的開頭
 * @param {Object} request - 對戰設定
 * @param {Object} simulated - simulateBattle 的結果（寫在開場）
 * @param {Function} rollAsync - (text) => Promise<string>，回傳擲完骰的文字（Dice 指令換成「1D06: 3」）
 * @returns {Promise<{comments: Array<{text: string, diceCount: number}>, rounds: number, summary: string}>} 留言與結果；diceCount 是這則留言擲出的骰子顆數
 */
export const playBattleAsync = async (request, simulated, rollAsync) => {
  const setup = createBattleSetup(request);
  if (setup.table.sides > MAX_COMMENT_DICE_VALUE) {
    throw new JudgeError('實際對戰要用留言的文字擲骰，傷害-迴避表最多 99 面。');
  }

  const names = setup.sides.map((s) => nameOf(s.name));
  const hp = setup.sides.map((s) => s.hp);
  const comments = [];
  let pending = [`戰鬥開始。作者試算 ${simulated.iterations} 場：${simulated.combatants.map((c) => `${nameOf(c.name)}勝率 ${formatPercent(c.winRate)}`).join('、')}。`];

  /**
   * 貼出一則留言並擲骰；回傳依序擲出的每個點數
   * @param {string[]} lines - 這則留言的內容（含 Dice 指令）
   * @returns {Promise<number[]>} 點數
   */
  const postAsync = async (lines) => {
    const head = pending.length > 0 ? [...pending.map((p) => `結果｜${p}`), '※'] : [];
    pending = [];
    const rolled = await rollAsync([...head, ...lines].join('\n'));
    const matches = [...rolled.matchAll(/(\d+)D(\d+): (\d+)/g)];
    // 和網站的系統擲骰標記相同，算擲出的骰子顆數（5D10 算 5 顆），不是指令數
    const diceCount = matches.reduce((sum, m) => sum + Number(m[1]), 0);
    comments.push({ text: rolled, diceCount });
    return matches.map((m) => Number(m[3]));
  };

  /**
   * 依留言擲出的點數算出算式的值；點數依出現順序取用
   * @param {Object} expression - 算式
   * @param {number[]} values - 點數
   * @returns {number} 值
   */
  const valueOf = (expression, values) => applyMultiplier(expression.terms.reduce((sum, t) => sum + (t.sign * (t.sides > 0 ? values.shift() : t.count)), 0), expression.multiplier);

  const hitAsync = async (attacker, active, multiplier, depth) => {
    const { table } = setup;
    const defender = 1 - attacker;
    const isDoubled = multiplier > 1;
    const hitFrom = isDoubled ? 1 : table.evadeFaces + 1;
    const hitTo = table.sides - table.criticalFaces;
    const rows = [];
    if (!isDoubled && table.evadeFaces > 0) {
      rows.push({ from: 1, to: table.evadeFaces, label: '迴避', isCritical: false });
    }

    rows.push({ from: hitFrom, to: hitTo, label: isDoubled ? `受到 ${formatMultiplier(multiplier)} 倍傷害` : '受到傷害', isCritical: false });
    if (table.criticalFaces > 0) {
      rows.push({ from: hitTo + 1, to: table.sides, label: '', isCritical: true });
    }

    const title = isDoubled ? `${names[defender]}的加倍傷害表（大成功減半、大失敗再加倍）` : `${names[defender]}的傷害-迴避表`;
    const bonusSkills = active[attacker].filter((k) => k.damageBonus);
    const damage = damageFormula(setup.sides[attacker], bonusSkills);
    const times = formatMultiplier(multiplier);
    const damageLine = isDoubled
      ? `${names[attacker]}造成 ${times} 倍傷害（(${damage.formula}) ×${times}）：(${damage.roll}) ×${times}`
      : `${names[attacker]}造成傷害（${damage.formula}）：${damage.roll}`;
    const values = await postAsync([...buildTableCommentText(title, table.sides, rows).split('\n'), damageLine]);

    const face = values.shift();
    const critRoll = table.criticalFaces > 0 ? values.shift() : 2;
    const raw = valueOf(setup.sides[attacker].damage.expression, values)
      + bonusSkills.reduce((sum, k) => sum + valueOf(k.damageBonus.expression, values), 0);
    const outcome = resolveFace(table, face, critRoll === 1, multiplier, depth);
    const faceText = `${names[defender]}擲出 ${face}${outcome.note ? `→${outcome.note}` : ''}`;
    if (outcome.kind === 'evade') {
      pending.push(`${faceText}${outcome.note ? '。' : '，迴避。'}`);
      return;
    }

    if (outcome.kind === 'counter') {
      pending.push(`${faceText}！換${names[attacker]}擲傷害-迴避表。`);
      await hitAsync(defender, active, 1, depth + 1);
      return;
    }

    if (outcome.kind === 'double') {
      pending.push(`${faceText}！`);
      await hitAsync(attacker, active, outcome.multiplier, depth + 1);
      return;
    }

    const dealt = Math.max(0, applyMultiplier(raw, outcome.multiplier));
    const before = Math.max(0, hp[defender]);
    hp[defender] -= dealt;
    pending.push(`${faceText}，受到 ${dealt} 點傷害，體力 ${before}→${Math.max(0, hp[defender])}。`);
  };

  for (let round = 1; round <= setup.maxRounds; round++) {
    const active = activeSkillsOf(setup, round);
    const lines = [`－第 ${round} 回合－　${setup.sides.map((s, i) => `${nameOf(s.name)}體力 ${Math.max(0, hp[i])}`).join('、')}`];
    active.forEach((skills, s) => skills.filter((k) => k.startRound === round).forEach((k) => lines.push(`※${names[s]}使用「${k.name}」（${describeSkillTiming(k)}，${describeSkillEffects(k)}）`)));
    setup.sides.forEach((side, s) => {
      const bonus = active[s].filter((k) => k.combatBonus).map((k) => ` ${k.combatBonus > 0 ? '+' : '-'} ${Math.abs(k.combatBonus)}（${k.name}）`).join('');
      const percent = active[s].filter((k) => k.combatPercent !== 100).map((k) => ` ×${k.combatPercent}%（${k.name}）`).join('');
      const formula = `${formulaText(side.combat.expression)}${bonus}${percent}`;
      lines.push(`${names[s]}的戰鬥（${formula}）：${toCommentRoll(side.combat.expression, bonus !== '' || percent !== '').text}${bonus}${percent}`);
      for (const skill of active[s].filter((k) => k.extraHits)) {
        lines.push(`　${names[s]}贏的話多判定（${skill.name}）：${toCommentRoll(skill.extraHits.expression).text} 次`);
      }
    });

    const values = await postAsync(lines);
    const totals = setup.sides.map((side, s) => {
      const { bonus, percent } = combatModifiers(side, active[s]);
      const total = applyMultiplier(valueOf(side.combat.expression, values) + bonus, percent);
      const extra = active[s].filter((k) => k.extraHits).reduce((sum, k) => sum + valueOf(k.extraHits.expression, values), 0);
      return { total, extra };
    });

    if (totals[0].total === totals[1].total) {
      pending.push(`第 ${round} 回合：${setup.sides[0].name} ${totals[0].total} 對 ${setup.sides[1].name} ${totals[1].total}，平手，雙方都沒有受傷。`);
      continue;
    }

    const winner = totals[0].total > totals[1].total ? 0 : 1;
    const hits = 1 + Math.min(MAX_EXTRA_HITS, Math.max(0, totals[winner].extra));
    pending.push(`第 ${round} 回合：${setup.sides[0].name} ${totals[0].total} 對 ${setup.sides[1].name} ${totals[1].total}，${names[winner]}贏下這回合。${hits > 1 ? `要判定 ${hits} 次。` : ''}`);
    for (let h = 0; h < hits; h++) {
      await hitAsync(winner, active, 1, 0);
      const dead = hp.findIndex((value) => value <= 0);
      if (dead >= 0) {
        const summary = `${names[1 - dead]}在第 ${round} 回合獲勝（剩 ${hp[1 - dead]} 體力）。`;
        pending.push(`${names[dead]}體力歸零，${summary}`);
        comments.push({ text: pending.join('\n'), diceCount: 0 });
        return { comments, rounds: round, summary };
      }
    }
  }

  const summary = `打到第 ${setup.maxRounds} 回合仍未分出勝負。`;
  pending.push(summary);
  comments.push({ text: pending.join('\n'), diceCount: 0 });
  return { comments, rounds: setup.maxRounds, summary };
};
