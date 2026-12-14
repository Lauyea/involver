/**
 * 製作小說封面（Functions/CreateCover）：在使用者的瀏覽器用 Canvas 把系列名、主標題、副標題畫在背景圖上，輸出 PNG。
 * 背景圖不上傳，伺服器不參與運算。版面沿用原本伺服器端 CoverMaker（SkiaSharp）的位置與比例。
 */

/** 輸出圖片最多的像素數：iOS Safari 的 Canvas 上限（約 16.7M 像素），超過時整張畫不出來 */
const MAX_PIXELS = 16777216;

/** 輸出圖片單邊最長的像素數 */
const MAX_SIDE = 16384;

/** 封面用的字型；Noto Sans TC 由 _Layout 從 Google Fonts 載入，依用到的字分批下載 */
const FONT_FAMILY = '"Noto Sans TC", "Microsoft JhengHei", "PingFang TC", sans-serif';

/** 字型粗細 */
const FONT_WEIGHT = 700;

/** 系列名稱左邊方塊的邊長（像素）與顏色；是封面圖片的設計，不隨網站主題改變 */
const SQUARE_SIZE = 45;
const SQUARE_COLOR = '#00a0e9';

/** 系列名稱與主標題的字級（像素） */
const BRAND_FONT_SIZE = 40;
const TITLE_FONT_SIZE = 60;

/** 系列名稱、主標題的文字顏色，副標題的文字與陰影顏色 */
const DARK_TEXT_COLOR = '#000000';
const LIGHT_TEXT_COLOR = '#ffffff';
const SHADOW_COLOR = 'rgba(0, 0, 0, 0.6)';

/** 副標題陰影的位移（像素） */
const SHADOW_OFFSET = 5;

/** 副標題旋轉的角度（逆時針 5 度） */
const SUBTITLE_ROTATION = -5 * Math.PI / 180;

/** 瀏覽器不提供字型的 ascent／descent 時使用的比例（Noto Sans TC 的值） */
const FALLBACK_ASCENT = 1.16;
const FALLBACK_DESCENT = 0.288;

/** 支援的背景圖格式 */
const ACCEPTED_TYPES = ['image/png', 'image/jpeg'];

/** 等 Google Fonts 樣式表套用最多幾毫秒 */
const FONT_STYLESHEET_TIMEOUT = 3000;

/**
 * 畫布輸出 PNG 失敗（通常是裝置記憶體不夠），和讀不到圖片分開提示
 */
class CoverOutputError extends Error {}

/**
 * 計算輸出的尺寸：超過像素上限時等比例縮小
 * @param {number} width - 背景圖的寬度
 * @param {number} height - 背景圖的高度
 * @returns {{width: number, height: number}} 輸出的寬高
 */
function fitOutputSize(width, height) {
  const scale = Math.min(1, Math.sqrt(MAX_PIXELS / (width * height)), MAX_SIDE / width, MAX_SIDE / height);
  return {
    height: Math.max(1, Math.floor(height * scale)),
    width: Math.max(1, Math.floor(width * scale))
  };
}

/**
 * 把副標題拆成多行：支援真的換行，也支援輸入的「\n」兩個字元
 * @param {string} text - 副標題
 * @returns {string[]} 每一行的文字
 */
function splitLines(text) {
  return (text ?? '').replace(/\\n/g, '\n').split(/\r?\n/);
}

/**
 * 組成 Canvas 用的 font 字串
 * @param {number} size - 字級（像素）
 * @returns {string} CSS font 值
 */
function fontOf(size) {
  return `${FONT_WEIGHT} ${size}px ${FONT_FAMILY}`;
}

/**
 * 等待 _Layout 的 Google Fonts 樣式表套用。它用 preload 加 onload 非同步載入，
 * 剛打開頁面就產生封面時，@font-face 可能還沒註冊；最多等 FONT_STYLESHEET_TIMEOUT 毫秒
 * @returns {Promise<void>}
 */
async function waitForFontStylesheetAsync() {
  const link = document.querySelector('link[href*="fonts.googleapis.com/css2"]');
  const deadline = Date.now() + FONT_STYLESHEET_TIMEOUT;
  // preload 載完後 onload 才把 rel 改成 stylesheet，要等到 link.sheet 出現才算套用
  while (link && !link.sheet && Date.now() < deadline) {
    await new Promise((resolve) => {
      link.addEventListener('load', resolve, { once: true });
      link.addEventListener('error', resolve, { once: true });
      setTimeout(resolve, 200);
    });
  }
}

/**
 * 等待封面要用到的字載入；只下載這些字所在的字型分段
 * @param {string} text - 封面上所有的文字
 * @returns {Promise<boolean>} Noto Sans TC 有載入時為 true；false 代表 Canvas 會用後面的系統字型
 */
