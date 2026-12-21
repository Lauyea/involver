/**
 * 送出留言前檢查疑似寫錯的擲骰指令（Issue #301）。
 *
 * 網站只認 DiceXXDYY（Involver/Helpers/DiceHelper.cs）：Dice 開頭、D 大寫、顆數與面數都是兩位數。
 * 格式不對時伺服器會靜默不擲，作者很難發現，所以送出前在這裡提醒；提醒不擋送出。
 *
 * 判斷「會不會擲」完全照 DiceHelper 的規則：從 "Dice" 開始的第 7 個字元要是 D，
 * 第 5～6、8～9 個字元用 .NET 的 int.TryParse 解析（允許前後空白與正負號）且都大於 0。
 * 這個模組只讀取，不會改內容。
 */

/** 一次最多擲幾顆、骰子最多幾面（DiceXXDYY 都是兩位數） */
export const MAX_DICE_VALUE = 99;

/** 疑似擲骰指令：有 Dice（不分大小寫）、數字、D、數字，中間可以有空白 */
const DICE_COMMAND_PATTERN = /dice[ \t ]*(\d+)[ \t ]*d[ \t ]*(\d+)/gi;

/**
 * 少了 Dice 前綴、但用括號包起來，明顯想擲骰的寫法，例如【02D10】、[2D6]。
 * 沒有括號的 2D10 不抓，避免把型號、「3D」這類文字誤判成骰子。
 */
const BRACKETED_DICE_PATTERN = /[【［[][ \t　]*(\d{1,3})[ \t　]*[dDｄＤ][ \t　]*(\d{1,3})[ \t　]*[】］\]]/g;

/** .NET int.TryParse（NumberStyles.Integer）接受的寫法：前後空白、一個正負號、數字 */
const DOTNET_INTEGER_PATTERN = /^[\t\n\v\f\r ]*[+-]?\d+[\t\n\v\f\r ]*$/;

/** 取純文字時要在後面補換行的區塊元素，避免相鄰段落的文字黏在一起 */
const BLOCK_SELECTOR = 'p, div, li, h1, h2, h3, h4, h5, h6, blockquote, td, th, br';

/**
 * 用和 .NET int.TryParse 相同的規則解析整數。
 * @param {string} text - 要解析的文字
 * @returns {number} 解析出的整數；不合格式時為 NaN
 */
function parseDotnetInteger(text) {
  return DOTNET_INTEGER_PATTERN.test(text) ? Number.parseInt(text, 10) : Number.NaN;
}

/**
 * 判斷從 index 開始的文字會不會被 DiceHelper.ReplaceRollDiceString 擲骰。
 * @param {string} text - 整段內容
 * @param {number} index - 指令開頭（"Dice" 的 D）的位置
 * @returns {boolean} 伺服器會擲骰時為 true
 */
function isRolledByServer(text, index) {
  if (!text.startsWith('Dice', index) || text.length < index + 9 || text[index + 6] !== 'D') {
    return false;
  }

  const count = parseDotnetInteger(text.slice(index + 4, index + 6));
  const faces = parseDotnetInteger(text.slice(index + 7, index + 9));
  return count > 0 && faces > 0;
}

/**
 * 數字補成兩位數，例如 2 → 02。
 * @param {number} value - 1～99 的數字
 * @returns {string} 兩位數的字串
 */
const padTwoDigits = (value) => String(value).padStart(2, '0');

/**
 * 依顆數與面數產生修改建議。
 * @param {number} count - 想擲的顆數
 * @param {number} faces - 骰子面數
 * @returns {string} 給作者看的建議
 */
export function getFixHint(count, faces) {
  if (count === 0 || faces === 0) {
    return '顆數和面數至少要 1。';
  }

  if (faces > MAX_DICE_VALUE) {
    return `骰子最多 ${MAX_DICE_VALUE} 面。`;
  }

  if (count > MAX_DICE_VALUE) {
    const parts = Math.ceil(count / MAX_DICE_VALUE);
    const base = Math.floor(count / parts);
    const commands = Array.from(
      { length: parts },
      (_, i) => `Dice${padTwoDigits(base + (i < count % parts ? 1 : 0))}D${padTwoDigits(faces)}`
    );
    return `一次最多擲 ${MAX_DICE_VALUE} 顆，請拆成 ${commands.join(' ')}。`;
  }

  return `請改成 Dice${padTwoDigits(count)}D${padTwoDigits(faces)}。`;
}

