/**
 * 文章與小說新增、編輯頁的系列與續作欄位（_SeriesFieldsPartial，Issue #241）
 * - 系列選「新增系列」時，顯示新系列名稱的欄位
 * - 選了前作而作品還沒有系列時，預設帶入前作的系列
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
  if (!seriesSelect || !newSeries || !prequelSelect) {
    return;
  }

  const toggleNewSeries = () => {
    const isNew = seriesSelect.value === NEW_SERIES_VALUE;
    newSeries.hidden = !isNew;
    if (isNew) {
      newSeries.querySelector('input')?.focus();
    }
  };

  seriesSelect.addEventListener('change', toggleNewSeries);

  prequelSelect.addEventListener('change', () => {
    const seriesId = prequelSelect.selectedOptions[0]?.dataset.seriesId;
    if (!seriesId || seriesSelect.value !== '') {
      return;
    }

    const hasOption = Array.from(seriesSelect.options).some((option) => option.value === seriesId);
    if (hasOption) {
      seriesSelect.value = seriesId;
      toggleNewSeries();
    }
  });
};

document.querySelectorAll('[data-series-fields]').forEach(initSeriesFields);