async function loadFontAsync(text) {
  try {
    await waitForFontStylesheetAsync();
    const faces = await document.fonts.load(fontOf(TITLE_FONT_SIZE), text || ' ');
    return faces.length > 0;
  } catch {
    return false;
  }
}

/**
 * 讀取使用者選的圖片（依 EXIF 的方向轉正）
 * @param {File} file - 背景圖
 * @returns {Promise<HTMLImageElement>} 已解碼的圖片
 */
async function loadImageAsync(file) {
  const url = URL.createObjectURL(file);
  try {
    // 用 load／error 事件而不是 image.decode()：decode() 在部分 Chromium 環境會一直等不到結果
    const image = new Image();
    await new Promise((resolve, reject) => {
      image.addEventListener('load', resolve, { once: true });
      image.addEventListener('error', reject, { once: true });
      image.src = url;
    });
    return image;
  } finally {
    URL.revokeObjectURL(url);
  }
}

/**
 * 計算副標題第一行 baseline 相對於中心點的位置：多行時置中，但不超出圖片的上下邊界
 * @param {Object} layout - 版面數值
 * @param {number} layout.lineCount - 行數
 * @param {number} layout.lineSpacing - 行距
 * @param {number} layout.ascent - 字型的 ascent
 * @param {number} layout.descent - 字型的 descent
 * @param {number} layout.centerY - 中心點的 y
 * @param {number} layout.height - 圖片的高度
 * @param {number} layout.topPadding - 上方保留的距離
 * @returns {number} 第一行 baseline 的相對位置
 */
function firstBaselineOf({ lineCount, lineSpacing, ascent, descent, centerY, height, topPadding }) {
  const span = (lineCount - 1) * lineSpacing;
  const bottomPadding = Math.max(40, height * 0.05);
  const max = (height - centerY) - bottomPadding - descent - span;
  const min = -centerY + topPadding + ascent;
  return Math.max(min, Math.min(-span / 2, max));
}

/**
 * 在 Canvas 上畫出封面
 * @param {CanvasRenderingContext2D} context - 畫布
 * @param {HTMLImageElement} image - 背景圖
 * @param {{width: number, height: number}} size - 輸出的寬高
 * @param {{brand: string, title: string, subtitle: string}} texts - 封面的文字
 */
function drawCover(context, image, size, texts) {
  const { width, height } = size;
  const topPadding = height * 0.05;
  const leftPadding = width * 0.05;

  context.drawImage(image, 0, 0, width, height);
  context.textBaseline = 'alphabetic';

  context.fillStyle = SQUARE_COLOR;
  context.fillRect(leftPadding, topPadding, SQUARE_SIZE, SQUARE_SIZE);

  context.fillStyle = DARK_TEXT_COLOR;
  context.textAlign = 'left';
  context.font = fontOf(BRAND_FONT_SIZE);
  context.fillText(texts.brand, leftPadding + SQUARE_SIZE + 10, topPadding + BRAND_FONT_SIZE);
  context.font = fontOf(TITLE_FONT_SIZE);
  context.fillText(texts.title, leftPadding, topPadding + SQUARE_SIZE + TITLE_FONT_SIZE);

  const fontSize = width / 10;
  context.font = fontOf(fontSize);
  context.textAlign = 'center';
  const metrics = context.measureText(texts.subtitle);
  const ascent = metrics.fontBoundingBoxAscent ?? fontSize * FALLBACK_ASCENT;
  const descent = metrics.fontBoundingBoxDescent ?? fontSize * FALLBACK_DESCENT;
  const lineSpacing = (ascent + descent) * 1.2;
  const lines = splitLines(texts.subtitle);
  const centerY = height * 0.9;
  const firstBaseline = firstBaselineOf({
    ascent,
    centerY,
    descent,
    height,
    lineCount: lines.length,
    lineSpacing,
    topPadding
  });

  context.save();
  context.translate(width / 2, centerY);
  context.rotate(SUBTITLE_ROTATION);
  lines.forEach((line, index) => {
    const y = firstBaseline + (index * lineSpacing);
    context.fillStyle = SHADOW_COLOR;
    context.fillText(line, SHADOW_OFFSET, y + SHADOW_OFFSET);
    context.fillStyle = LIGHT_TEXT_COLOR;
    context.fillText(line, 0, y);
  });
  context.restore();
}

/**
 * 把畫布輸出成 PNG；畫布太大、記憶體不夠時瀏覽器回傳 null
 * @param {HTMLCanvasElement} canvas - 畫布
 * @returns {Promise<Blob>} PNG 檔
 */
