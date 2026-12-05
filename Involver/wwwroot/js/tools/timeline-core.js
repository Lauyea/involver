/**
 * 時間軸檢視器的核心邏輯：解析時間軸 Markdown、檢查錯誤、查詢某人某時的地點與勢力。
 * 格式說明：/files/timeline/timeline-format.md
 *
 * 這個檔案不依賴 DOM，匯出的單一 HTML 也會內嵌它。
 * 為了讓匯出時能把它和 timeline-view.js 串成一段程式，只用 `export const` 匯出，不 import 其他模組。
 */

/** 死亡 */
export const DEAD = '†';

/** 作者還沒決定 */
export const UNSET = '?';

/** 不屬於任何勢力 */
export const NONE = '無';

/** 區段名稱（含英文別名）對應到內部的 key */
const SECTION_NAMES = {
  地點: 'places',
  places: 'places',
  locations: 'places',
  勢力: 'factions',
  factions: 'factions',
  人物: 'people',
  characters: 'people',
  people: 'people',
  時間序: 'timeline',
  時間軸: 'timeline',
  timeline: 'timeline',
  events: 'timeline'
};

const TIME_PATTERN = /^(-?\d+)(?:-(\d{1,2}))?(?:-(\d{1,2}))?(?!\d)/;
const COLOR_PATTERN = /^#(?:[0-9a-f]{3}|[0-9a-f]{6})$/i;

/**
 * 解析時間字串（`年`、`年-月`、`年-月-日`），只看開頭，後面的文字略過。
 * @param {string} text - 時間字串
 * @returns {{y: number, m: number, d: number, key: string, sort: number}|null} 時間；格式不符時為 null
 */
export const parseTime = (text) => {
  const match = TIME_PATTERN.exec(String(text).trim());
  if (!match) {
    return null;
  }
  const y = Number(match[1]);
  const m = match[2] ? Number(match[2]) : 0;
  const d = match[3] ? Number(match[3]) : 0;
  if (m > 12 || d > 31 || (d && !m)) {
    return null;
  }
  const pad = (n) => String(n).padStart(2, '0');
  const key = `${y}${m ? `-${pad(m)}` : ''}${d ? `-${pad(d)}` : ''}`;
  // 只寫年份的時間 m = 0，會排在同一年有月份的前面
  return { y, m, d, key, sort: (y * 100 + m) * 100 + d };
};

/**
 * 跳脫 HTML 特殊字元。
 * @param {*} value - 要顯示的值
 * @returns {string} 可以放進 HTML 的字串
 */
