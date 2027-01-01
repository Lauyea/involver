/** 迷你趨勢圖顯示的天數 */
const SPARKLINE_DAYS = 7;

/** 趨勢圖離畫面多遠就先開始載入 */
const PRELOAD_MARGIN = '200px';

/**
 * 每種內容的畫布種類（data-sparkline）與批次查詢 API。
 * 同一個作品在手機與桌面版面各有一個畫布，所以用 data-id 而不是 id 對應作品
 */
const SOURCES = [
  { type: 'novel', endpoint: '/api/Views/GetBatchNovelViews' },
  { type: 'article', endpoint: '/api/Views/GetBatchArticleViews' },
];

/**
 * 取得最近幾天的日期字串（yyyy-MM-dd）
 * @returns {string[]} 由舊到新的日期
 */
const getRecentDates = () => {
  const dates = [];
  for (let i = SPARKLINE_DAYS - 1; i >= 0; i--) {
    const d = new Date();
    d.setDate(d.getDate() - i);
    dates.push(d.toISOString().split('T')[0]);
  }

  return dates;
};

/**
 * 批次取得多個作品或文章的每日觀看數
 * @param {string} endpoint - API 路徑
 * @param {string[]} ids - 作品或文章 ID
 * @returns {Promise<Object>} 以 ID 為 key 的觀看紀錄；失敗時為空物件
 */
const getBatchViewsAsync = async (endpoint, ids) => {
  const response = await fetch(endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(ids),
  });

  return response.ok ? response.json() : {};
};

/**
 * 在一個畫布上畫出最近 7 天的觀看趨勢
 * @param {Function} createChart - chart-theme.js 的 createChart
 * @param {HTMLCanvasElement} canvas - 畫布
 * @param {Array<{date: string, views: number}>} viewsData - 這部作品的每日觀看數
 */
const renderSparkline = (createChart, canvas, viewsData) => {
  const labels = getRecentDates();
  const data = labels.map((label) => viewsData.find((d) => d.date.startsWith(label))?.views ?? 0);

  createChart(canvas, {
    type: 'line',
    data: {
      labels,
      datasets: [{ data, colorIndex: 0, borderWidth: 2, pointRadius: 0, tension: 0.2 }],
    },
    options: {
      scales: { x: { display: false }, y: { display: false } },
      plugins: { legend: { display: false }, tooltip: { enabled: false } },
      maintainAspectRatio: false,
    },
  });
};

/**
 * 趨勢圖快捲到畫面上時，才載入 Chart.js 與觀看數並畫出來。
 * 手機的列表版面用 CSS 隱藏趨勢圖，這時不會載入；切換成卡片版面後才會
 * @param {{ type: string, endpoint: string }} source - 內容種類
 */
const observeSparklines = ({ type, endpoint }) => {
  const canvases = [...document.querySelectorAll(`canvas[data-sparkline="${type}"]`)];
  const ids = [...new Set(canvases.map((canvas) => canvas.dataset.id))];
  // 整頁的觀看數一次查完，之後的畫布共用
  let resources = null;

  const observer = new IntersectionObserver(async (entries) => {
    const visible = entries.filter((entry) => entry.isIntersecting).map((entry) => entry.target);
    if (visible.length === 0) {
      return;
    }

    visible.forEach((canvas) => observer.unobserve(canvas));
    resources ??= Promise.all([import('/js/charts/chart-theme.js'), getBatchViewsAsync(endpoint, ids)]);
    try {
      const [{ createChart }, batchData] = await resources;
      visible.forEach((canvas) => renderSparkline(createChart, canvas, batchData[canvas.dataset.id] ?? []));
    } catch (error) {
      console.error('觀看趨勢載入失敗：', error);
    }
  }, { rootMargin: PRELOAD_MARGIN });

  canvases.forEach((canvas) => observer.observe(canvas));
};

SOURCES.forEach(observeSparklines);
