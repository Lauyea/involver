/**
 * Involver 共用的 CKEditor 5 建立邏輯。
 *
 * CKEditor 由 LibMan 安裝到 wwwroot/lib/ckeditor5，並透過 _Layout.cshtml 的 import map
 * 對應到 'ckeditor5' 與 'ckeditor5/translations/zh.js'，不需要打包工具。
 * 文章表單（_ClassicEditorPartial）與留言區（comments.js）都從這裡建立編輯器，
 * 確保兩邊的工具列與外掛一致。
 */
import {
  Alignment,
  AutoImage,
  AutoLink,
  BlockQuote,
  Bold,
  ClassicEditor,
  Essentials,
  FindAndReplace,
  FontBackgroundColor,
  FontColor,
  GeneralHtmlSupport,
  Heading,
  HorizontalLine,
  Image,
  ImageCaption,
  ImageInsertViaUrl,
  ImageResize,
  ImageStyle,
  ImageTextAlternative,
  ImageToolbar,
  Indent,
  Italic,
  Link,
  List,
  MediaEmbed,
  Paragraph,
  PastePlainText,
  RemoveFormat,
  SourceEditing,
  Strikethrough,
  Style,
  Table,
  TableCaption,
  TableToolbar,
  TextTransformation,
  Underline,
  WordCount
} from 'ckeditor5';
import zhTranslations from 'ckeditor5/translations/zh.js';

/**
 * 載入內容時把嵌入影片的 iframe 還原成編輯器的媒體元素。
 * MediaEmbed 只認得外層的 data-oembed-url，但伺服器消毒後的內容不保留這個屬性，再次編輯時影片會不見。
 * 只還原 MediaEmbed 支援的網址，其他 iframe 照舊會被編輯器去掉。
 * @param {ClassicEditor} editor - 建立中的編輯器
 */
function RestoreEmbeddedMedia(editor) {
  editor.conversion.for('upcast').elementToElement({
    view: 'iframe',
    model: (viewElement, { writer }) => {
      const url = viewElement.getAttribute('src');
      const { registry } = editor.plugins.get('MediaEmbedEditing');
      return url && registry.hasMedia(url) ? writer.createElement('media', { url }) : null;
    }
  });
}

/**
 * 編輯器載入的外掛。
 * 對應舊版 Online Builder 打包的外掛組合；圖片只開放以網址插入，上傳功能尚未串接。
 */
const PLUGINS = [
  Alignment,
  AutoImage,
  AutoLink,
  BlockQuote,
  Bold,
  Essentials,
  FindAndReplace,
  FontBackgroundColor,
  FontColor,
  GeneralHtmlSupport,
  Heading,
  HorizontalLine,
  Image,
  ImageCaption,
  ImageInsertViaUrl,
  ImageResize,
  ImageStyle,
  ImageTextAlternative,
  ImageToolbar,
  Indent,
  Italic,
  Link,
  List,
  MediaEmbed,
  Paragraph,
  PastePlainText,
  RemoveFormat,
  RestoreEmbeddedMedia,
  SourceEditing,
  Strikethrough,
  Style,
  Table,
  TableCaption,
  TableToolbar,
  TextTransformation,
  Underline,
  WordCount
];

/** 主工具列按鈕 */
const TOOLBAR_ITEMS = [
  'heading',
  'style',
  '|',
  'bold',
  'italic',
  'underline',
  'strikethrough',
  'fontBackgroundColor',
  'fontColor',
  'removeFormat',
  'findAndReplace',
  '|',
  'alignment',
  'bulletedList',
  'numberedList',
  'outdent',
  'indent',
  'horizontalLine',
  '|',
  'link',
  'insertImage',
  'blockQuote',
  'insertTable',
  'mediaEmbed',
  'sourceEditing',
  'undo',
  'redo'
];

/** 「計算過程」段落的 class；樣式寫在 site.css 的擲骰章節（Issue #301） */
const CALC_NOTE_CLASS = 'calc-note';

/**
 * 樣式下拉的選項：作者選取段落套用「計算過程」，數值、擲骰、傷害計算顯示成灰色小字，結果敘述維持正文。
 * 刻意和系統擲骰標記的 dice-roll-info 用不同的 class，作者做不出看起來像系統擲骰的段落。
 */
const STYLE_DEFINITIONS = [
  {
    name: '計算過程',
    element: 'p',
    classes: [CALC_NOTE_CLASS]
  }
];

/**
 * General HTML Support 只放行「計算過程」用的 class，不開放任意 class 或 style 屬性；
 * 其他 class（包括伺服器加上的 dice-roll-info）照舊會被編輯器去掉。
 */
const HTML_SUPPORT_ALLOW = [
  {
    name: 'p',
    classes: [CALC_NOTE_CLASS]
  }
];

/** CKEditor 清單項目的識別屬性；每個約 50 字元，只在編輯器裡用，載入時會重新產生 */
const LIST_ITEM_ID_ATTRIBUTE = 'data-list-item-id';

/**
 * 移除輸出 HTML 裡清單項目的識別屬性（Issue #403）。伺服器的長度上限算的是送出的 HTML，
 * 三項清單就多了約 150 字元，畫面上的字數卻看不出來，作品簡介因此超過上限。
 * 用瀏覽器的 HTML 解析器處理，不用字串比對；template 的內容不會執行腳本或載入圖片。
 * @param {string} html - 編輯器輸出的 HTML
 * @returns {string} 移除識別屬性後的 HTML；沒有時原樣回傳
 */
const removeListItemIds = (html) => {
  if (!html.includes(LIST_ITEM_ID_ATTRIBUTE)) {
    return html;
  }

  const template = document.createElement('template');
  template.innerHTML = html;
  template.content.querySelectorAll(`[${LIST_ITEM_ID_ATTRIBUTE}]`).forEach((element) => element.removeAttribute(LIST_ITEM_ID_ATTRIBUTE));
  return template.innerHTML;
};

