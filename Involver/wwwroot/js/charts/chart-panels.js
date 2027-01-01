/** 圖表離畫面多遠就先開始載入 */
const PRELOAD_MARGIN = '200px';

/**
 * 數字加上千分位
 * @param {number} value - 數值
 * @returns {string} 格式化後的字串
 */
const formatNumber = (value) => Number(value ?? 0).toLocaleString('zh-TW', { maximumFractionDigits: 2 });

/**
 * 依 ChartPanel View Component 輸出的設定建立 Chart.js 設定
 * @param {object} panel - data-chart-config 的內容
 * @returns {object} Chart.js 設定
 */
const buildConfig = (panel) => {
  const isCircular = panel.type === 'doughnut' || panel.type === 'pie';
  const datasets = panel.datasets.map((dataset) => ({
    label: dataset.label,
    data: dataset.data,
    type: dataset.type ?? undefined,
    colorIndex: dataset.colorIndex,
    perPoint: isCircular,
    fill: dataset.fill ?? false,
    tension: 0.25,
    pointRadius: panel.labels.length > 45 ? 0 : 2,
    yAxisID: isCircular ? undefined : (dataset.yAxisId ?? 'y'),
  }));

  const options = {
    responsive: true,
    maintainAspectRatio: false,
    interaction: { mode: isCircular ? 'nearest' : 'index', intersect: isCircular },
    plugins: {
      legend: { display: isCircular || datasets.length > 1, position: 'bottom' },
      tooltip: {
        callbacks: {
          label: (context) => {
            const value = context.parsed?.y ?? context.parsed?.x ?? context.parsed;
            const label = context.dataset.label || context.label;
            return `${label}: ${formatNumber(isCircular ? context.parsed : value)}`;
          },
        },
      },
    },
  };

  if (!isCircular) {
    options.indexAxis = panel.horizontal ? 'y' : 'x';
    const valueAxis = panel.horizontal ? 'x' : 'y';
    const categoryAxis = panel.horizontal ? 'y' : 'x';
    options.scales = {
      [categoryAxis]: { stacked: panel.stacked ?? false, ticks: { autoSkip: true, maxRotation: 0 } },
      [valueAxis]: {
        beginAtZero: true,
        stacked: panel.stacked ?? false,
        ticks: { precision: 0, callback: (value) => formatNumber(value) },
        title: panel.yTitle ? { display: true, text: panel.yTitle } : undefined,
      },
    };

    if (datasets.some((dataset) => dataset.yAxisID === 'y1')) {
      options.scales.y1 = {
        beginAtZero: true,
        position: 'right',
        grid: { drawOnChartArea: false },
        ticks: { precision: 0, callback: (value) => formatNumber(value) },
        title: panel.y1Title ? { display: true, text: panel.y1Title } : undefined,
      };
    }
  }

  return { type: panel.type, data: { labels: panel.labels, datasets }, options };
};

/**
 * 在圖表的位置顯示文字（載入中、失敗）
 * @param {HTMLCanvasElement} canvas - 畫布
 * @param {string} text - 要顯示的文字
 * @returns {HTMLElement} 顯示文字的元素
 */
const showMessage = (canvas, text) => {
  const message = document.createElement('p');
  message.className = 'position-absolute top-50 start-50 translate-middle mb-0 text-body-secondary';
  message.textContent = text;
  canvas.after(message);
  return message;
};

/**
 * 載入 Chart.js 並畫出一個 ChartPanel；載入期間與失敗時在圖表的位置顯示文字
 * @param {HTMLCanvasElement} canvas - 帶有 data-chart-config 的畫布
 * @returns {Promise<void>}
 */
const renderPanelAsync = async (canvas) => {
  const message = showMessage(canvas, '圖表載入中…');
  try {
    const { createChart } = await import('/js/charts/chart-theme.js');
    createChart(canvas, buildConfig(JSON.parse(canvas.dataset.chartConfig)));
    message.remove();
  } catch (error) {
    console.error('圖表無法顯示：', error);
    message.setAttribute('role', 'alert');
    message.textContent = '圖表載入失敗，請重新整理頁面再試一次。';
  }
};

// Chart.js 約 530 KB，圖表快捲到畫面上才載入
const observer = new IntersectionObserver((entries) => {
  entries.filter((entry) => entry.isIntersecting).forEach(({ target }) => {
    observer.unobserve(target);
    renderPanelAsync(target);
  });
}, { rootMargin: PRELOAD_MARGIN });

document.querySelectorAll('canvas[data-chart-config]').forEach((canvas) => observer.observe(canvas));
