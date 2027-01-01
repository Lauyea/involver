/**
 * 中文排版整理器與字數統計的核心邏輯（不碰 DOM，方便單獨測試）。
 *
 * 整理規則依固定順序套用，每條規則回傳整理後的文字與修改的處數：
 * 標點 → 引號 → 中英文間距 → 空行 → 段首縮排。
 * 關閉的規則也會在同一個位置試算一次，讓畫面可以顯示「可修正 N 處」。
 */

/** 中日文字（不含韓文，韓文本身用空格分詞，不參與加空格與標點判斷） */
const CJK = '\\p{Script=Han}\\p{Script=Hiragana}\\p{Script=Katakana}\\p{Script=Bopomofo}';

/** 中文的全形標點：緊鄰這些標點的半形標點也視為在中文語境裡 */
const CJK_PUNCTUATION = '，。、；：？！「」『』（）《》〈〉【】…—～';

/** 任一個中日文字 */
const CJK_CHAR_RE = new RegExp(`[${CJK}]`, 'u');

/** 中日文字或全形標點 */
const CJK_CONTEXT = `[${CJK}${CJK_PUNCTUATION}]`;

/** 半形標點對應的全形標點 */
const FULL_WIDTH_PUNCTUATION = { ',': '，', ';': '；', ':': '：', '?': '？', '!': '！' };

/** 段首縮排：兩個全形空格 */
const FULL_WIDTH_INDENT = '　　';

/** 中文的閱讀速度（字／分鐘） */
export const CJK_CHARS_PER_MINUTE = 400;

/** 英文的閱讀速度（單字／分鐘） */
export const WORDS_PER_MINUTE = 200;

/** 空行的處理方式 */
export const BLANK_LINE_MODES = {
  collapse: 'collapse',
  remove: 'remove'
};

/** 段首縮排的方式 */
export const INDENT_MODES = {
  fullWidth: 'fullWidth',
  none: 'none'
};

/**
 * 整理規則，依套用順序排列。
 * @type {ReadonlyArray<{id: string, label: string, description: string}>}
 */
export const RULES = Object.freeze([
  {
    id: 'punctuation',
    label: '全形與半形標點統一',
    description: '中文旁的 , ; : ? ! . ( ) 改成全形，… 與 ... 改成「……」，全形英數字改成半形。'
  },
  {
    id: 'quotes',
    label: '引號改成「」『』',
    description: '中文句子裡的 "" “” 改成「」，\'\' ‘’ 改成『』。'
  },
  {
    id: 'spacing',
    label: '中英文之間加空格',
    description: '在中文與英文、數字之間加一個半形空格。'
  },
  {
    id: 'blankLines',
    label: '刪除多餘空行',
    description: '去掉行尾空白與開頭、結尾的空行，連續的空行合併。'
  },
  {
    id: 'indent',
    label: '統一段首縮排',
    description: '每段開頭統一縮排，或統一不縮排。'
  }
]);

/**
 * 預設設定：所有規則開啟、空行合併成一行、段首縮排兩個全形空格。
 * @returns {{rules: Object<string, boolean>, blankLineMode: string, indentMode: string}} 設定
 */
export const createDefaultOptions = () => ({
  rules: Object.fromEntries(RULES.map((rule) => [rule.id, true])),
  blankLineMode: BLANK_LINE_MODES.collapse,
  indentMode: INDENT_MODES.fullWidth
});

/**
 * 把外部來源（例如 localStorage）的設定整理成有效的設定，未知或錯誤的值改用預設值。
 * @param {*} raw - 原始設定
 * @returns {{rules: Object<string, boolean>, blankLineMode: string, indentMode: string}} 設定
 */
export const normalizeOptions = (raw) => {
  const options = createDefaultOptions();
  if (!raw || typeof raw !== 'object') {
    return options;
  }
  for (const rule of RULES) {
    if (typeof raw.rules?.[rule.id] === 'boolean') {
      options.rules[rule.id] = raw.rules[rule.id];
    }
  }
  if (Object.values(BLANK_LINE_MODES).includes(raw.blankLineMode)) {
    options.blankLineMode = raw.blankLineMode;
  }
  if (Object.values(INDENT_MODES).includes(raw.indentMode)) {
    options.indentMode = raw.indentMode;
  }
  return options;
};