/**
 * 取得頂端 sticky 導覽列 (#TopHead) 的高度，讓編輯器的 sticky 工具列不會被遮住。
 * @returns {number} 導覽列高度 (px)
 */
const getStickyHeaderHeight = () => document.querySelector('#TopHead')?.offsetHeight ?? 0;

/** 編輯器介面樣式的檔名；與 _Layout.cshtml 一律載入的 ckeditor5-content.css 放在同一個資料夾 */
const EDITOR_STYLESHEET = 'ckeditor5-editor.css';

/** 載入中或已載入的編輯器樣式，同一頁建立多個編輯器時只載入一次 */
let editorStylesheetPromise = null;

/**
 * 載入 CKEditor 的編輯器介面樣式（約 200 KB）。只有建立編輯器的頁面才需要，所以不放在 _Layout 讓每一頁都下載。
 * 插在 ckeditor5-content.css 後面，維持原本的樣式順序，讓 site.css 的覆寫（含深色模式）仍然生效；
 * 網址沿用 content 樣式的版本參數（asp-append-version），升級 CKEditor 後不會用到快取裡的舊檔。
 * @returns {Promise<void>} 樣式載入完成（或載入失敗）後 resolve，不會讓編輯器建立失敗
 */
const loadEditorStylesheetAsync = () => {
  if (editorStylesheetPromise) {
    return editorStylesheetPromise;
  }

  const contentLink = document.querySelector('link[rel="stylesheet"][href*="ckeditor5-content.css"]');
  const href = contentLink
    ? contentLink.href.replace('ckeditor5-content.css', EDITOR_STYLESHEET)
    : `/lib/ckeditor5/dist/browser/${EDITOR_STYLESHEET}`;

  editorStylesheetPromise = new Promise((resolve) => {
    const link = document.createElement('link');
    link.rel = 'stylesheet';
    link.href = href;
    link.addEventListener('load', () => resolve(), { once: true });
    link.addEventListener('error', () => {
      console.error(`CKEditor 編輯器樣式載入失敗：${href}`);
      resolve();
    }, { once: true });

    if (contentLink) {
      contentLink.after(link);
    } else {
      document.head.append(link);
    }
  });

  return editorStylesheetPromise;
};

/**
 * 以 Involver 的共用設定建立 ClassicEditor。
 * @param {HTMLElement} element - 要轉換成編輯器的 textarea 或元素
 * @param {Object} [options] - 額外選項
 * @param {number} [options.maxLength] - 字元數上限；超過時會呼叫 onLimitExceeded
 * @param {(characters: number) => void} [options.onLimitExceeded] - 字元數超過上限時的回呼
 * @param {HTMLElement|null} [options.wordCountContainer] - 要放置字數統計的容器
 * @returns {Promise<ClassicEditor>} 建立完成的編輯器實體
 */
export async function createClassicEditorAsync(element, { maxLength, onLimitExceeded, wordCountContainer } = {}) {
  // 先等編輯器樣式載入，避免工具列在沒有樣式的狀態下閃一下
  await loadEditorStylesheetAsync();

  // 窄畫面的工具列收合按鈕時，瀏覽器會在建立過程中自己把頁面往上捲約 1,000 px，所以先記下位置，建立後捲回去。
  // 要在樣式載入後才記，使用者在等待期間自己捲動才不會被拉回來
  const scrollTopBeforeCreate = window.scrollY;

  const editor = await ClassicEditor.create(element, {
    licenseKey: 'GPL',
    language: 'zh',
    translations: [zhTranslations],
    plugins: PLUGINS,
    toolbar: {
      items: TOOLBAR_ITEMS,
      shouldNotGroupWhenFull: false
    },
    ui: {
      viewportOffset: {
        top: getStickyHeaderHeight()
      }
    },
    style: {
      definitions: STYLE_DEFINITIONS
    },
    htmlSupport: {
      allow: HTML_SUPPORT_ALLOW
    },
    link: {
      addTargetToExternalLinks: true
    },
    image: {
      toolbar: [
        'imageTextAlternative',
        'imageStyle:inline',
        'imageStyle:block',
        'imageStyle:side'
      ]
    },
    table: {
      contentToolbar: [
        'tableColumn',
        'tableRow',
        'mergeTableCells'
      ]
    },
    mediaEmbed: {
      previewsInData: true,
      // 伺服器消毒後只保留 YouTube 的 iframe（CustomHtmlSanitizer）。其他平台在編輯器看得到預覽，發布後卻會消失，所以不支援
      removeProviders: ['dailymotion', 'spotify', 'vimeo', 'instagram', 'twitter', 'googleMaps', 'flickr', 'facebook']
    },
    wordCount: {
      displayWords: false,
      onUpdate: stats => {
        if (maxLength && stats.characters > maxLength && onLimitExceeded) {
          onLimitExceeded(stats.characters);
        }
      }
    }
  });

  if (window.scrollY !== scrollTopBeforeCreate) {
    // <html> 預設是平滑捲動，指定 instant 才不會看到畫面來回移動
    window.scrollTo({ top: scrollTopBeforeCreate, behavior: 'instant' });
  }

  // 之後所有的 getData()（同步到表單、送出前的檢查）都不含清單項目的識別屬性
  editor.data.on('get', (evt) => {
    evt.return = removeListItemIds(evt.return);
  }, { priority: 'low' });

  if (wordCountContainer) {
    wordCountContainer.appendChild(editor.plugins.get('WordCount').wordCountContainer);
  }

  return editor;
}
