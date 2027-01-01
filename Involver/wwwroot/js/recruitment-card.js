/**
 * 角色募集頁的角色卡表單：填寫進度、長文字字數、這台裝置的自動暫存，
 * 以及「用 AI 協助填寫」的複製空白卡、貼上結果、上傳檔案。
 * 解析在伺服器（/api/v1/recruitments/{id}/card-imports），這裡只把結果填進表單，不會送出。
 */
import { sendJsonAsync } from '/js/api-client.js';

const MAX_FILE_BYTES = 1024 * 1024;
const SAVE_DELAY_MS = 600;
const COPY_FEEDBACK_MS = 2500;

const form = document.querySelector('[data-recruitment-card]');
const ai = document.querySelector('[data-recruitment-ai]');

/**
 * 欄位的暫存鍵：用分組＋欄位名稱，作者調整欄位順序後仍對得上
 * @param {HTMLElement} field - 欄位容器
 * @returns {string} 暫存鍵
 */
const fieldKey = (field) => `${field.dataset.group}\u0001${field.dataset.label}`;

/**
 * 角色卡表單
 */
class RecruitmentCardForm {
  /**
   * @param {HTMLFormElement} element - 表單
   */
  constructor(element) {
    this.element = element;
    this.storageKey = `recruitment-draft:${element.dataset.novelId}`;
    this.version = element.dataset.fieldsVersion;
    this.nameInput = element.querySelector('[data-card-name]');
    this.fields = [...element.querySelectorAll('[data-card-field]')];
    this.byIndex = new Map(this.fields.map((field) => [Number(field.dataset.index), field]));
    this.progressText = element.querySelector('[data-progress-text]');
    this.progressBar = element.querySelector('[data-progress-bar]');
    this.draftStatus = element.querySelector('[data-draft-status]');
    this.nextButton = element.querySelector('[data-next-empty]');
    this.featured = this.fields.filter((field) => field.dataset.featured === 'true');
    this.lastProgress = '';
    this.lastInput = null;
    this.saveTimer = 0;
  }

  /**
   * 綁定事件、還原暫存並更新進度
   */
  init() {
    this.element.addEventListener('input', (event) => {
      const field = event.target.closest('[data-card-field]');
      if (field) {
        this.updateCounter(field);
      }
      this.updateProgress();
      this.scheduleSave();
    });

    this.element.addEventListener('focusin', (event) => {
      if (event.target.matches('[data-card-input], [data-card-name]')) {
        this.lastInput = event.target;
      }
    });
    // 送出前馬上暫存，最後打的字才不會因為還沒到暫存的時間而漏掉
    this.element.addEventListener('submit', () => {
      clearTimeout(this.saveTimer);
      this.saveDraft();
    });
    this.nextButton?.addEventListener('click', () => this.focusNextEmpty());
    if (this.nextButton && this.featured.length === 0) {
      this.element.querySelector('[data-next-label]').textContent = '下一個未填的欄位';
    }

    if (this.element.dataset.restore === 'true') {
      this.restoreDraft();
    } else {
      this.saveDraft();
    }

    this.fields.forEach((field) => this.updateCounter(field));
    this.updateProgress();
  }

  /**
   * 欄位的輸入框
   * @param {HTMLElement} field - 欄位容器
   * @returns {HTMLInputElement|HTMLTextAreaElement} 輸入框
   */
  static inputOf(field) {
    return field.querySelector('[data-card-input]');
  }

  /**
   * 更新長文字欄位的字數
   * @param {HTMLElement} field - 欄位容器
   */
  updateCounter(field) {
    const counter = field.querySelector('[data-counter]');
    if (counter) {
      counter.textContent = `${RecruitmentCardForm.inputOf(field).value.length}／${counter.dataset.max}`;
    }
  }

  /**
   * 欄位有沒有填
   * @param {HTMLElement} field - 欄位容器
   * @returns {boolean} 去掉空白後有內容
   */
  static isFilled(field) {
    return RecruitmentCardForm.inputOf(field).value.trim().length > 0;
  }