/**
 * 統一換行字元為 \n。
 * @param {string} text - 文字
 * @returns {string} 換行統一後的文字
 */
export const normalizeNewlines = (text) => String(text ?? '').replace(/\r\n?/g, '\n');

/**
 * 依序套用多組取代，加總取代的次數。
 * @param {string} text - 文字
 * @param {Array<[RegExp, function(...string): (string|null)]>} replacements - [規則, 取代函式]；取代函式回傳 null 代表不修改
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const replaceAll = (text, replacements) => {
  let count = 0;
  let result = text;
  for (const [pattern, replacer] of replacements) {
    result = result.replace(pattern, (...match) => {
      const replaced = replacer(...match);
      if (replaced === null || replaced === match[0]) {
        return match[0];
      }
      count += 1;
      return replaced;
    });
  }
  return { text: result, count };
};

/** 全形英數字 */
const FULL_WIDTH_ALNUM_RE = /[０-９Ａ-Ｚａ-ｚ]+/g;

/** 刪節號：三個以上的點、三個以上的句號、或單獨一個 …（連續的 …… 是作者刻意的長度，不動） */
const ELLIPSIS_RE = /(?<=\S) *(?:\.{3,}|。{3,}|(?<!…)…(?!…))|(?:\.{3,}|。{3,}|(?<!…)…(?!…))/g;

/** 中文旁的半形 , ; : ? !（連同兩側多餘的空格）；後面接中文或中文的右括號、右引號時也算（「Hi!」） */
const HALF_WIDTH_PUNCTUATION_RE = new RegExp(`(?<=${CJK_CONTEXT}) *([,;:?!]+) *| *([,;:?!]+) *(?=[${CJK}」』）》〉】])`, 'gu');

/** 中文句子裡的半形句號：接在中文或英文單字後，且位在行尾或中文前（排除小數點、網址與 Mr. 這類縮寫） */
const HALF_WIDTH_PERIOD_RE = new RegExp(`(?<=[${CJK}A-Za-z]) *\\.(?=$|${CJK_CONTEXT})`, 'gu');

/** 內容有中文的半形括號 */
const HALF_WIDTH_PARENTHESES_RE = /\(([^()\n]*)\)/g;

/**
 * 規則：全形與半形標點統一。
 * @param {string} text - 文字
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const fixPunctuation = (text) => {
  const converted = replaceAll(text, [
    [FULL_WIDTH_ALNUM_RE, (match) => match.replace(/./g, (char) => String.fromCharCode(char.charCodeAt(0) - 0xFEE0))],
    [HALF_WIDTH_PUNCTUATION_RE, (match, before, after, offset, whole) => {
      // 英文字後面緊接的冒號多半是名稱的一部分（Re:從零開始），只看後面是中文時不轉換
      if (after?.includes(':') && /[A-Za-z]$/.test(whole.slice(0, offset))) {
        return null;
      }
      return [...(before ?? after)].map((char) => FULL_WIDTH_PUNCTUATION[char]).join('');
    }],
    [HALF_WIDTH_PARENTHESES_RE, (match, content) => (CJK_CHAR_RE.test(content) ? `（${content}）` : null)]
  ]);
  // 刪節號常接在英文名字後面（我是 Tom...），所以看整行有沒有中文，而不是只看相鄰的字
  const ellipsis = replaceInCjkLines(converted.text, [[ELLIPSIS_RE, () => '……']]);
  // 句號要在刪節號之後處理，才不會把 ... 的第一個點當成句號；句尾常是英文單字（買了 coffee.），所以也看整行
  const period = replaceInCjkLines(ellipsis.text, [[HALF_WIDTH_PERIOD_RE, () => '。']]);
  return { text: period.text, count: converted.count + ellipsis.count + period.count };
};

/**
 * 只在有中文的行套用取代，英文段落不動。
 * @param {string} text - 文字
 * @param {Array<[RegExp, function(...string): (string|null)]>} replacements - [規則, 取代函式]
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const replaceInCjkLines = (text, replacements) => {
  let count = 0;
  const lines = text.split('\n').map((line) => {
    if (!CJK_CHAR_RE.test(line)) {
      return line;
    }
    const result = replaceAll(line, replacements);
    count += result.count;
    return result.text;
  });
  return { text: lines.join('\n'), count };
};

/**
 * 規則：中文句子裡的引號改成「」『』。只處理有中文的行，英文段落的引號不動。
 * @param {string} text - 文字
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const fixQuotes = (text) => replaceInCjkLines(text, [
  // 彎引號本身分得出左右，逐個轉換：跨段落的對白常常只在每段開頭放 “，到最後一段才收 ”
  [/“/g, () => '「'],
  [/”/g, () => '」'],
  [/"([^"\n]*)"/g, (match, content) => `「${content}」`],
  // 單引號也是英文的撇號（don't），只轉換內容有中文的
  [/(?<![A-Za-z])‘([^‘’\n]*)’(?![A-Za-z])/g, (match, content) => (CJK_CHAR_RE.test(content) ? `『${content}』` : null)],
  [/(?<![A-Za-z])'([^'\n]*)'(?![A-Za-z])/g, (match, content) => (CJK_CHAR_RE.test(content) ? `『${content}』` : null)]
]);

/** 中日文字後面接英數字 */
const CJK_BEFORE_ALNUM_RE = new RegExp(`([${CJK}])([A-Za-z0-9])`, 'gu');

