/**
 * 時間軸檢視器的畫面：人物表（含世界欄）、勢力表、鳥瞰、列表、檢查與人物詳情。
 * 不依賴 Vue 與 Bootstrap：網站上的工具頁和匯出的單一 HTML 共用這份程式。
 * 匯出時會把這個檔案和 timeline-core.js 串成一段程式，所以只用 `export const` 匯出，
 * import 也只能有下面這一行。
 */
import { DEAD, NONE, UNSET, ageAt, ancestorAt, colorOf, escapeHtml, isAlive, issuesToText, stateAt, timeLabel, worldTags } from '/js/tools/timeline-core.js';

/** 畫面的種類 */
const VIEWS = [
  { key: 'people', label: '人物表' },
  { key: 'factions', label: '勢力表' },
  { key: 'overview', label: '鳥瞰' },
  { key: 'list', label: '列表' },
  { key: 'checks', label: '檢查' }
];

/** 欄寬（px）：表格用 table-layout: fixed，需要明確的寬度 */
const WIDTH = { time: 104, person: 172, world: 232, worldSplit: 148, faction: 150, overview: 22 };

/**
 * 依時間點與名稱索引事件，畫表格時不用每格重新搜尋。
 * @param {Object} model - 時間軸模型
 * @returns {{byPerson: Map<string, Map<string, Object[]>>, world: Map<string, Object[]>}} 索引
 */
const indexEvents = (model) => {
  const byPerson = new Map();
  const world = new Map();
  for (const event of model.events) {
    for (const tag of event.tags) {
      if (tag.kind !== 'person') {
        continue;
      }
      if (!byPerson.has(tag.name)) {
        byPerson.set(tag.name, new Map());
      }
      const map = byPerson.get(tag.name);
      if (!map.has(event.time.key)) {
        map.set(event.time.key, []);
      }
      map.get(event.time.key).push(event);
    }
    if (!event.tags.some((t) => t.kind === 'person') || worldTags(event).length) {
      if (!world.has(event.time.key)) {
        world.set(event.time.key, []);
      }
      world.get(event.time.key).push(event);
    }
  }
  return { byPerson, world };
};

/**
 * 掛載時間軸檢視器。
 * @param {HTMLElement} root - 容器
 * @param {Object} model - parseTimeline 的結果
 * @param {Object} [options] - 選項
 * @param {Object} [options.state] - 初始狀態（例如上次的檢視方式）
 * @param {Function} [options.onStateChange] - 狀態改變時呼叫，參數是新的狀態
 * @returns {{update: Function, destroy: Function}} 更新模型與卸載的方法
 */