  /**
   * 「下一個未填」要找的輸入框：角色名稱（必填），再來是重點欄位；作者沒有標重點時是全部欄位
   * @returns {Array<HTMLInputElement|HTMLTextAreaElement>} 還沒填的輸入框，依表單順序
   */
  emptyTargets() {
    const fields = this.featured.length > 0 ? this.featured : this.fields;
    const inputs = fields
      .filter((field) => !RecruitmentCardForm.isFilled(field))
      .map((field) => RecruitmentCardForm.inputOf(field));
    return this.nameInput.value.trim() ? inputs : [this.nameInput, ...inputs];
  }

  /**
   * 捲到下一個還沒填的重點欄位並聚焦，收合的分組會展開。
   * 從目前聚焦的欄位往後找，到底了再從頭找
   */
  focusNextEmpty() {
    const targets = this.emptyTargets();
    if (targets.length === 0) {
      return;
    }

    // 點按鈕時焦點已經移到按鈕上，所以用最後填寫的欄位判斷位置
    const current = this.lastInput;
    const after = current ? targets.find((input) => current.compareDocumentPosition(input) & Node.DOCUMENT_POSITION_FOLLOWING) : null;
    const target = after ?? targets[0];
    const field = target.closest('[data-card-field]');
    if (field) {
      RecruitmentCardForm.reveal(field);
    }
    target.scrollIntoView({ block: 'center' });
    target.focus({ preventScroll: true });
  }

  /**
   * 更新底部固定列的「重點 x／y · 全部 a／b」、進度條、「下一個未填」按鈕，以及各分組的已填數
   */
  updateProgress() {
    const filled = RecruitmentCardForm.isFilled;
    const featured = this.featured;
    const featuredFilled = featured.filter(filled).length;
    const allFilled = this.fields.filter(filled).length;

    // 內容沒變就不改，螢幕閱讀器才不會每打一個字就唸一次
    const [main, all] = featured.length > 0
      ? [`重點 ${featuredFilled}／${featured.length}`, ` · 全部 ${allFilled}／${this.fields.length}`]
      : [`已填 ${allFilled}／${this.fields.length}`, ''];
    if (this.progressText && `${main}${all}` !== this.lastProgress) {
      this.lastProgress = `${main}${all}`;
      const allPart = document.createElement('span');
      allPart.className = 'recruitment-card__progress-all';
      allPart.textContent = all;
      this.progressText.replaceChildren(main, allPart);
    }

    if (this.nextButton) {
      this.nextButton.hidden = this.emptyTargets().length === 0;
    }

    if (this.progressBar) {
      const total = featured.length > 0 ? featured.length : this.fields.length;
      const done = featured.length > 0 ? featuredFilled : allFilled;
      const percent = total === 0 ? 0 : Math.round((done / total) * 100);
      this.progressBar.setAttribute('aria-valuenow', String(percent));
      this.progressBar.querySelector('.progress-bar').style.width = `${percent}%`;
    }

    this.element.querySelectorAll('[data-card-group]').forEach((group) => {
      const groupFields = [...group.querySelectorAll('[data-card-field]')];
      const count = group.querySelector('[data-group-count]');
      count.textContent = `已填 ${groupFields.filter(filled).length}／${groupFields.length}`;
    });
  }

  /**
   * 稍後暫存，避免每打一個字就寫一次
   */
  scheduleSave() {
    clearTimeout(this.saveTimer);
    this.saveTimer = setTimeout(() => this.saveDraft(), SAVE_DELAY_MS);
  }

  /**
   * 把目前的內容暫存在這台裝置；全部空白時刪掉暫存
   */
  saveDraft() {
    const values = {};
    this.fields.forEach((field) => {
      const value = RecruitmentCardForm.inputOf(field).value;
      if (value.trim()) {
        values[fieldKey(field)] = value;
      }
    });
    const name = this.nameInput.value;

    try {
      if (!name.trim() && Object.keys(values).length === 0) {
        localStorage.removeItem(this.storageKey);
        return;
      }

      localStorage.setItem(this.storageKey, JSON.stringify({ version: this.version, savedAt: Date.now(), name, values }));
      this.showDraftStatus('已暫存在這台裝置');
    } catch {
      // 無痕模式或儲存空間已滿時不暫存，表單照常可以送出
    }
  }

