/**
 * 作品成員頁（/Creator/NovelMembers，Issue #396）的複製邀請連結
 */

/**
 * 初始化複製按鈕
 * @param {HTMLElement} root - data-invite-link 的元素
 * @returns {void}
 */
const initInviteLink = (root) => {
  const input = root.querySelector('[data-invite-url]');
  const status = document.querySelector('[data-invite-status]');

  root.querySelector('[data-invite-copy]').addEventListener('click', async () => {
    try {
      await navigator.clipboard.writeText(input.value);
      status.textContent = '已複製邀請連結。';
    } catch {
      // 瀏覽器不允許自動複製時，選取文字讓使用者自己複製
      input.select();
      status.textContent = '沒有複製成功，請手動複製選取的連結。';
    }
  });
};

document.querySelectorAll('[data-invite-link]').forEach(initInviteLink);