export const mountTimelineViewer = (root, model, options = {}) => {
  let data = model;
  let index = indexEvents(data);
  const isNarrow = typeof window.matchMedia === 'function' && window.matchMedia('(max-width: 767.98px)').matches;
  let state = {
    view: isNarrow ? 'list' : 'people',
    preset: '',
    colorBy: data.meta.colorBy,
    world: 'merged',
    factionLevel: 'top',
    from: '',
    to: '',
    query: '',
    ...options.state
  };

  /**
   * 讓狀態符合目前的檔案：沒有勢力時改用地點上色，不存在的人物組合與時間改回預設。
   * 初次掛載（沿用上一個檔案的狀態）與換檔時都要做。
   */
  const normalizeState = () => {
    const timeExists = (key) => !key || data.times.some((t) => t.key === key);
    state = {
      ...state,
      preset: data.meta.views.some((v) => v.name === state.preset) ? state.preset : '',
      from: timeExists(state.from) ? state.from : '',
      to: timeExists(state.to) ? state.to : '',
      colorBy: state.colorBy === 'factions' && !data.factions.items.size ? 'places' : state.colorBy
    };
  };
  normalizeState();

  root.classList.add('tlv');
  root.innerHTML = `
    <div class="tlv__toolbar">
      <div class="tlv__views" role="group" aria-label="檢視方式"></div>
      <div class="tlv__filters"></div>
    </div>
    <div class="tlv__legend" aria-label="圖例"></div>
    <div class="tlv__body"></div>
    <dialog class="tlv-detail" aria-labelledby="tlv-detail-title"><div class="tlv-detail__content"></div></dialog>`;
  const viewsEl = root.querySelector('.tlv__views');
  const filtersEl = root.querySelector('.tlv__filters');
  const legendEl = root.querySelector('.tlv__legend');
  const bodyEl = root.querySelector('.tlv__body');
  const dialog = root.querySelector('.tlv-detail');
  const dialogContent = root.querySelector('.tlv-detail__content');

  const personByName = () => new Map(data.people.map((p) => [p.name, p]));

  /** 目前選的人物 */
  const selectedPeople = () => {
    const view = data.meta.views.find((v) => v.name === state.preset);
    const map = personByName();
    return view ? view.people.map((name) => map.get(name)).filter(Boolean) : data.people;
  };

  /** 時間範圍內的時間點 */
  const timesInRange = () => {
    const from = data.times.find((t) => t.key === state.from);
    const to = data.times.find((t) => t.key === state.to);
    return data.times.filter((t) => (!from || t.sort >= from.sort) && (!to || t.sort <= to.sort));
  };

  const treeFor = (kind) => (kind === 'factions' ? data.factions : data.places);
  const spansFor = (person, kind) => (kind === 'factions' ? person.faction : person.location);
  const hasFactions = () => data.factions.items.size > 0;

  /**
   * 名稱的顏色樣式（給 style 屬性）。
   * @param {string} kind - places 或 factions
   * @param {string} name - 名稱
   * @returns {string} style 屬性的內容
   */
  const colorStyle = (kind, name) => {
    const color = colorOf(treeFor(kind), name);
    return color ? `--tlv-c:${color}` : '';
  };

  /**
   * 世界事件的標籤顏色：地點優先，再找勢力。
   * @param {Object} tag - 標籤
   * @returns {string} style 屬性的內容
   */
  const tagStyle = (tag) => colorStyle(tag.kind === 'faction' ? 'factions' : 'places', tag.name);

  const timeHeader = (time) => {
    const label = timeLabel(data.meta, time);
    return `<th scope="row" class="tlv-table__time"><span>${escapeHtml(label.main)}</span>${
      label.others.map((o) => `<small>${escapeHtml(o)}</small>`).join('')}</th>`;
  };

  const personButton = (name, className = 'tlv-person-btn') =>
    `<button type="button" class="${className}" data-person="${escapeHtml(name)}">${escapeHtml(name)}</button>`;

  const eventText = (event) => `${event.major ? '<span class="tlv-major-mark" aria-label="大事件">！</span>' : ''}${escapeHtml(event.text)}`;

  // ---------- 工具列 ----------
  const renderToolbar = () => {
    const errors = data.issues.filter((i) => i.level !== 'info').length;
    viewsEl.innerHTML = VIEWS.map((v) => `<button type="button" class="tlv-seg" data-view="${v.key}" aria-pressed="${state.view === v.key}">${v.label}${
      v.key === 'checks' && (errors || data.todos.length) ? `<span class="tlv-badge">${errors + data.todos.length}</span>` : ''}</button>`).join('');

    const parts = [];
    if (state.view !== 'checks') {
      const presetOptions = [`<option value="">全部人物（${data.people.length}）</option>`, ...data.meta.views.map((v) =>
        `<option value="${escapeHtml(v.name)}"${v.name === state.preset ? ' selected' : ''}>${escapeHtml(v.name)}（${v.people.length}）</option>`)];
      parts.push(`<label class="tlv-field"><span>人物</span><select class="tlv-select" data-field="preset">${presetOptions.join('')}</select></label>`);
    }
    if ((state.view === 'people' || state.view === 'overview') && hasFactions()) {
      parts.push(`<div class="tlv-field" role="group" aria-label="上色依據"><span>上色</span>${[['factions', '勢力'], ['places', '地點']].map(([key, label]) =>
        `<button type="button" class="tlv-seg tlv-seg--small" data-color="${key}" aria-pressed="${state.colorBy === key}">${label}</button>`).join('')}</div>`);
    }
    if (state.view === 'people') {
      parts.push(`<label class="tlv-field"><span>世界欄</span><select class="tlv-select" data-field="world">${[['merged', '合併成一欄'], ['split', '依名稱展開'], ['hidden', '隱藏']]
        .map(([key, label]) => `<option value="${key}"${state.world === key ? ' selected' : ''}>${label}</option>`).join('')}</select></label>`);
    }
    if (state.view === 'factions') {
      parts.push(`<label class="tlv-field"><span>勢力</span><select class="tlv-select" data-field="factionLevel">${[['top', '最上層'], ['all', '全部展開']]
        .map(([key, label]) => `<option value="${key}"${state.factionLevel === key ? ' selected' : ''}>${label}</option>`).join('')}</select></label>`);
    }
    if (state.view !== 'checks' && data.times.length) {
      const options = (selected, fallback) => data.times.map((t) => `<option value="${escapeHtml(t.key)}"${
        (selected || fallback) === t.key ? ' selected' : ''}>${escapeHtml(timeLabel(data.meta, t).main)}</option>`).join('');
      parts.push(`<div class="tlv-field"><span>時間</span><select class="tlv-select" data-field="from" aria-label="開始時間">${options(state.from, data.times[0].key)}</select>
        <span aria-hidden="true">～</span><select class="tlv-select" data-field="to" aria-label="結束時間">${options(state.to, data.times[data.times.length - 1].key)}</select></div>`);
    }
    if (state.view === 'list') {
      parts.push(`<label class="tlv-field tlv-field--grow"><span>搜尋</span><input type="search" class="tlv-input" data-field="query" value="${escapeHtml(state.query)}" placeholder="事件或名稱"></label>`);
    }
    filtersEl.innerHTML = parts.join('');
  };

  // ---------- 圖例 ----------
  const renderLegend = () => {
    if (state.view !== 'people' && state.view !== 'overview') {
      legendEl.innerHTML = '';
      legendEl.hidden = true;
      return;
    }
    const kind = state.colorBy;
    const tree = treeFor(kind);
    const used = new Set();
    let hasUnset = false;
    let hasNone = false;
    for (const person of selectedPeople()) {
      for (const span of spansFor(person, kind)) {
        if (span.value === UNSET) {
          hasUnset = true;
        } else if (span.value === NONE) {
          hasNone = true;
        } else if (span.value !== DEAD) {
          used.add(span.value);
        }
      }
    }
    const items = tree.order.filter((name) => used.has(name) && colorOf(tree, name));
    legendEl.hidden = false;
    legendEl.innerHTML = [
      ...items.map((name) => `<span class="tlv-legend__item"><i class="tlv-swatch" style="${colorStyle(kind, name)}"></i>${escapeHtml(name)}</span>`),
      hasNone ? '<span class="tlv-legend__item"><i class="tlv-swatch tlv-swatch--none"></i>無所屬</span>' : '',
      hasUnset ? `<span class="tlv-legend__item"><i class="tlv-swatch tlv-swatch--unset"></i>未設定 ${UNSET}</span>` : '',
      `<span class="tlv-legend__item"><span class="tlv-major-mark">！</span>大事件</span>`
    ].join('');
  };

  // ---------- 人物表 ----------
  /**
   * 人物表的一格。
   * @param {Object} person - 人物
   * @param {Object} time - 時間點
   * @returns {string} td 的 HTML
   */
  const personCell = (person, time) => {
    const events = index.byPerson.get(person.name)?.get(time.key) ?? [];
    if (!isAlive(person, time.sort) && !events.length) {
      return '<td class="tlv-cell"></td>';
    }
    const color = stateAt(spansFor(person, state.colorBy), time.sort);
    const location = stateAt(person.location, time.sort);
    const faction = stateAt(person.faction, time.sort);
    const isDeath = person.death && person.death.sort === time.sort;
    const classes = ['tlv-cell', 'tlv-cell--person'];
    let style = '';
    if (color.shown?.value === UNSET) {
      classes.push('tlv-cell--unset');
    } else if (color.shown && colorOf(treeFor(state.colorBy), color.shown.value)) {
      classes.push('tlv-cell--colored');
      style = colorStyle(state.colorBy, color.shown.value);
    }
    const chips = [];
    if (isDeath) {
      chips.push(`<span class="tlv-chip tlv-chip--dead">${DEAD} 死亡</span>`);
    }
    for (const [label, s] of [['地點', location], ['勢力', faction]]) {
      if (s.changed) {
        const value = s.changed.value === NONE ? '無所屬' : s.changed.value;
        chips.push(`<span class="tlv-chip">${label} → ${escapeHtml(value)}${s.changed.note ? `<small>（${escapeHtml(s.changed.note)}）</small>` : ''}</span>`);
      }
    }
    const summary = [person.name, timeLabel(data.meta, time).main, location.shown ? `地點：${location.shown.value}` : '', faction.shown ? `勢力：${faction.shown.value}` : '']
      .filter(Boolean).join('｜');
    return `<td class="${classes.join(' ')}" style="${style}" data-person="${escapeHtml(person.name)}" title="${escapeHtml(summary)}">${chips.join('')}${
      events.map((e) => `<p class="tlv-ev">${eventText(e)}</p>`).join('')}</td>`;
  };

  const worldColumns = () => {
    const names = new Set();
    let hasOther = false;
    for (const event of data.events) {
      const tags = worldTags(event);
      if (!tags.length && !event.tags.length) {
        hasOther = true;
      }
      tags.forEach((t) => names.add(`${t.kind}:${t.name}`));
    }
    const ordered = [
      ...data.places.order.filter((n) => names.has(`place:${n}`)).map((n) => ({ kind: 'place', name: n })),
      ...data.factions.order.filter((n) => names.has(`faction:${n}`)).map((n) => ({ kind: 'faction', name: n })),
      ...[...names].filter((k) => k.startsWith('unknown:')).map((k) => ({ kind: 'unknown', name: k.slice(8) }))
    ];
    if (hasOther) {
      ordered.push({ kind: 'other', name: '其他' });
    }
    return ordered;
  };

  const renderPeople = () => {
    const people = selectedPeople();
    const times = timesInRange();
    const world = state.world;
    const columns = world === 'split' ? worldColumns() : world === 'merged' ? [{ kind: 'merged', name: '世界' }] : [];
    const worldWidth = world === 'split' ? WIDTH.worldSplit : WIDTH.world;
    const width = WIDTH.time + columns.length * worldWidth + people.length * WIDTH.person;

    const head = `<tr><th scope="col" class="tlv-table__time">時間</th>${columns.map((c, i) => `<th scope="col" class="tlv-world${i === columns.length - 1 ? ' tlv-world--last' : ''}">${
      c.kind === 'merged' ? '世界' : `<span class="tlv-tag" style="${tagStyle(c)}">${escapeHtml(c.name)}</span>`}</th>`).join('')}${
      people.map((p) => `<th scope="col">${personButton(p.name)}</th>`).join('')}</tr>`;

    const rows = times.map((time) => {
      const worldEvents = columns.length ? index.world.get(time.key) ?? [] : [];
      const personCells = people.map((p) => personCell(p, time));
      const hasContent = worldEvents.length || personCells.some((c) => c.includes('tlv-ev') || c.includes('tlv-chip'));
      if (!hasContent) {
        return '';
      }
      const worldCells = columns.map((c, i) => {
        const items = c.kind === 'merged'
          ? worldEvents
          : worldEvents.filter((e) => (c.kind === 'other' ? !e.tags.length : worldTags(e).some((t) => t.name === c.name && t.kind === c.kind)));
        return `<td class="tlv-cell tlv-world${i === columns.length - 1 ? ' tlv-world--last' : ''}">${items.map((e) => `<p class="tlv-ev${e.major ? ' tlv-ev--major' : ''}">${
          c.kind === 'merged' ? worldTags(e).map((t) => `<span class="tlv-tag" style="${tagStyle(t)}">${escapeHtml(t.name)}</span>`).join('') : ''}${eventText(e)}</p>`).join('')}</td>`;
      }).join('');
      return `<tr>${timeHeader(time)}${worldCells}${personCells.join('')}</tr>`;
    }).join('');

    return tableShell('人物表', 'tlv-table--people', width,
      `<colgroup><col style="width:${WIDTH.time}px">${columns.map(() => `<col style="width:${worldWidth}px">`).join('')}${people.map(() => `<col style="width:${WIDTH.person}px">`).join('')}</colgroup>`,
      head, rows, people.length === 0 ? '這個組合沒有人物。' : '這段時間沒有事件。');
  };

  /**
   * 表格外框：可捲動的區域、固定的表頭與時間欄。
   * @param {string} label - 給螢幕閱讀器的區域名稱
   * @param {string} modifier - 表格的 BEM modifier class
   * @param {number} width - 表格寬度（px）
   * @param {string} colgroup - colgroup 的 HTML
   * @param {string} head - 表頭列的 HTML
   * @param {string} rows - 內容列的 HTML，空字串時顯示 emptyText
   * @param {string} emptyText - 沒有內容時的說明
   * @returns {string} HTML
   */
  const tableShell = (label, modifier, width, colgroup, head, rows, emptyText) => {
    if (!rows) {
      return `<p class="tlv-empty">${escapeHtml(emptyText)}</p>`;
    }
    return `<div class="tlv__scroll" role="region" aria-label="${escapeHtml(label)}" tabindex="0">
      <table class="tlv-table ${modifier}" style="width:${width}px">${colgroup}<thead>${head}</thead><tbody>${rows}</tbody></table></div>`;
  };

  // ---------- 勢力表 ----------
  const renderFactions = () => {
    if (!hasFactions()) {
      return '<p class="tlv-empty">這個檔案沒有「# 勢力」區段。</p>';
    }
    const tree = data.factions;
    const top = state.factionLevel === 'top';
    const people = selectedPeople();
    const columnOf = (value) => (value === NONE ? NONE : top ? ancestorAt(tree, value, 0) : value);
    // 只顯示這些人物用到的勢力，人物組合小時表格不會充滿空欄
    const used = new Set(people.flatMap((p) => p.faction.filter((s) => s.value !== UNSET && s.value !== DEAD).map((s) => columnOf(s.value))));
    const columns = tree.order.filter((name) => (!top || tree.items.get(name).depth === 0) && used.has(name));
    if (used.has(NONE)) {
      columns.push(NONE);
    }

    const head = `<tr><th scope="col" class="tlv-table__time">時間</th>${columns.map((name) => {
      const depth = name === NONE ? 0 : tree.items.get(name).depth;
      return `<th scope="col"><span class="tlv-tag" style="${name === NONE ? '' : colorStyle('factions', name)}">${'・'.repeat(depth)}${escapeHtml(name === NONE ? '無所屬' : name)}</span></th>`;
    }).join('')}</tr>`;

    // 只列出成員有變動的時間點（加入、離開、出生、死亡），成員不變的年份不重複顯示
    let previousMembers = '';
    const rows = timesInRange().map((time) => {
      const cells = new Map(columns.map((c) => [c, []]));
      const members = [];
      for (const person of people) {
        if (!isAlive(person, time.sort)) {
          continue;
        }
        const s = stateAt(person.faction, time.sort);
        const current = s.shown;
        if (!current || current.value === UNSET || !cells.has(columnOf(current.value))) {
          continue;
        }
        // 只有換到另一欄才算加入：最上層模式下，同一個上層勢力裡的轉換不算
        const previous = s.changed ? person.faction[person.faction.indexOf(s.changed) - 1] : null;
        const isNew = Boolean(s.changed) && columnOf(s.changed.value) === columnOf(current.value)
          && (!previous || previous.value === UNSET || columnOf(previous.value) !== columnOf(current.value));
        const title = [current.value, current.note].filter(Boolean).join('：');
        members.push(`${columnOf(current.value)}:${person.name}`);
        cells.get(columnOf(current.value)).push(`<button type="button" class="tlv-member${isNew ? ' tlv-member--new' : ''}" data-person="${escapeHtml(person.name)}" title="${
          escapeHtml(`${person.name}｜${title}${isNew ? '｜這一年加入' : ''}`)}">${escapeHtml(person.name)}${isNew ? '<span class="tlv-sr-only">（這一年加入）</span>' : ''}</button>`);
      }
      const key = members.join('|');
      if (!members.length || key === previousMembers) {
        previousMembers = key;
        return '';
      }
      previousMembers = key;
      return `<tr>${timeHeader(time)}${columns.map((c) => `<td class="tlv-cell">${cells.get(c).join('')}</td>`).join('')}</tr>`;
    }).join('');

    return tableShell('勢力表', 'tlv-table--factions', WIDTH.time + columns.length * WIDTH.faction,
      `<colgroup><col style="width:${WIDTH.time}px">${columns.map(() => `<col style="width:${WIDTH.faction}px">`).join('')}</colgroup>`,
      head, rows, '這段時間沒有人物有勢力資料。');
  };

  // ---------- 鳥瞰 ----------
  const renderOverview = () => {
    const people = selectedPeople();
    const times = timesInRange();
    const head = `<tr><th scope="col" class="tlv-table__time">時間</th>${people.map((p) => `<th scope="col" class="tlv-overview__name">${personButton(p.name, 'tlv-vname')}</th>`).join('')}</tr>`;
    const rows = times.map((time) => `<tr>${timeHeader(time)}${people.map((person) => {
      const events = index.byPerson.get(person.name)?.get(time.key) ?? [];
      if (!isAlive(person, time.sort) && !events.length) {
        return '<td class="tlv-dot-cell"></td>';
      }
      const s = stateAt(spansFor(person, state.colorBy), time.sort);
      const classes = ['tlv-dot-cell'];
      let style = '';
      if (s.shown?.value === UNSET) {
        classes.push('tlv-cell--unset');
      } else if (s.shown && colorOf(treeFor(state.colorBy), s.shown.value)) {
        classes.push('tlv-cell--colored');
        style = colorStyle(state.colorBy, s.shown.value);
      }
      const isDeath = person.death && person.death.sort === time.sort;
      const title = [person.name, timeLabel(data.meta, time).main, s.shown ? s.shown.value : '', ...events.map((e) => e.text)].filter(Boolean).join('｜');
      return `<td class="${classes.join(' ')}" style="${style}" data-person="${escapeHtml(person.name)}" title="${escapeHtml(title)}">${
        isDeath ? `<span class="tlv-dot tlv-dot--dead">${DEAD}</span>` : events.length ? '<span class="tlv-dot"></span>' : ''}</td>`;
    }).join('')}</tr>`).join('');
    return tableShell('鳥瞰', 'tlv-table--overview', WIDTH.time + people.length * WIDTH.overview,
      `<colgroup><col style="width:${WIDTH.time}px">${people.map(() => `<col style="width:${WIDTH.overview}px">`).join('')}</colgroup>`,
      head, rows, '這段時間沒有資料。');
  };

  // ---------- 列表 ----------
  const highlight = (text, query) => {
    const escaped = escapeHtml(text);
    if (!query) {
      return escaped;
    }
    const pattern = new RegExp(escapeHtml(query).replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi');
    return escaped.replace(pattern, (m) => `<mark>${m}</mark>`);
  };

  const renderList = () => {
    const selected = new Set(selectedPeople().map((p) => p.name));
    const query = state.query.trim().toLowerCase();
    const groups = timesInRange().map((time) => {
      const events = time.events.filter((e) => {
        const people = e.tags.filter((t) => t.kind === 'person');
        const relevant = !state.preset || !people.length || people.some((t) => selected.has(t.name));
        const matches = !query || e.text.toLowerCase().includes(query) || e.tags.some((t) => t.name.toLowerCase().includes(query));
        return relevant && matches;
      });
      if (!events.length) {
        return '';
      }
      const label = timeLabel(data.meta, time);
      return `<li class="tlv-list__group"><h3 class="tlv-list__time">${escapeHtml(label.main)}${label.others.map((o) => ` <small>${escapeHtml(o)}</small>`).join('')}</h3>
        <ul class="tlv-list__events">${events.map((e) => `<li class="tlv-list__event${e.major ? ' tlv-ev--major' : ''}">${e.tags.map((t) => (t.kind === 'person'
          ? `<button type="button" class="tlv-tag tlv-tag--person" data-person="${escapeHtml(t.name)}">${highlight(t.name, query)}</button>`
          : `<span class="tlv-tag" style="${tagStyle(t)}">${highlight(t.name, query)}</span>`)).join('')}${e.major ? '<span class="tlv-major-mark" aria-label="大事件">！</span>' : ''}${highlight(e.text, query)}</li>`).join('')}</ul></li>`;
    }).join('');
    return groups ? `<ol class="tlv-list">${groups}</ol>` : '<p class="tlv-empty">沒有符合的事件。</p>';
  };

  // ---------- 檢查 ----------
  const renderChecks = () => {
    const levelText = { error: '錯誤', warning: '警告', info: '提醒' };
    const issues = data.issues.map((i) => `<li class="tlv-issue tlv-issue--${i.level}"><span class="tlv-issue__level">${levelText[i.level]}</span>${
      i.line ? `<span class="tlv-issue__line">第 ${i.line} 行</span>` : ''}<span>${escapeHtml(i.message)}</span></li>`).join('');
    const todos = data.todos.map((t) => `<li class="tlv-issue"><span class="tlv-issue__line">第 ${t.line} 行</span><span>${personButton(t.person, 'tlv-link-btn')}的${escapeHtml(t.field)}，${
      escapeHtml(timeLabel(data.meta, t.time).main)} 起未設定</span></li>`).join('');
    const counts = ['error', 'warning', 'info'].map((level) => [level, data.issues.filter((i) => i.level === level).length]);
    return `<div class="tlv-checks">
      <p class="tlv-checks__summary">${counts.map(([level, n]) => `${levelText[level]} ${n}`).join('・')}・未設定 ${data.todos.length}</p>
      <p class="tlv-checks__hint">把下面的結果複製給你的 AI，請它依格式說明修正檔案。</p>
      <p><button type="button" class="tlv-btn" data-copy="issues">複製給 AI 修正</button> <span class="tlv-copy-status" role="status"></span></p>
      <h3 class="tlv-checks__heading">檢查結果</h3>
      ${issues ? `<ul class="tlv-issues">${issues}</ul>` : '<p class="tlv-empty">沒有發現問題。</p>'}
      <h3 class="tlv-checks__heading">待補清單（${UNSET}）</h3>
      ${todos ? `<ul class="tlv-issues">${todos}</ul>` : '<p class="tlv-empty">沒有未設定的區間。</p>'}
    </div>`;
  };

  // ---------- 人物詳情 ----------
  /**
   * 生涯色帶：依區間的年份比例畫出每一段。
   * @param {Object} person - 人物
   * @param {string} kind - places 或 factions
   * @returns {string} HTML
   */
  const lifeBar = (person, kind) => {
    const spans = spansFor(person, kind).filter((s) => s.value !== DEAD);
    if (!spans.length) {
      return '<p class="tlv-empty">沒有資料。</p>';
    }
    const lastTime = data.times[data.times.length - 1];
    const end = person.death ? person.death.y : Math.max(lastTime ? lastTime.y : spans[spans.length - 1].time.y, spans[spans.length - 1].time.y);
    const start = spans[0].time.y;
    const total = Math.max(end - start, 1);
    const all = spansFor(person, kind);
    const segments = spans.map((span) => {
      const next = all.find((s) => s.time.sort > span.time.sort);
      const to = next ? next.time.y : end;
      const years = Math.max(to - span.time.y, 0);
      const value = span.value === NONE ? '無所屬' : span.value;
      const style = span.value === UNSET || span.value === NONE ? '' : colorStyle(kind, span.value);
      const classes = ['tlv-bar__seg', span.value === UNSET ? 'tlv-cell--unset' : style ? 'tlv-cell--colored' : ''].join(' ');
      const label = `${span.time.key}–${next ? next.time.key : ''} ${value}${span.note ? `（${span.note}）` : ''}`;
      return `<span class="${classes}" style="flex-grow:${Math.max(years, total / 60)};${style}" title="${escapeHtml(label)}">${escapeHtml(value)}</span>`;
    }).join('');
    const spanText = all.map((s) => `${s.time.key} ${s.value}${s.note ? `（${s.note}）` : ''}`).join(' → ');
    return `<div class="tlv-bar">${segments}</div><p class="tlv-bar__text">${escapeHtml(spanText)}</p>`;
  };

  const openPerson = (name) => {
    const person = personByName().get(name);
    if (!person) {
      return;
    }
    const label = (time) => {
      const l = timeLabel(data.meta, time);
      return `${l.main}${l.others.length ? `（${l.others.join('、')}）` : ''}`;
    };
    const life = [
      person.birth ? `${label(person.birth)} 起` : '',
      person.death ? `${label(person.death)} 死亡（${ageAt(person, person.death)} 歲）` : ''
    ].filter(Boolean).join('・');
    const events = data.events.filter((e) => e.tags.some((t) => t.kind === 'person' && t.name === name));
    dialogContent.innerHTML = `
      <div class="tlv-detail__header">
        <h2 id="tlv-detail-title" class="tlv-detail__title">${escapeHtml(person.name)}</h2>
        <button type="button" class="tlv-icon-btn" data-close aria-label="關閉">×</button>
      </div>
      ${life ? `<p class="tlv-detail__life">${escapeHtml(life)}</p>` : ''}
      ${person.fields.length ? `<dl class="tlv-detail__fields">${person.fields.map((f) => `<dt>${escapeHtml(f.key)}</dt><dd>${escapeHtml(f.value)}</dd>`).join('')}</dl>` : ''}
      <h3 class="tlv-detail__heading">地點</h3>${lifeBar(person, 'places')}
      ${hasFactions() || person.faction.length ? `<h3 class="tlv-detail__heading">勢力</h3>${lifeBar(person, 'factions')}` : ''}
      <h3 class="tlv-detail__heading">事件（${events.length}）</h3>
      ${events.length ? `<ol class="tlv-detail__events">${events.map((e) => {
        const age = ageAt(person, e.time);
        const others = e.tags.filter((t) => t.name !== name);
        return `<li><span class="tlv-detail__when">${escapeHtml(timeLabel(data.meta, e.time).main)}${age !== null ? `<small>${age} 歲</small>` : ''}</span><span>${eventText(e)}${
          others.length ? `<span class="tlv-detail__with">${others.map((t) => (t.kind === 'person' ? personButton(t.name, 'tlv-link-btn') : escapeHtml(t.name))).join('、')}</span>` : ''}</span></li>`;
      }).join('')}</ol>` : '<p class="tlv-empty">沒有事件。</p>'}`;
    if (!dialog.open) {
      dialog.showModal();
    }
    dialogContent.scrollTop = 0;
  };

  // ---------- 繪製 ----------
  const render = () => {
    renderToolbar();
    renderLegend();
    const renderers = { people: renderPeople, factions: renderFactions, overview: renderOverview, list: renderList, checks: renderChecks };
    bodyEl.innerHTML = (renderers[state.view] ?? renderPeople)();
  };

  const setState = (patch) => {
    state = { ...state, ...patch };
    render();
    options.onStateChange?.({ ...state });
  };

  const onClick = async (e) => {
    const target = e.target.closest('[data-view], [data-color], [data-person], [data-close], [data-copy]');
    if (e.target === dialog) {
      dialog.close();
      return;
    }
    if (!target || !root.contains(target)) {
      return;
    }
    if (target.dataset.view) {
      setState({ view: target.dataset.view });
    } else if (target.dataset.color) {
      setState({ colorBy: target.dataset.color });
    } else if (target.dataset.person !== undefined) {
      openPerson(target.dataset.person);
    } else if (target.hasAttribute('data-close')) {
      dialog.close();
    } else if (target.dataset.copy) {
      const status = root.querySelector('.tlv-copy-status');
      try {
        await navigator.clipboard.writeText(issuesToText(data, data.meta.title || undefined));
        status.textContent = '已複製';
      } catch {
        status.textContent = '無法複製，請檢查瀏覽器是否允許使用剪貼簿。';
      }
    }
  };

  const onChange = (e) => {
    const field = e.target.dataset?.field;
    if (field && field !== 'query') {
      setState({ [field]: e.target.value });
    }
  };

  let queryTimer = 0;
  const onInput = (e) => {
    if (e.target.dataset?.field !== 'query') {
      return;
    }
    clearTimeout(queryTimer);
    const value = e.target.value;
    queryTimer = setTimeout(() => {
      state = { ...state, query: value };
      bodyEl.innerHTML = renderList();
      options.onStateChange?.({ ...state });
    }, 200);
  };

  root.addEventListener('click', onClick);
  root.addEventListener('change', onChange);
  root.addEventListener('input', onInput);
  render();

  return {
    /**
     * 換成新的時間軸模型，保留目前的檢視狀態。
     * @param {Object} next - parseTimeline 的結果
     */
    update(next) {
      data = next;
      index = indexEvents(data);
      normalizeState();
      if (dialog.open) {
        dialog.close();
      }
      render();
    },
    /** 卸載檢視器 */
    destroy() {
      root.removeEventListener('click', onClick);
      root.removeEventListener('change', onChange);
      root.removeEventListener('input', onInput);
      root.innerHTML = '';
      root.classList.remove('tlv');
    }
  };
};