  /**
   * 還原暫存的內容。作者改過格式時，依分組＋欄位名稱還原對得上的欄位
   */
  restoreDraft() {
    let draft = null;
    try {
      draft = JSON.parse(localStorage.getItem(this.storageKey) ?? 'null');
    } catch {
      draft = null;
    }

    if (!draft || typeof draft.values !== 'object' || draft.values === null) {
      return;
    }

    if (typeof draft.name === 'string' && draft.name && !this.nameInput.value) {
      this.nameInput.value = draft.name;
    }

    let restored = 0;
    this.fields.forEach((field) => {
      const value = draft.values[fieldKey(field)];
      const input = RecruitmentCardForm.inputOf(field);
      if (typeof value === 'string' && value) {
        // 送出時格式剛好變動的話，伺服器已經依欄位名稱填好對得上的欄位
        if (!input.value) {
          input.value = value.slice(0, input.maxLength > 0 ? input.maxLength : value.length);
        }
        RecruitmentCardForm.reveal(field);
        restored += 1;
      }
    });

    const lost = Object.keys(draft.values).length - restored;
    if (draft.version !== this.version) {
      this.showDraftStatus(`作者更新了角色卡格式，已依欄位名稱還原 ${restored} 個欄位${lost > 0 ? `，${lost} 個欄位對不上新的格式` : ''}，請確認後再送出`);
    } else if (restored > 0 || draft.name) {
      this.showDraftStatus('已還原這台裝置暫存的內容');
    }
  }

  /**
   * 展開欄位所在的分組與選填細節，讓填入的內容看得到
   * @param {HTMLElement} field - 欄位容器
   */
  static reveal(field) {
    let details = field.closest('details');
    while (details) {
      details.open = true;
      details = details.parentElement.closest('details');
    }
  }

  /**
   * 顯示暫存的狀態
   * @param {string} message - 訊息
   */
  showDraftStatus(message) {
    if (this.draftStatus) {
      this.draftStatus.textContent = message;
    }
  }

  /**
   * 把匯入的結果填進表單：只覆蓋檔案裡有內容的欄位
   * @param {{characterName: ?string, values: Array<?string>}} result - 伺服器解析的結果
   * @returns {number} 填入的欄位數（含角色名稱）
   */
  apply(result) {
    let count = 0;
    if (result.characterName) {
      this.nameInput.value = result.characterName;
      count += 1;
    }

    (result.values ?? []).forEach((value, index) => {
      const field = this.byIndex.get(index);
      if (!field || typeof value !== 'string' || !value) {
        return;
      }

      RecruitmentCardForm.inputOf(field).value = value;
      this.updateCounter(field);
      RecruitmentCardForm.reveal(field);
      count += 1;
    });

    this.updateProgress();
    this.saveDraft();
    return count;
  }
}

/**
 * 用 AI 協助填寫：複製空白卡、貼上結果、上傳檔案
 */
class RecruitmentAi {
  /**
   * @param {HTMLElement} element - 區塊
   * @param {RecruitmentCardForm} cardForm - 角色卡表單
   */
  constructor(element, cardForm) {
    this.element = element;
    this.cardForm = cardForm;
    this.importUrl = element.dataset.importUrl;
    this.report = element.querySelector('[data-import-report]');
    this.pastePanel = element.querySelector('[data-paste-panel]');
    this.pasteText = element.querySelector('[data-paste-text]');
    this.copyStatus = element.querySelector('[data-copy-status]');
    this.fileInput = element.querySelector('[data-import-file]');
    this.copyTimer = 0;
  }

  /**
   * 綁定按鈕
   */
  init() {
    this.element.addEventListener('click', (event) => {
      const button = event.target.closest('[data-action]');
      if (!button) {
        return;
      }

      const actions = {
        'copy-blank': () => this.copyBlankCardAsync(),
        'toggle-paste': () => this.togglePaste(),
        'import-paste': () => this.importAsync(this.pasteText.value),
        upload: () => this.fileInput.click(),
      };
      actions[button.dataset.action]?.();
    });

    this.fileInput.addEventListener('change', async (event) => {
      const [file] = event.target.files;
      event.target.value = '';
      if (!file) {
        return;
      }

      if (file.size > MAX_FILE_BYTES) {
        this.showError('檔案太大，角色卡檔案最多 1 MB。');
        return;
      }

      await this.importAsync(await file.text());
    });
  }