export const escapeHtml = (value) => String(value ?? '')
  .replace(/&/g, '&amp;')
  .replace(/</g, '&lt;')
  .replace(/>/g, '&gt;')
  .replace(/"/g, '&quot;')
  .replace(/'/g, '&#39;');

/**
 * 把多行 HTML 註解換成同樣行數的空白，讓錯誤訊息的行號對得上原檔。
 * @param {string} text - 原始文字
 * @returns {string} 去掉註解的文字
 */
const stripComments = (text) => text.replace(/<!--[\s\S]*?-->/g, (comment) => comment.replace(/[^\n]/g, ''));

/**
 * 切開「鍵: 值」，半形與全形冒號都接受。
 * @param {string} line - 一行文字
 * @returns {[string, string]|null} 鍵與值
 */
const splitKeyValue = (line) => {
  const match = /^\s*([^:：]+?)\s*[:：]\s*(.*)$/.exec(line);
  return match ? [match[1], match[2].trim()] : null;
};

/**
 * 切開以頓號或逗號分隔的名稱。
 * @param {string} text - 名稱列表
 * @returns {string[]} 名稱
 */
const splitNames = (text) => text.split(/[、,，]/).map((s) => s.trim()).filter(Boolean);

/**
 * 解析區間的一個值，拆出括號裡的說明。
 * @param {string} raw - 例如 `東蒼銀（兼青龍幫主）`
 * @returns {{value: string, note: string}} 值與說明
 */
const parseSpanValue = (raw) => {
  const match = /^(.*?)\s*[（(]([^（()）]*)[）)]\s*$/.exec(raw);
  if (match && match[1]) {
    return { value: match[1].trim(), note: match[2].trim() };
  }
  return { value: raw.trim(), note: '' };
};

/**
 * 建立空的樹（地點或勢力）。
 * @returns {{items: Map<string, Object>, order: string[]}} 樹
 */
const createTree = () => ({ items: new Map(), order: [] });

/**
 * 解析時間軸 Markdown。
 * @param {string} source - 檔案內容
 * @returns {Object} 時間軸模型：meta、places、factions、people、times、events、todos、issues
 */
export const parseTimeline = (source) => {
  const issues = [];
  const addIssue = (level, line, message) => issues.push({ level, line, message });

  const text = stripComments(String(source ?? '').replace(/^﻿/, '').replace(/\r\n?/g, '\n'));
  const lines = text.split('\n');

  const meta = { title: '', calendar: '', colorBy: '', calendars: [], views: [] };
  let index = 0;

  // ---------- 檔頭 ----------
  if (lines[0]?.trim() === '---') {
    const end = lines.findIndex((line, i) => i > 0 && line.trim() === '---');
    if (end < 0) {
      addIssue('error', 1, '檔頭的 `---` 沒有結束。');
    } else {
      let inViews = false;
      const rawCalendars = [];
      for (let i = 1; i < end; i++) {
        const line = lines[i];
        if (!line.trim()) {
          continue;
        }
        const pair = splitKeyValue(line);
        if (!pair) {
          addIssue('warning', i + 1, `檔頭無法解析：「${line.trim()}」。`);
          continue;
        }
        const [key, value] = pair;
        if (/^\s/.test(line) && inViews) {
          meta.views.push({ name: key, people: splitNames(value), line: i + 1 });
          continue;
        }
        inViews = false;
        const calendarMatch = /^(.+?)\s*元年$/.exec(key);
        if (key === '標題') {
          meta.title = value;
        } else if (key === '曆法') {
          meta.calendar = value;
        } else if (key === '上色') {
          meta.colorBy = value === '地點' ? 'places' : value === '勢力' ? 'factions' : '';
          if (!meta.colorBy) {
            addIssue('warning', i + 1, '「上色」只能是「勢力」或「地點」。');
          }
        } else if (key === '檢視') {
          inViews = true;
        } else if (calendarMatch) {
          rawCalendars.push({ name: calendarMatch[1], value, line: i + 1 });
        } else {
          addIssue('info', i + 1, `檔頭的「${key}」目前不會用到。`);
        }
      }
      // 第二套曆法的元年要等主要曆法的名稱確定後才能解析
      for (const raw of rawCalendars) {
        const base = parseTime(stripCalendarPrefix(raw.value, meta.calendar));
        if (base) {
          meta.calendars.push({ name: raw.name, base });
        } else {
          addIssue('warning', raw.line, `「${raw.name} 元年」的時間無法解析：「${raw.value}」。`);
        }
      }
      index = end + 1;
    }
  }

  // ---------- 切出區段 ----------
  const sections = { places: [], factions: [], people: [], timeline: [] };
  const present = new Set();
  let current = null;
  for (let i = index; i < lines.length; i++) {
    const heading = /^#\s+(.+?)\s*$/.exec(lines[i]);
    if (heading) {
      const key = SECTION_NAMES[heading[1].toLowerCase()] ?? SECTION_NAMES[heading[1]];
      if (key) {
        current = key;
        present.add(key);
      } else {
        current = null;
        addIssue('info', i + 1, `「${heading[1]}」不是時間軸的區段，內容會略過。`);
      }
      continue;
    }
    if (current) {
      sections[current].push({ text: lines[i], line: i + 1 });
    }
  }
  if (!present.has('timeline')) {
    addIssue('error', 0, '找不到「# 時間序」區段。');
  }

  const places = parseTree(sections.places, '地點', addIssue);
  const factions = parseTree(sections.factions, '勢力', addIssue);
  const people = parsePeople(sections.people, addIssue);
  const { times, events } = parseEvents(sections.timeline, meta.calendar, addIssue);

  // ---------- 名稱對應與檢查 ----------
  const peopleByName = new Map(people.map((p) => [p.name, p]));
  const hasPeopleSection = present.has('people');
  const autoRegister = {
    places: places.items.size === 0,
    factions: factions.items.size === 0
  };
  const todos = [];

  for (const person of people) {
    for (const [field, tree, kind, label] of [['location', places, 'places', '地點'], ['faction', factions, 'factions', '勢力']]) {
      const spans = person[field];
      spans.forEach((span, i) => {
        if (i > 0 && span.time.sort < spans[i - 1].time.sort) {
          addIssue('warning', span.line, `${person.name}的${label}區間時間倒退：${spans[i - 1].time.key} → ${span.time.key}。`);
        }
        if (i > 0 && spans[i - 1].value === DEAD) {
          addIssue('warning', span.line, `${person.name}的${label}在死亡（${DEAD}）之後還有值。`);
        }
        if (span.value === UNSET) {
          todos.push({ person: person.name, field: label, time: span.time, line: span.line });
          return;
        }
        if (span.value === DEAD || (span.value === NONE && field === 'faction')) {
          return;
        }
        if (!tree.items.has(span.value)) {
          if (autoRegister[kind]) {
            addTreeItem(tree, span.value, '', null);
          } else {
            addIssue('warning', span.line, `${person.name}的${label}「${span.value}」沒有登記在「# ${label}」。`);
          }
        }
      });
    }
  }

  for (const event of events) {
    event.tags = event.names.map((name) => {
      if (peopleByName.has(name)) {
        return { name, kind: 'person' };
      }
      if (places.items.has(name)) {
        return { name, kind: 'place' };
      }
      if (factions.items.has(name)) {
        return { name, kind: 'faction' };
      }
      if (!hasPeopleSection) {
        const person = createPerson(name, event.line);
        people.push(person);
        peopleByName.set(name, person);
        return { name, kind: 'person' };
      }
      addIssue('warning', event.line, `事件裡的「${name}」沒有登記（人物、地點、勢力都找不到）。`);
      return { name, kind: 'unknown' };
    });
  }

  for (const person of people) {
    const life = getLife(person);
    person.birth = life.birth;
    person.death = life.death;
  }

  for (const event of events) {
    for (const tag of event.tags) {
      const person = tag.kind === 'person' ? peopleByName.get(tag.name) : null;
      if (!person) {
        continue;
      }
      if (person.death && event.time.sort > person.death.sort) {
        addIssue('warning', event.line, `${person.name}在 ${person.death.key} 死亡，但 ${event.time.key} 還有事件。`);
      } else if (person.birth && event.time.sort < person.birth.sort) {
        addIssue('info', event.line, `${person.name}的第一個區間是 ${person.birth.key}，但 ${event.time.key} 就有事件。`);
      }
    }
  }

  for (const view of meta.views) {
    const missing = view.people.filter((name) => !peopleByName.has(name));
    if (missing.length) {
      addIssue('warning', view.line, `檢視「${view.name}」裡的 ${missing.join('、')} 不是已登記的人物。`);
    }
    view.people = view.people.filter((name) => peopleByName.has(name));
  }

  if (!meta.colorBy) {
    meta.colorBy = factions.items.size ? 'factions' : 'places';
  }

  issues.sort((a, b) => a.line - b.line);
  return { meta, places, factions, people, times, events, todos, issues };
};

/**
 * 去掉時間前面的曆法名稱，例如 `H.E. 12244` → `12244`。
 * @param {string} text - 時間文字
 * @param {string} calendar - 主要曆法的名稱
 * @returns {string} 去掉曆法名稱的文字
 */
const stripCalendarPrefix = (text, calendar) => {
  const trimmed = String(text).trim();
  if (calendar && trimmed.startsWith(calendar)) {
    return trimmed.slice(calendar.length).trim();
  }
  return trimmed;
};

/**
 * 在樹裡加入一個項目。
 * @param {Object} tree - 樹
 * @param {string} name - 名稱
 * @param {string} color - 顏色，沒有時為空字串
 * @param {string|null} parent - 上層名稱
 */
const addTreeItem = (tree, name, color, parent) => {
  const depth = parent ? tree.items.get(parent).depth + 1 : 0;
  tree.items.set(name, { name, color, parent, depth, children: [] });
  tree.order.push(name);
  if (parent) {
    tree.items.get(parent).children.push(name);
  }
};

/**
 * 解析地點或勢力的樹狀清單。
 * @param {{text: string, line: number}[]} rows - 區段內容
 * @param {string} label - 區段名稱（錯誤訊息用）
 * @param {Function} addIssue - 記錄問題
 * @returns {Object} 樹
 */
const parseTree = (rows, label, addIssue) => {
  const tree = createTree();
  const stack = [];
  for (const { text, line } of rows) {
    if (!text.trim()) {
      continue;
    }
    const match = /^(\s*)[-*+]\s+(.+?)\s*$/.exec(text);
    if (!match) {
      addIssue('warning', line, `「# ${label}」裡無法解析：「${text.trim()}」。`);
      continue;
    }
    const indent = match[1].replace(/\t/g, '  ').length;
    let name = match[2];
    let color = '';
    const colorMatch = /^(.*?)\s+(#[0-9a-fA-F]{3,6})$/.exec(name);
    if (colorMatch) {
      if (COLOR_PATTERN.test(colorMatch[2])) {
        name = colorMatch[1];
        color = colorMatch[2].toLowerCase();
      } else {
        addIssue('warning', line, `顏色「${colorMatch[2]}」要寫成 #rrggbb。`);
        name = colorMatch[1];
      }
    }
    while (stack.length && stack[stack.length - 1].indent >= indent) {
      stack.pop();
    }
    if (tree.items.has(name)) {
      addIssue('warning', line, `「# ${label}」裡的「${name}」重複登記。`);
      continue;
    }
    addTreeItem(tree, name, color, stack.length ? stack[stack.length - 1].name : null);
    stack.push({ indent, name });
  }
  return tree;
};

/**
 * 建立人物。
 * @param {string} name - 名稱
 * @param {number} line - 行號
 * @returns {Object} 人物
 */
const createPerson = (name, line) => ({ name, line, location: [], faction: [], fields: [], birth: null, death: null });

/**
 * 解析區間：`時間 值 → 時間 值`。
 * @param {string} text - 區間文字
 * @param {number} line - 行號
 * @param {string} owner - 錯誤訊息用的說明
 * @param {Function} addIssue - 記錄問題
 * @returns {Object[]} 區間
 */
const parseSpans = (text, line, owner, addIssue) => {
  const spans = [];
  for (const part of text.split(/\s*(?:→|->)\s*/)) {
    if (!part.trim()) {
      continue;
    }
    const match = /^(-?\d+(?:-\d{1,2}){0,2})\s+(.+)$/.exec(part.trim());
    const time = match ? parseTime(match[1]) : null;
    if (!time) {
      addIssue('warning', line, `${owner}無法解析「${part.trim()}」，要寫成「時間 值」。`);
      continue;
    }
    spans.push({ time, ...parseSpanValue(match[2]), line });
  }
  return spans;
};

/**
 * 解析「# 人物」區段。
 * @param {{text: string, line: number}[]} rows - 區段內容
 * @param {Function} addIssue - 記錄問題
 * @returns {Object[]} 人物
 */
const parsePeople = (rows, addIssue) => {
  const people = [];
  const names = new Set();
  let person = null;
  for (const { text, line } of rows) {
    if (!text.trim()) {
      continue;
    }
    const heading = /^##\s+(.+?)\s*$/.exec(text);
    if (heading) {
      const name = heading[1];
      if (names.has(name)) {
        addIssue('warning', line, `人物「${name}」重複登記，後面的內容會合併到第一次登記的地方。`);
        person = people.find((p) => p.name === name);
      } else {
        person = createPerson(name, line);
        people.push(person);
        names.add(name);
      }
      continue;
    }
    const item = /^\s*[-*+]\s+(.+)$/.exec(text);
    const pair = item ? splitKeyValue(item[1]) : null;
    if (!person || !pair) {
      addIssue('warning', line, `「# 人物」裡無法解析：「${text.trim()}」。`);
      continue;
    }
    const [key, value] = pair;
    if (key === '地點') {
      person.location.push(...parseSpans(value, line, `${person.name}的地點`, addIssue));
    } else if (key === '勢力') {
      person.faction.push(...parseSpans(value, line, `${person.name}的勢力`, addIssue));
    } else {
      person.fields.push({ key, value });
    }
  }
  return people;
};

/**
 * 解析「# 時間序」區段。
 * @param {{text: string, line: number}[]} rows - 區段內容
 * @param {string} calendar - 主要曆法的名稱
 * @param {Function} addIssue - 記錄問題
 * @returns {{times: Object[], events: Object[]}} 時間點與事件
 */
const parseEvents = (rows, calendar, addIssue) => {
  const times = [];
  const events = [];
  const byKey = new Map();
  let time = null;
  let last = null;
  for (const { text, line } of rows) {
    if (!text.trim()) {
      continue;
    }
    const heading = /^##\s+(.+?)\s*$/.exec(text);
    if (heading) {
      const parsed = parseTime(stripCalendarPrefix(heading[1], calendar));
      last = null;
      if (!parsed) {
        time = null;
        addIssue('error', line, `時間點「${heading[1]}」無法解析，要寫成「## ${calendar ? `${calendar} ` : ''}年」或「年-月」。`);
        continue;
      }
      if (byKey.has(parsed.key)) {
        addIssue('warning', line, `時間點 ${parsed.key} 重複出現，事件已合併到第一次出現的地方。`);
        time = byKey.get(parsed.key);
        continue;
      }
      if (times.length && parsed.sort < times[times.length - 1].sort) {
        addIssue('warning', line, `時間點 ${parsed.key} 排在 ${times[times.length - 1].key} 後面，時間要由早到晚。`);
      }
      time = { ...parsed, line, events: [] };
      times.push(time);
      byKey.set(parsed.key, time);
      continue;
    }
    const item = /^[-*+]\s+(.*)$/.exec(text);
    if (item && time) {
      const match = /^\[([^\]]*)\]\s*(.*)$/.exec(item[1]);
      const body = match ? match[2] : item[1];
      const major = /^[！!]/.test(body);
      last = {
        id: events.length,
        time,
        names: match ? splitNames(match[1]) : [],
        tags: [],
        text: major ? body.slice(1).trim() : body.trim(),
        major,
        line
      };
      events.push(last);
      time.events.push(last);
    } else if (/^\s+\S/.test(text) && last) {
      // 縮排的下一行接在上一則事件後面
      last.text += text.trim();
    } else {
      addIssue('warning', line, time ? `「# 時間序」裡無法解析：「${text.trim()}」。` : `「${text.trim()}」不在任何時間點底下。`);
    }
  }
  times.sort((a, b) => a.sort - b.sort);
  return { times, events };
};

/**
 * 取得人物的出生（第一個區間）與死亡時間。
 * @param {Object} person - 人物
 * @returns {{birth: Object|null, death: Object|null}} 出生與死亡時間
 */
const getLife = (person) => {
  const spans = [...person.location, ...person.faction];
  if (!spans.length) {
    return { birth: null, death: null };
  }
  const birth = spans.reduce((min, s) => (s.time.sort < min.sort ? s.time : min), spans[0].time);
  const deaths = spans.filter((s) => s.value === DEAD).map((s) => s.time);
  const death = deaths.length ? deaths.reduce((min, t) => (t.sort < min.sort ? t : min)) : null;
  return { birth, death };
};

/**
 * 查詢某個時間點的區間狀態。
 * `during` 是那個時間點當下的狀態（同一時間有兩個值時取前一個）；
 * `after` 是那個時間點之後的狀態；`changed` 表示這個時間點有新的值；
 * `shown` 是畫面上色用的狀態（死亡那一年沿用死亡前的值）。
 * @param {Object[]} spans - 區間
 * @param {number} sort - 時間的排序值
 * @returns {{during: Object|null, after: Object|null, shown: Object|null, changed: Object|null, isFirst: boolean}} 狀態
 */
export const stateAt = (spans, sort) => {
  let before = null;
  let during = null;
  let after = null;
  let changed = null;
  let isFirst = false;
  spans.forEach((span, i) => {
    if (span.time.sort < sort) {
      before = span;
      after = span;
    } else if (span.time.sort === sort) {
      if (!during) {
        during = span;
        isFirst = i === 0;
      }
      after = span;
      if (span.value !== DEAD && !changed) {
        changed = span;
      }
    }
  });
  during = during ?? before;
  const shown = during?.value === DEAD && during.time.sort === sort ? before : during;
  return { during, after, shown: shown?.value === DEAD ? null : shown, changed: isFirst ? null : changed, isFirst };
};

/**
 * 取得地點或勢力的顏色：自己沒有顏色時沿用上層。
 * @param {Object} tree - 樹
 * @param {string} name - 名稱
 * @returns {string} 顏色；沒有時為空字串
 */
export const colorOf = (tree, name) => {
  let item = tree.items.get(name);
  while (item) {
    if (item.color) {
      return item.color;
    }
    item = item.parent ? tree.items.get(item.parent) : null;
  }
  return '';
};

/**
 * 取得某一層的上層項目（depth 等於 level 的祖先；本身較淺時回傳自己）。
 * @param {Object} tree - 樹
 * @param {string} name - 名稱
 * @param {number} level - 層級，0 是最上層
 * @returns {string} 名稱
 */
export const ancestorAt = (tree, name, level) => {
  let item = tree.items.get(name);
  while (item && item.depth > level && item.parent) {
    item = tree.items.get(item.parent);
  }
  return item ? item.name : name;
};

/**
 * 換算第二套曆法的年份。元年那個時間算第 1 年；早於元年時回傳 null。
 * @param {{base: Object}} calendar - 曆法
 * @param {Object} time - 主要曆法的時間
 * @returns {number|null} 年份
 */
export const convertYear = (calendar, time) => {
  const { base } = calendar;
  const month = time.m || 1;
  const baseMonth = base.m || 1;
  const year = time.y - base.y + (month >= baseMonth ? 1 : 0);
  return year >= 1 ? year : null;
};

/**
 * 時間點的顯示文字。
 * @param {Object} meta - 檔頭
 * @param {Object} time - 時間
 * @returns {{main: string, others: string[]}} 主要曆法與其他曆法的文字
 */
export const timeLabel = (meta, time) => ({
  main: `${meta.calendar ? `${meta.calendar} ` : ''}${time.key}`,
  others: meta.calendars
    .map((c) => [c.name, convertYear(c, time)])
    .filter(([, year]) => year !== null)
    .map(([name, year]) => `${name} ${year}`)
});

/**
 * 某人在某時的年齡（以第一個區間的年份當出生年）。
 * @param {Object} person - 人物
 * @param {Object} time - 時間
 * @returns {number|null} 年齡；沒有區間或還沒出生時為 null
 */
export const ageAt = (person, time) => {
  if (!person.birth || time.sort < person.birth.sort) {
    return null;
  }
  return time.y - person.birth.y;
};

/**
 * 某時是否在人物的生存期間（第一個區間之後、死亡之前）。
 * @param {Object} person - 人物
 * @param {number} sort - 時間的排序值
 * @returns {boolean} 是否在世
 */
export const isAlive = (person, sort) => (!person.birth || sort >= person.birth.sort)
  && (!person.death || sort <= person.death.sort);

/**
 * 依世界事件的名稱分類：沒有名稱的事件歸到「其他」。
 * @param {Object} event - 事件
 * @returns {Object[]} 世界標籤（地點、勢力或未登記）
 */
export const worldTags = (event) => event.tags.filter((t) => t.kind !== 'person');

/**
 * 把檢查結果整理成可以貼給 AI 的文字。
 * @param {Object} model - 時間軸模型
 * @param {string} [fileName] - 檔名
 * @returns {string} 文字
 */
export const issuesToText = (model, fileName = '時間軸檔案') => {
  const levelText = { error: '錯誤', warning: '警告', info: '提醒' };
  const lines = [`以下是 Involver 時間軸檢視器對「${fileName}」的檢查結果。請依《Involver 時間軸格式說明》修正，沒有依據的內容不要自己編，改不了的地方列出來問我。`, ''];
  for (const issue of model.issues) {
    lines.push(`- [${levelText[issue.level]}] ${issue.line ? `第 ${issue.line} 行：` : ''}${issue.message}`);
  }
  if (model.todos.length) {
    lines.push('', `另外有 ${model.todos.length} 個「?」（未設定），如果能從現有事件或設定找到依據，請列出建議給我確認：`);
    for (const todo of model.todos) {
      lines.push(`- 第 ${todo.line} 行：${todo.person}的${todo.field}，${todo.time.key} 起`);
    }
  }
  return lines.join('\n');
};
