/**
 * Bootstrap modal 的共用程式。
 *
 * Bootstrap 一次只支援一個 modal：上一個還沒關完就打開下一個，背景遮罩與捲動鎖定會亂掉。
 * 要從一個 modal 接到另一個時，先用 hideModalAsync 等上一個關完。
 */

/**
 * 關閉 modal，等到完全關閉才繼續
 * @param {HTMLElement} modalEl - modal 元素；沒有打開時馬上繼續
 * @returns {Promise<void>} 關閉動畫結束後完成
 */
export const hideModalAsync = (modalEl) => new Promise((resolve) => {
  const modal = bootstrap.Modal.getInstance(modalEl);
  if (!modal || modalEl.style.display !== 'block') {
    resolve();
    return;
  }

  modalEl.addEventListener('hidden.bs.modal', () => resolve(), { once: true });
  // 已經在關閉的途中，等它關完就好
  if (!modalEl.classList.contains('show')) return;

  let isHiding = false;
  const onHide = () => {
    isHiding = true;
  };
  modalEl.addEventListener('hide.bs.modal', onHide, { once: true });
  modal.hide();
  if (!isHiding) {
    // 還在淡入時 hide() 不會有作用，等打開完再關
    modalEl.removeEventListener('hide.bs.modal', onHide);
    modalEl.addEventListener('shown.bs.modal', () => modal.hide(), { once: true });
  }
});