  /**
   * 把空白角色卡寫進剪貼簿
   * @returns {Promise<void>}
   */
  async copyBlankCardAsync() {
    const template = this.element.querySelector('[data-blank-card]');
    clearTimeout(this.copyTimer);
    try {
      await navigator.clipboard.writeText(template.content.textContent.trim());
      this.copyStatus.textContent = '已複製，貼給你的 AI 吧';
    } catch {
      this.copyStatus.textContent = '沒辦法複製，請改用「檔案」下載空白卡';
    }
    this.copyTimer = setTimeout(() => {
      this.copyStatus.textContent = '';
    }, COPY_FEEDBACK_MS);
  }

  /**
   * 顯示或收起貼上的欄位
   */
  togglePaste() {
    const open = this.pastePanel.hidden;
    this.pastePanel.hidden = !open;
    this.element.querySelector('[data-action="toggle-paste"][aria-controls]').setAttribute('aria-expanded', String(open));
    if (open) {
      this.pasteText.focus();
    }
  }

  /**
   * 送到伺服器解析，再填進表單
   * @param {string} text - Markdown 或 JSON
   * @returns {Promise<void>}
   */
  async importAsync(text) {
    if (!text.trim()) {
      this.showError('沒有內容可以匯入，請先貼上 AI 填好的角色卡。');
      return;
    }

    this.report.textContent = '讀取中…';
    let result = null;
    try {
      const response = await sendJsonAsync(this.importUrl, 'POST', { text });
      result = await response.json();
    } catch {
      this.showError('匯入失敗，請稍後再試；內容太長時請分開匯入。');
      return;
    }

    if (result.errorMessage) {
      this.showError(result.errorMessage);
      return;
    }

    // 欄位依位置對應：作者在頁面開啟後改了格式，位置就對不上，這時不要填入
    if (result.fieldsVersion !== undefined && String(result.fieldsVersion) !== this.cardForm.version) {
      this.showError('作者剛更新了角色卡格式，請重新整理頁面後再匯入一次（這次沒有填入任何欄位）。');
      return;
    }

    const count = this.cardForm.apply(result);
    this.showResult(count, result);
    if (!this.pastePanel.hidden) {
      this.pasteText.value = '';
      this.togglePaste();
    }
  }

  /**
   * 顯示錯誤
   * @param {string} message - 訊息
   */
  showError(message) {
    this.report.replaceChildren(RecruitmentAi.paragraph(message, 'alert alert-danger mb-0 mt-3'));
  }

  /**
   * 顯示匯入的結果：填入幾個欄位、對不上的欄位與內容、截斷的欄位
   * @param {number} count - 填入的欄位數
   * @param {Object} result - 伺服器解析的結果
   */
  showResult(count, result) {
    const box = document.createElement('div');
    box.className = 'alert alert-info mb-0 mt-3';
    box.append(RecruitmentAi.paragraph(`已填入 ${count} 個欄位，請檢查內容後再送出。`, 'mb-0'));

    (result.warnings ?? []).forEach((warning) => box.append(RecruitmentAi.paragraph(warning, 'mb-0 mt-2')));

    if (result.truncated?.length) {
      box.append(RecruitmentAi.paragraph(`超過字數上限、已截斷：${result.truncated.join('、')}`, 'mb-0 mt-2'));
    }

    if (result.unmatched?.length) {
      const details = document.createElement('details');
      details.className = 'recruitment-ai__unmatched mt-2';
      details.open = true;
      const summary = document.createElement('summary');
      summary.textContent = `${result.unmatched.length} 個欄位對不上這張角色卡，沒有填進表單`;
      details.append(summary);
      details.append(RecruitmentAi.paragraph('可以手動複製到合適的欄位，例如「其他」。', 'small mb-1'));
      const list = document.createElement('dl');
      list.className = 'recruitment-ai__unmatched-list';
      result.unmatched.forEach((item) => {
        const term = document.createElement('dt');
        term.textContent = item.name;
        const description = document.createElement('dd');
        description.textContent = item.value;
        list.append(term, description);
      });
      details.append(list);
      box.append(details);
    }

    this.report.replaceChildren(box);
  }

  /**
   * 建立一段文字
   * @param {string} text - 文字
   * @param {string} className - class
   * @returns {HTMLParagraphElement} 段落
   */
  static paragraph(text, className) {
    const element = document.createElement('p');
    element.className = className;
    element.textContent = text;
    return element;
  }
}

if (form) {
  const cardForm = new RecruitmentCardForm(form);
  cardForm.init();
  if (ai) {
    new RecruitmentAi(ai, cardForm).init();
  }
}