/** 英數字（或 %）後面接中日文字 */
const ALNUM_BEFORE_CJK_RE = new RegExp(`([A-Za-z0-9%])([${CJK}])`, 'gu');

/**
 * 規則：中英文之間加空格。
 * @param {string} text - 文字
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const fixSpacing = (text) => replaceAll(text, [
  [CJK_BEFORE_ALNUM_RE, (match, cjk, alnum) => `${cjk} ${alnum}`],
  [ALNUM_BEFORE_CJK_RE, (match, alnum, cjk) => `${alnum} ${cjk}`]
]);

/** 行尾的空白（含全形空格） */
const TRAILING_SPACE_RE = /[ \t　]+$/;

/**
 * 規則：刪除多餘空行。去掉行尾空白、開頭與結尾的空行，連續空行合併成一行（或全部刪除）。
 * @param {string} text - 文字
 * @param {string} mode - BLANK_LINE_MODES 的值
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const fixBlankLines = (text, mode) => {
  let count = 0;
  const lines = [];
  let pendingBlank = false;
  let pendingCounted = false;
  for (const line of text.split('\n')) {
    const trimmed = line.replace(TRAILING_SPACE_RE, '');
    if (trimmed === '') {
      // 第一行之前的空行、以及重複的空行都刪掉；保留的那一行空行等遇到下一段文字再補上
      const isRemoved = pendingBlank || lines.length === 0 || mode === BLANK_LINE_MODES.remove;
      if (line !== '' || isRemoved) {
        count += 1;
      }
      if (!pendingBlank) {
        pendingCounted = line !== '' || isRemoved;
      }
      pendingBlank = lines.length > 0 && mode === BLANK_LINE_MODES.collapse;
      continue;
    }
    if (pendingBlank) {
      lines.push('');
      pendingBlank = false;
    }
    if (trimmed !== line) {
      count += 1;
    }
    lines.push(trimmed);
  }
  // 結尾的空行：原本要保留的那一行也刪掉，沒算過的話補算一處
  if (pendingBlank && !pendingCounted) {
    count += 1;
  }
  return { text: lines.join('\n'), count };
};

/** 行首的空白（含全形空格） */
const LEADING_SPACE_RE = /^[ \t　]*/;

/**
 * 規則：統一段首縮排。
 * @param {string} text - 文字
 * @param {string} mode - INDENT_MODES 的值
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const fixIndent = (text, mode) => {
  const indent = mode === INDENT_MODES.fullWidth ? FULL_WIDTH_INDENT : '';
  let count = 0;
  const lines = text.split('\n').map((line) => {
    if (line.trim() === '') {
      return line;
    }
    const result = indent + line.replace(LEADING_SPACE_RE, '');
    if (result !== line) {
      count += 1;
    }
    return result;
  });
  return { text: lines.join('\n'), count };
};

/**
 * 依規則 id 套用規則。
 * @param {string} id - 規則 id
 * @param {string} text - 文字
 * @param {{blankLineMode: string, indentMode: string}} options - 設定
 * @returns {{text: string, count: number}} 結果與修改處數
 */