function toPngAsync(canvas) {
  return new Promise((resolve, reject) => {
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new CoverOutputError())), 'image/png');
  });
}

/**
 * 產生下載的檔名，例如 cover_20261214153000.png
 * @returns {string} 檔名
 */
function fileNameOf() {
  const now = new Date();
  const pad = (value) => String(value).padStart(2, '0');
  const stamp = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
  return `cover_${stamp}.png`;
}

/**
 * 依表單內容產生封面
 * @param {File} file - 背景圖
 * @param {{brand: string, title: string, subtitle: string}} texts - 封面的文字
 * @returns {Promise<{blob: Blob, width: number, height: number, scaled: boolean, fontLoaded: boolean}>} PNG、輸出尺寸與字型是否載入
 */
async function createCoverAsync(file, texts) {
  const [image, fontLoaded] = await Promise.all([
    loadImageAsync(file),
    loadFontAsync(`${texts.brand}${texts.title}${texts.subtitle}`)
  ]);
  const size = fitOutputSize(image.naturalWidth, image.naturalHeight);
  const canvas = document.createElement('canvas');
  canvas.width = size.width;
  canvas.height = size.height;
  const context = canvas.getContext('2d');
  if (!context) {
    throw new CoverOutputError();
  }

  drawCover(context, image, size, texts);
  const blob = await toPngAsync(canvas);
  return { ...size, blob, fontLoaded, scaled: size.width !== image.naturalWidth };
}

/**
 * 產生後的說明：輸出尺寸、是否縮小、字型是否改用系統字型
 * @param {{width: number, height: number, scaled: boolean, fontLoaded: boolean}} cover - 產生的結果
 * @returns {string} 說明文字
 */
function noteOf(cover) {
  const size = cover.scaled
    ? `背景圖太大，已等比例縮小成 ${cover.width} × ${cover.height} 像素。`
    : `尺寸 ${cover.width} × ${cover.height} 像素。`;
  const font = cover.fontLoaded ? '' : '封面字型沒有載入，這次改用系統字型；可以重新整理頁面後再產生一次。';
  return `${size}${font}`;
}

/**
 * 綁定表單：送出時在瀏覽器產生封面，顯示預覽與下載按鈕
 * @param {HTMLFormElement} form - 封面表單
 */
function initCoverForm(form) {
  const button = form.querySelector('.js-cover-submit');
  const spinner = form.querySelector('.js-cover-spinner');
  const error = document.querySelector('.js-cover-error');
  const result = document.querySelector('.js-cover-result');
  const preview = document.querySelector('.js-cover-preview');
  const download = document.querySelector('.js-cover-download');
  const note = document.querySelector('.js-cover-note');
  const status = document.querySelector('.js-cover-status');
  let previousUrl = '';

  const showError = (message) => {
    error.textContent = message;
    error.hidden = false;
  };

  form.addEventListener('submit', async (event) => {
    event.preventDefault();
    error.hidden = true;
    // 舊的封面先藏起來，避免這次失敗時還能下載上一張
    result.hidden = true;
    status.textContent = '';
    if (!form.reportValidity()) {
      return;
    }

    // 有些 Android 檔案選擇器不提供 MIME 類型，這時交給解碼判斷
    const file = form.elements.upload.files[0];
    if (file.type && !ACCEPTED_TYPES.includes(file.type)) {
      showError('背景圖片只支援 PNG 或 JPEG。');
      return;
    }

    button.disabled = true;
    spinner.hidden = false;
    status.textContent = '正在產生封面…';
    try {
      const cover = await createCoverAsync(file, {
        brand: form.elements.brandText.value.trim(),
        subtitle: form.elements.subTitle.value,
        title: form.elements.title.value.trim()
      });
      if (previousUrl) {
        URL.revokeObjectURL(previousUrl);
      }
      previousUrl = URL.createObjectURL(cover.blob);
      preview.src = previousUrl;
      download.href = previousUrl;
      download.download = fileNameOf();
      note.textContent = noteOf(cover);
      status.textContent = `封面已產生。${note.textContent}`;
      result.hidden = false;
      download.focus();
    } catch (failure) {
      status.textContent = '';
      showError(failure instanceof CoverOutputError
        ? '這張圖片太大，裝置無法輸出封面。請換一張尺寸較小的圖片再試一次。'
        : '無法讀取這張圖片，請換一張 PNG 或 JPEG 圖片再試一次。');
    } finally {
      button.disabled = false;
      spinner.hidden = true;
    }
  });
}

const coverForm = document.querySelector('.js-cover-form');
if (coverForm) {
  initCoverForm(coverForm);
}
