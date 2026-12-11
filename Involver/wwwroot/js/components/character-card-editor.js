import { createApp } from 'vue';
import { sendJsonAsync } from '/js/api-client.js';

const MAX_FILE_BYTES = 1024 * 1024;

let nextId = 1;

/**
 * 產生編輯器內部用的唯一 ID（v-for 的 key 與 label 的 for）
 * @returns {number} ID
 */
const createId = () => {
  nextId += 1;
  return nextId;
};

/**
 * 伺服器的欄位清單轉成以分組為單位的編輯狀態，分組依第一次出現的順序
 * @param {Array<{group: string, label: string, long: boolean, hint: string, featured: boolean}>} fields - 欄位
 * @returns {Array<Object>} 分組
 */
const toGroups = (fields) => {
  const groups = [];
  const byName = new Map();
  fields.forEach((field) => {
    const name = field.group ?? '';
    if (!byName.has(name)) {
      const group = { id: createId(), name, open: groups.length === 0, fields: [] };
      byName.set(name, group);
      groups.push(group);
    }
    byName.get(name).fields.push({
      id: createId(),
      label: field.label ?? '',
      long: Boolean(field.long),
      hint: field.hint ?? '',
      featured: Boolean(field.featured),
      editing: false,
    });
  });
  return groups;
};

/**
 * 比對用的鍵：分組＋欄位名稱
 * @param {{group: string, label: string}} field - 欄位
 * @returns {string} 鍵
 */
const keyOf = (field) => `${field.group ?? ''}\u0001${field.label ?? ''}`;

/**
 * 掛載角色卡格式編輯器
 */
