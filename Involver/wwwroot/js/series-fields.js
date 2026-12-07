/**
 * 文章與小說新增、編輯頁的系列與續作欄位（_SeriesFieldsPartial，Issue #241）
 * - 系列選「新增系列」時，顯示新系列名稱的欄位
 * - 前作只列出和目前所選系列相同的作品；已經設定的前作一律保留，避免編輯其他欄位時切斷續作串
 */

const NEW_SERIES_VALUE = '-1';

/**
 * 初始化一組系列與續作欄位
 * @param {HTMLElement} root - data-series-fields 的元素
 * @returns {void}
 */
const initSeriesFields = (root) => {
  const seriesSelect = root.querySelector('[data-series-select]');
  const newSeries = root.querySelector('[data-new-series]');
  const prequelSelect = root.querySelector('[data-prequel-select]');
  const prequelEmpty = root.querySelector('[data-prequel-empty]');
  if (!seriesSelect || !newSeries || !prequelSelect) {
    return;
  }

  // 第一個選項是「不是續作」；其餘是所有可以當前作的作品（Safari 不支援隱藏 option，所以用移除、加回的方式篩選）
  const [noneOption, ...allPrequels] = Array.from(prequelSelect.options);
  const savedPrequelId = prequelSelect.dataset.currentPrequel ?? '';

  const toggleNewSeries = () => {
    const isNew = seriesSelect.value === NEW_SERIES_VALUE;
    newSeries.hidden = !isNew;
    if (isNew) {
      newSeries.querySelector('input')?.focus();
    }
  };

  const filterPrequels = () => {
    const seriesId = seriesSelect.value;
    const hasSeries = seriesId !== '' && seriesId !== NEW_SERIES_VALUE;
    const selected = prequelSelect.value;
    const visible = allPrequels.filter((option) =>
      (hasSeries && option.dataset.seriesId === seriesId)
      || (savedPrequelId !== '' && option.value === savedPrequelId));
    prequelSelect.replaceChildren(noneOption, ...visible);
    prequelSelect.value = visible.some((option) => option.value === selected) ? selected : '';
    if (prequelEmpty) {
      prequelEmpty.hidden = visible.length > 0;
      prequelEmpty.textContent = hasSeries
        ? '這個系列裡還沒有可以接續的作品。'
        : '先選系列，這裡會列出同系列裡可以接續的作品。';
    }
  };

  seriesSelect.addEventListener('change', () => {
    toggleNewSeries();
    filterPrequels();
  });

  filterPrequels();
};

document.querySelectorAll('[data-series-fields]').forEach(initSeriesFields);