/**
 * 數一段文字裡會被伺服器擲骰的指令有幾個。
 * @param {string} text - 要數的文字（純文字或 HTML）
 * @returns {number} 會擲骰的指令數量
 */
export function countRolledCommands(text) {
  let total = 0;
  let index = text.indexOf('Dice');
  while (index !== -1) {
    if (isRolledByServer(text, index)) {
      total++;
      index = text.indexOf('Dice', index + 9);
    } else {
      index = text.indexOf('Dice', index + 1);
    }
  }

  return total;
}

/**
 * 找出疑似寫錯的擲骰指令。
 * @param {string} text - 留言的純文字
 * @param {string} [html] - 留言的 HTML（伺服器實際處理的內容）；用來找出被粗體、連結等格式切開的指令
 * @returns {Array<{text: string, hint: string}>} 每一處問題：原本的寫法（被格式切開時為空字串）與修改建議
 */
export function findDiceSyntaxIssues(text, html = text) {
  const issues = [];
  const seen = new Set();

  /**
   * 加入一筆問題，同樣的寫法只列一次。
   * @param {string} source - 原本的寫法
   * @param {string} hint - 修改建議
   */
  const addIssue = (source, hint) => {
    const key = `${source}\u0000${hint}`;
    if (!seen.has(key)) {
      seen.add(key);
      issues.push({ text: source, hint });
    }
  };

  for (const match of text.matchAll(DICE_COMMAND_PATTERN)) {
    const count = Number.parseInt(match[1], 10);
    const faces = Number.parseInt(match[2], 10);

    if (isRolledByServer(text, match.index)) {
      // 會擲骰，但伺服器只讀到第 9 個字元，後面的數字留在文字裡，擲的不是作者想的骰子
      if (match[0].length > 9) {
        const rolled = text.slice(match.index, match.index + 9);
        const leftover = match[0].slice(9);
        const facesWritten = text.slice(match.index + 7, match.index + 9);
        addIssue(match[0], /^\d{2}$/.test(facesWritten)
          ? `骰子最多 ${MAX_DICE_VALUE} 面，這樣寫會擲成 ${rolled}，後面多出「${leftover}」。`
          : `這樣寫會擲成 ${rolled}，和你想的不同。${getFixHint(count, faces)}`);
      }

      continue;
    }

    addIssue(match[0], getFixHint(count, faces));
  }

  for (const match of text.matchAll(BRACKETED_DICE_PATTERN)) {
    const count = Number.parseInt(match[1], 10);
    const faces = Number.parseInt(match[2], 10);
    addIssue(match[0], `少了 Dice，網站不會擲骰。${getFixHint(count, faces)}`);
  }

  if (countRolledCommands(html) < countRolledCommands(text)) {
    addIssue('', '有骰子指令被粗體、斜體、連結等格式切開，網站不會擲骰。請讓整個指令套用同樣的格式。');
  }

  return issues;
}

/**
 * 取出 HTML 的純文字，區塊元素之間補上換行。
 * @param {string} html - 編輯器的 HTML 內容
 * @returns {string} 純文字
 */
export function getPlainText(html) {
  const doc = new DOMParser().parseFromString(html, 'text/html');
  doc.body.querySelectorAll(BLOCK_SELECTOR).forEach((element) => element.after('\n'));
  return doc.body.textContent ?? '';
}

/**
 * 去掉所有屬性後重新序列化 HTML，避免連結網址等屬性裡的文字被算成擲骰指令。
 * 伺服器只擲 HTML 文字裡的指令，屬性裡的不擲（Issue #403）；這裡用來比較「文字裡的指令有沒有被標籤切開」。
 * @param {string} html - 編輯器的 HTML 內容
 * @returns {string} 沒有屬性的 HTML
 */
export function getHtmlWithoutAttributes(html) {
  const doc = new DOMParser().parseFromString(html, 'text/html');
  doc.body.querySelectorAll('*').forEach((element) => {
    [...element.attributes].forEach((attribute) => element.removeAttribute(attribute.name));
  });
  return doc.body.innerHTML;
}

/**
 * 檢查編輯器的 HTML 內容裡疑似寫錯的擲骰指令。
 * @param {string} html - 編輯器的 HTML 內容
 * @returns {Array<{text: string, hint: string}>} 每一處問題與修改建議；沒有問題時為空陣列
 */
export function checkDiceSyntax(html) {
  return findDiceSyntaxIssues(getPlainText(html), getHtmlWithoutAttributes(html));
}