document.querySelectorAll('[data-character-card-editor]:not([data-v-app])').forEach((el) => {
  createApp({
    data() {
      return {
        groups: [],
        tab: 'fields',
        text: '',
        textDirty: false,
        importOpen: false,
        importText: '',
        importPreview: null,
        confirmGroupId: null,
        isBusy: false,
        message: '',
        error: null,
        maxFields: 40,
        importUrl: '',
        exportUrl: '',
      };
    },
    watch: {
      /**
       * 刪除分組在等第二次確認時才聽整頁的按下與按鍵，點了其他地方或移開焦點就取消確認
       * @param {?number} groupId - 等待確認的分組；null 代表沒有
       */
      confirmGroupId(groupId) {
        document.removeEventListener('pointerdown', this.cancelGroupConfirm, true);
        document.removeEventListener('keydown', this.cancelGroupConfirm, true);
        if (groupId !== null) {
          document.addEventListener('pointerdown', this.cancelGroupConfirm, true);
          document.addEventListener('keydown', this.cancelGroupConfirm, true);
        }
      },
    },
    computed: {
      /**
       * 送出與匯出用的欄位清單（分組名稱寫進每個欄位）
       * @returns {Array<Object>} 欄位
       */
      flatFields() {
        return this.groups.flatMap((group) => group.fields
          .filter((field) => field.label.trim())
          .map((field) => ({ group: group.name, label: field.label, long: field.long, hint: field.hint, featured: field.featured })));
      },
      fieldCount() {
        return this.groups.reduce((sum, group) => sum + group.fields.length, 0);
      },
      featuredCount() {
        return this.groups.reduce((sum, group) => sum + group.fields.filter((field) => field.featured).length, 0);
      },
      /**
       * 讀者預覽的分組：和伺服器的 CharacterCard.GroupForForm 相同的規則
       * @returns {Array<Object>} 分組
       */
      previewGroups() {
        const anyFeatured = this.featuredCount > 0;
        return this.groups
          .map((group) => ({ ...group, fields: group.fields.filter((field) => field.label.trim()) }))
          .filter((group) => group.fields.length > 0)
          .map((group, index) => {
            const featured = group.fields.filter((field) => field.featured);
            const hasFeatured = anyFeatured && featured.length > 0;
            return {
              id: group.id,
              name: group.name,
              total: group.fields.length,
              featuredCount: featured.length,
              open: hasFeatured || (!anyFeatured && index === 0),
              primary: hasFeatured ? featured : group.fields,
              more: hasFeatured ? group.fields.filter((field) => !field.featured) : [],
            };
          });
      },
    },
    mounted() {
      this.importUrl = el.dataset.importUrl;
      this.exportUrl = el.dataset.exportUrl;
      this.maxFields = Number.parseInt(el.dataset.maxFields, 10);
      this.groups = toGroups(JSON.parse(el.dataset.fields || '[]'));
    },
    methods: {
      countFeatured(group) {
        return group.fields.filter((field) => field.featured).length;
      },

      /**
       * 在分組最後新增一個欄位，並直接打開編輯
       * @param {Object} group - 分組
       */
      addField(group) {
        if (this.fieldCount >= this.maxFields) {
          return;
        }
        group.open = true;
        group.fields.push({ id: createId(), label: '', long: false, hint: '', featured: false, editing: true });
        this.$nextTick(() => {
          const field = group.fields[group.fields.length - 1];
          el.querySelector(`#card-field-label-${field.id}`)?.focus();
        });
      },

      /**
       * 新增一個分組，裡面先放一個空白欄位
       */
      addGroup() {
        if (this.fieldCount >= this.maxFields) {
          return;
        }
        const group = { id: createId(), name: '新分組', open: true, fields: [] };
        this.groups.push(group);
        this.addField(group);
      },

      /**
       * 移動分組
       * @param {number} index - 分組的位置
       * @param {number} delta - -1 上移，1 下移
       */
      moveGroup(index, delta) {
        const target = index + delta;
        if (target < 0 || target >= this.groups.length) {
          return;
        }
        const [group] = this.groups.splice(index, 1);
        this.groups.splice(target, 0, group);
      },

      /**
       * 在分組裡移動欄位
       * @param {Object} group - 分組
       * @param {number} index - 欄位的位置
       * @param {number} delta - -1 上移，1 下移
       */
      moveField(group, index, delta) {
        const target = index + delta;
        if (target < 0 || target >= group.fields.length) {
          return;
        }
        const [field] = group.fields.splice(index, 1);
        group.fields.splice(target, 0, field);
      },

      /**
       * 刪除欄位（儲存前都可以重新整理頁面還原）
       * @param {Object} group - 分組
       * @param {number} index - 欄位的位置
       */
      removeField(group, index) {
        const [field] = group.fields.splice(index, 1);
        this.message = `已刪除欄位「${field.label || '未命名'}」，按「儲存」後才會生效。`;
      },

      /**
       * 取消刪除分組的確認：只有在同一個刪除按鈕上點按、按 Enter 或空白鍵時保留，其他操作（包括按 Tab 移開焦點）都取消
       * @param {Event} event - pointerdown 或 keydown
       */
      cancelGroupConfirm(event) {
        const button = event.target.closest?.('[data-delete-group]');
        const isSameButton = button?.dataset.deleteGroup === String(this.confirmGroupId);
        const isActivation = event.type === 'pointerdown' || event.key === 'Enter' || event.key === ' ';
        if (!(isSameButton && isActivation)) {
          this.confirmGroupId = null;
        }
      },

      /**
       * 刪除分組：有欄位時要按第二次確認
       * @param {number} index - 分組的位置
       */
      removeGroup(index) {
        const group = this.groups[index];
        if (group.fields.length > 0 && this.confirmGroupId !== group.id) {
          this.confirmGroupId = group.id;
          return;
        }
        this.groups.splice(index, 1);
        this.confirmGroupId = null;
        this.message = `已刪除分組「${group.name || '未分組'}」，按「儲存」後才會生效。`;
      },

      /**
       * 切換分頁：進入文字模式時由伺服器產生 Markdown；離開時解析文字套用到欄位
       * @param {string} tab - fields、text 或 preview
       * @returns {Promise<void>}
       */
      async switchTabAsync(tab) {
        if (tab === this.tab) {
          return;
        }
        if (this.tab === 'text' && !(await this.applyTextAsync())) {
          return;
        }
        if (tab === 'text') {
          const result = await this.createExportAsync('md');
          if (!result) {
            return;
          }
          this.text = result.text;
          this.textDirty = false;
        }
        this.tab = tab;
      },

      /**
       * 文字模式改過時，解析後套用到欄位
       * @returns {Promise<boolean>} 可以繼續（沒有改或解析成功）時為 true
       */
      async applyTextAsync() {
        if (!this.textDirty) {
          return true;
        }
        const result = await this.createImportAsync(this.text);
        if (!result) {
          return false;
        }
        this.groups = toGroups(result.fields);
        this.textDirty = false;
        this.message = result.warnings.length ? result.warnings.join(' ') : '已套用文字模式的修改，按「儲存」後才會生效。';
        return true;
      },

      /**
       * 請伺服器把目前的欄位轉成 Markdown 或 JSON
       * @param {string} format - md 或 json
       * @returns {Promise<?{text: string, fileName: string}>} 結果；失敗時為 null
       */
      async createExportAsync(format) {
        this.isBusy = true;
        this.error = null;
        try {
          const response = await sendJsonAsync(this.exportUrl, 'POST', { fields: this.flatFields, format });
          return await response.json();
        } catch {
          this.error = '產生內容失敗，請稍後再試。';
          return null;
        } finally {
          this.isBusy = false;
        }
      },

      /**
       * 請伺服器解析 Markdown 或 JSON（不存檔）
       * @param {string} text - 內容
       * @returns {Promise<?{fields: Array<Object>, warnings: Array<string>}>} 結果；失敗時為 null 並顯示原因
       */
      async createImportAsync(text) {
        this.isBusy = true;
        this.error = null;
        try {
          const response = await sendJsonAsync(this.importUrl, 'POST', { text });
          const result = await response.json();
          if (result.errorMessage) {
            this.error = result.errorMessage;
            return null;
          }
          return result;
        } catch {
          this.error = '讀取失敗，請確認內容不超過 15 萬字後再試。';
          return null;
        } finally {
          this.isBusy = false;
        }
      },

      /**
       * 下載或複製目前的格式
       * @param {string} format - md 或 json
       * @param {string} mode - download 或 copy
       * @returns {Promise<void>}
       */
      async exportAsync(format, mode) {
        if (this.tab === 'text' && !(await this.applyTextAsync())) {
          return;
        }
        const result = await this.createExportAsync(format);
        if (!result) {
          return;
        }
        if (mode === 'copy') {
          try {
            await navigator.clipboard.writeText(result.text);
            this.message = '已複製 Markdown。';
          } catch {
            this.message = '沒辦法複製，請改用「下載 Markdown」或文字模式。';
          }
          return;
        }
        const type = format === 'json' ? 'application/json' : 'text/markdown';
        const url = URL.createObjectURL(new Blob([result.text], { type: `${type};charset=utf-8` }));
        const link = document.createElement('a');
        link.href = url;
        link.download = result.fileName;
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        this.message = `已下載 ${result.fileName}。`;
      },

      toggleImport() {
        this.importOpen = !this.importOpen;
        this.importPreview = null;
        this.importText = '';
      },

      /**
       * 讀取上傳的檔案並預覽
       * @param {Event} event - change 事件
       * @returns {Promise<void>}
       */
      async importFileAsync(event) {
        const [file] = event.target.files;
        event.target.value = '';
        if (!file) {
          return;
        }
        if (file.size > MAX_FILE_BYTES) {
          this.error = '檔案太大，角色卡格式最多 1 MB。';
          return;
        }
        await this.previewImportAsync(await file.text());
      },

      /**
       * 解析匯入的內容，顯示新增、刪除、沿用的欄位數
       * @param {string} text - 內容
       * @returns {Promise<void>}
       */
      async previewImportAsync(text) {
        if (!text.trim()) {
          this.error = '沒有內容可以匯入。';
          return;
        }
        const result = await this.createImportAsync(text);
        if (!result) {
          return;
        }
        const current = new Set(this.flatFields.map(keyOf));
        const incoming = new Set(result.fields.map(keyOf));
        this.importPreview = {
          fields: result.fields,
          warnings: result.warnings,
          added: [...incoming].filter((key) => !current.has(key)).length,
          removed: [...current].filter((key) => !incoming.has(key)).length,
          kept: [...incoming].filter((key) => current.has(key)).length,
          groups: [...new Set(result.fields.map((field) => field.group || '未分組'))],
        };
      },

      /**
       * 把預覽的匯入結果套用到編輯器（還沒存檔）
       */
      applyImport() {
        this.groups = toGroups(this.importPreview.fields);
        this.importOpen = false;
        this.importPreview = null;
        this.importText = '';
        this.textDirty = false;
        if (this.tab === 'text') {
          this.tab = 'fields';
        }
        this.message = '已套用匯入的格式，確認後按「儲存角色卡格式」。';
      },

      /**
       * 儲存：文字模式改過時先套用，再送出表單
       * @returns {Promise<void>}
       */
      async saveAsync() {
        if (this.tab === 'text' && !(await this.applyTextAsync())) {
          return;
        }
        if (this.flatFields.length === 0) {
          this.error = '角色卡至少要有一個有名稱的欄位。';
          return;
        }
        this.isBusy = true;
        await this.$nextTick();
        this.$refs.form.submit();
      },
    },
  }).mount(el);
});
