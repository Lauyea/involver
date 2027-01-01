/** 彈窗元素 ID */
const MODAL_ID = 'viewRecordModal';

/**
 * 取得作品或文章過去 30 天的觀看紀錄
 * @param {string} type - novel 或 article
 * @param {string} id - 作品或文章 ID
 * @returns {Promise<{ title: string, labels: string[], daily: number[], cumulative: number[] }>} 觀看紀錄
 */
const getViewRecordAsync = async (type, id) => {
  const params = new URLSearchParams({ type, id });
  const response = await fetch(`/api/Views/Daily?${params}`);
  if (!response.ok) {
    throw new Error(`觀看紀錄載入失敗：${response.status}`);
  }

  return response.json();
};

/**
 * 建立彈窗的 HTML 結構，一開始顯示載入中；作品標題等資料回來後再以 textContent 填入，避免 XSS
 * @returns {HTMLElement} 彈窗元素
 */
const buildModal = () => {
  const wrapper = document.createElement('div');
  wrapper.innerHTML = `
    <div class="modal fade" id="${MODAL_ID}" tabindex="-1" aria-labelledby="${MODAL_ID}Label" aria-hidden="true">
      <div class="modal-dialog modal-lg modal-dialog-centered">
        <div class="modal-content">
          <div class="modal-header">
            <h5 class="modal-title" id="${MODAL_ID}Label">過去 30 日觀看紀錄</h5>
            <button type="button" class="btn btn-sm btn-outline-secondary ms-auto me-2 d-none" data-view-record-toggle>切換檢視</button>
            <button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="關閉"></button>
          </div>
          <div class="modal-body">
            <p class="text-center text-body-secondary py-3 mb-0" role="status" data-view-record-status>
              <span class="spinner-border spinner-border-sm me-2" aria-hidden="true"></span>正在載入觀看紀錄…
            </p>
            <div class="view-record__body d-none" data-view-record-combined>
              <canvas></canvas>
            </div>
            <div class="d-none" data-view-record-separate>
              <div class="view-record__body"><canvas></canvas></div>
              <hr />
              <div class="view-record__body"><canvas></canvas></div>
            </div>
          </div>
        </div>
      </div>
    </div>`;

  return wrapper.firstElementChild;
};

/**
 * 每日觀看數（長條）與累積觀看數（折線，右側座標軸）合併在一張圖
 * @param {object} record - 觀看紀錄
 * @returns {object} Chart.js 設定
 */
const buildCombinedConfig = (record) => ({
  type: 'bar',
  data: {
    labels: record.labels,
    datasets: [
      { type: 'bar', label: '每日觀看數', data: record.daily, colorIndex: 0, yAxisID: 'y' },
      { type: 'line', label: '累積觀看數', data: record.cumulative, colorIndex: 1, tension: 0.1, yAxisID: 'y1' },
    ],
  },
  options: {
    interaction: { mode: 'index', intersect: false },
    scales: {
      y: { beginAtZero: true, position: 'left', ticks: { precision: 0 }, title: { display: true, text: '每日觀看數' } },
      y1: { position: 'right', grid: { drawOnChartArea: false }, ticks: { precision: 0 }, title: { display: true, text: '累積觀看數' } },
    },
  },
});

/**
 * 單一數列的折線圖
 * @param {string[]} labels - 日期
 * @param {string} label - 數列名稱
 * @param {number[]} data - 數值
 * @param {number} colorIndex - 調色盤顏色
 * @param {boolean} beginAtZero - Y 軸是否從 0 開始
 * @returns {object} Chart.js 設定
 */
const buildLineConfig = (labels, label, data, colorIndex, beginAtZero) => ({
  type: 'line',
  data: { labels, datasets: [{ label, data, colorIndex, fill: true, tension: 0.1 }] },
  options: {
    plugins: { title: { display: true, text: label } },
    scales: { x: {}, y: { beginAtZero, ticks: { precision: 0 } } },
  },
});

/**
 * 在彈窗裡畫出觀看紀錄，並讓「切換檢視」按鈕可以用
 * @param {HTMLElement} modal - 已經顯示的彈窗（Chart.js 要量得到畫布的尺寸）
 * @param {object} record - 觀看紀錄
 * @param {{ createChart: Function, destroyChart: Function }} chartTheme - chart-theme.js 模組
 * @returns {Function} 銷毀目前圖表的函式
 */
const renderRecord = (modal, record, { createChart, destroyChart }) => {
  const combined = modal.querySelector('[data-view-record-combined]');
  const separate = modal.querySelector('[data-view-record-separate]');
  const toggle = modal.querySelector('[data-view-record-toggle]');
  let charts = [];
  let isCombined = true;

  const destroyCharts = () => {
    charts.forEach(destroyChart);
    charts = [];
  };

  const render = () => {
    destroyCharts();
    combined.classList.toggle('d-none', !isCombined);
    separate.classList.toggle('d-none', isCombined);

    if (isCombined) {
      charts = [createChart(combined.querySelector('canvas'), buildCombinedConfig(record))];
      return;
    }

    const [dailyCanvas, cumulativeCanvas] = separate.querySelectorAll('canvas');
    charts = [
      createChart(dailyCanvas, buildLineConfig(record.labels, '每日觀看數', record.daily, 0, true)),
      createChart(cumulativeCanvas, buildLineConfig(record.labels, '累積觀看數', record.cumulative, 1, false)),
    ];
  };

  toggle.addEventListener('click', () => {
    isCombined = !isCombined;
    render();
  });

  modal.querySelector('.modal-title').textContent = `${record.title} - 過去 30 日觀看紀錄`;
  toggle.classList.remove('d-none');
  render();
  modal.querySelector('[data-view-record-status]').remove();
  return destroyCharts;
};

/**
 * 開啟觀看紀錄彈窗。先打開並顯示載入中，再載入 Chart.js（約 530 KB）與觀看紀錄；
 * 關閉時銷毀圖表、移除彈窗，並把焦點還給按鈕
 * @param {HTMLElement} trigger - 按下的按鈕，data-type 是 novel 或 article，data-id 是作品或文章 ID
 * @returns {Promise<void>}
 */
const openViewRecordModalAsync = async (trigger) => {
  const modal = buildModal();
  document.body.appendChild(modal);

  let isClosed = false;
  let destroyCharts = () => {};
  const shown = new Promise((resolve) => {
    modal.addEventListener('shown.bs.modal', resolve, { once: true });
  });
  modal.addEventListener('hidden.bs.modal', () => {
    isClosed = true;
    destroyCharts();
    bootstrap.Modal.getInstance(modal)?.dispose();
    modal.remove();
    trigger.focus();
  }, { once: true });
  new bootstrap.Modal(modal).show();

  try {
    const [record, chartTheme] = await Promise.all([
      getViewRecordAsync(trigger.dataset.type, trigger.dataset.id),
      import('/js/charts/chart-theme.js'),
      shown,
    ]);
    if (!isClosed) {
      destroyCharts = renderRecord(modal, record, chartTheme);
    }
  } catch (error) {
    console.error(error);
    const status = modal.querySelector('[data-view-record-status]');
    if (status) {
      status.textContent = '觀看紀錄載入失敗，請稍後再試。';
    }
  }
};

// 事件委派：列表以無限滾動載入的項目也能觸發
document.addEventListener('click', (event) => {
  const trigger = event.target.closest('.view-chart-trigger');
  // 淡入、淡出時背景還點得到，不要再開第二個
  if (!trigger || document.getElementById(MODAL_ID)) {
    return;
  }

  event.preventDefault();
  openViewRecordModalAsync(trigger);
});