const applyRule = (id, text, options) => {
  switch (id) {
    case 'punctuation':
      return fixPunctuation(text);
    case 'quotes':
      return fixQuotes(text);
    case 'spacing':
      return fixSpacing(text);
    case 'blankLines':
      return fixBlankLines(text, options.blankLineMode);
    case 'indent':
      return fixIndent(text, options.indentMode);
    default:
      return { text, count: 0 };
  }
};

/**
 * 依設定整理文字。關閉的規則不會修改文字，但仍會試算可修正的處數。
 * @param {string} text - 原文
 * @param {{rules: Object<string, boolean>, blankLineMode: string, indentMode: string}} [rawOptions] - 設定，省略時用預設值
 * @returns {{text: string, results: Array<{id: string, enabled: boolean, count: number}>, totalCount: number}}
 *   整理後的文字、每條規則的結果，以及實際修改的總處數
 */
export const formatText = (text, rawOptions) => {
  const options = normalizeOptions(rawOptions);
  let current = normalizeNewlines(text);
  const results = RULES.map((rule) => {
    const enabled = options.rules[rule.id];
    const result = applyRule(rule.id, current, options);
    if (enabled) {
      current = result.text;
    }
    return { id: rule.id, enabled, count: result.count };
  });
  const totalCount = results.filter((result) => result.enabled).reduce((sum, result) => sum + result.count, 0);
  return { text: current, results, totalCount };
};

/**
 * 字數統計用的分詞：中日韓單字、其他語言的單字（含 don't 這類撇號與 3.14、1,000 這類數字）、標點與符號。
 */
const COUNT_RE = new RegExp(
  `([${CJK}\\p{Script=Hangul}])|((?:(?![${CJK}\\p{Script=Hangul}])[\\p{L}\\p{N}\\p{M}])+(?:['’](?:(?![${CJK}\\p{Script=Hangul}])[\\p{L}\\p{N}\\p{M}])+|[.,]\\p{N}+)*)|([\\p{P}\\p{S}])`,
  'gu'
);

/**
 * 統計字數。字數的算法接近 Word 的「中文字數」：每個中日韓字算一字、每個英文單字（或一串數字）算一字。
 * @param {string} text - 文字
 * @returns {{cjk: number, words: number, punctuation: number, characters: number, charactersWithPunctuation: number, paragraphs: number, readingMinutes: number}}
 *   中日韓字數、英文單字數、標點符號數、不含標點的字數、含標點的字數、段落數（非空白的行）、預估閱讀分鐘數
 */
export const countText = (text) => {
  const normalized = normalizeNewlines(text);
  let cjk = 0;
  let words = 0;
  let punctuation = 0;
  for (const match of normalized.matchAll(COUNT_RE)) {
    if (match[1]) {
      cjk += 1;
    } else if (match[2]) {
      words += 1;
    } else {
      punctuation += 1;
    }
  }
  const paragraphs = normalized.split('\n').filter((line) => line.trim() !== '').length;
  return {
    cjk,
    words,
    punctuation,
    characters: cjk + words,
    charactersWithPunctuation: cjk + words + punctuation,
    paragraphs,
    readingMinutes: cjk / CJK_CHARS_PER_MINUTE + words / WORDS_PER_MINUTE
  };
};

/**
 * 換掉原文時的復原資料。連續按「填入範例」「清除」「取代原文」而中間沒有打字時，保留最初的原文，
 * 否則第二次會把自己打的草稿換成範例，再也找不回來。
 * @param {{text: string, after: string, message: string}|null} undo - 目前的復原資料
 * @param {string} source - 目前的原文
 * @param {string} text - 新的原文
 * @param {string} message - 顯示在復原按鈕旁的說明
 * @returns {{text: string, after: string, message: string}|null} 新的復原資料；沒有東西可以復原時為 null
 */
export const createUndo = (undo, source, text, message) => {
  const original = undo && undo.after === source ? undo.text : source;
  return original && original !== text ? { text: original, after: text, message } : null;
};
