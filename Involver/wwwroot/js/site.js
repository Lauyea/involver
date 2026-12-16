// Please see documentation at https://docs.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your Javascript code.

const ACHIEVEMENT_TIERS = ['bronze', 'silver', 'gold', 'platinum'];
const ACHIEVEMENT_ICON_PATTERN = /^fa-[a-z0-9-]+$/;
// 一次解鎖這麼多個以上時，改用彙總對話框，不疊一整排 toast
const ACHIEVEMENT_DIALOG_THRESHOLD = 4;
const ACHIEVEMENT_DIALOG_BADGE_LIMIT = 6;
const ACHIEVEMENTS_URL = '/Identity/Profile/Achievements';

// 對話框開著時先不顯示 toast（背景的 toast 會被對話框遮住、也不會被讀出），關閉後再補上
let isAchievementDialogOpen = false;
const queuedToasts = [];

/**
 * 建立依等級著色的成就圖示
 * @param {string} tier - 等級（bronze、silver、gold、platinum）
 * @param {string} icon - Font Awesome 圖示名稱，例如 fa-feather
 * @param {string} [sizeClass] - 尺寸修飾類別，例如 achievement-icon--small
 * @returns {HTMLSpanElement} 圖示元素
 */
function createAchievementIcon(tier, icon, sizeClass = '') {
    const badge = document.createElement('span');
    const tierClass = ACHIEVEMENT_TIERS.includes(tier) ? tier : 'gold';
    badge.className = `achievement-icon ${sizeClass} ${tierClass}`;

    const glyph = document.createElement('i');
    glyph.className = `fa-solid ${ACHIEVEMENT_ICON_PATTERN.test(icon ?? '') ? icon : 'fa-trophy'}`;
    glyph.setAttribute('aria-hidden', 'true');
    badge.append(glyph);
    return badge;
}

/**
 * 顯示成就的彙總對話框（一次解鎖多個成就、成就大放送）
 * @param {Object} summary - 對話框內容
 * @param {string} summary.title - 標題
 * @param {string} [summary.text] - 補充說明
 * @param {number} summary.count - 解鎖的成就數
 * @param {number} summary.total - 獲得的虛擬 In 幣
 * @param {Array<{title: string, tier: string, icon: string}>} summary.badges - 要顯示的成就（等級高的在前）
 */
function showAchievementDialog(summary) {
    if (typeof bootstrap === 'undefined' || typeof bootstrap.Modal === 'undefined') {
        console.error('Bootstrap JS (bootstrap.Modal) is not loaded. Cannot show achievement dialog.');
        return;
    }

    let dialog = document.getElementById('achievement-dialog');
    if (!dialog) {
        document.body.insertAdjacentHTML('beforeend', `
            <div class="modal fade" id="achievement-dialog" tabindex="-1" aria-labelledby="achievement-dialog-title" aria-hidden="true">
                <div class="modal-dialog modal-dialog-centered">
                    <div class="modal-content">
                        <div class="modal-header">
                            <h1 class="modal-title fs-5" id="achievement-dialog-title"></h1>
                            <button type="button" class="btn-close" data-bs-dismiss="modal" aria-label="關閉"></button>
                        </div>
                        <div class="modal-body text-center">
                            <p class="achievement-dialog__count"></p>
                            <p class="achievement-dialog__text"></p>
                            <ul class="achievement-dialog__badges"></ul>
                        </div>
                        <div class="modal-footer">
                            <button type="button" class="btn btn-secondary" data-bs-dismiss="modal">稍後再看</button>
                            <a class="btn btn-primary" href="${ACHIEVEMENTS_URL}" data-achievement-dialog-primary>查看成就</a>
                        </div>
                    </div>
                </div>
            </div>
        `);
        dialog = document.getElementById('achievement-dialog');
        dialog.addEventListener('shown.bs.modal', () => {
            dialog.querySelector('[data-achievement-dialog-primary]').focus();
        });
        dialog.addEventListener('hidden.bs.modal', () => {
            isAchievementDialogOpen = false;
            if (queuedToasts.length > 0) {
                showGlobalToasts(queuedToasts.splice(0));
            }
        });
    }

    dialog.querySelector('#achievement-dialog-title').textContent = summary.title;
    dialog.querySelector('.achievement-dialog__count').textContent = `解鎖 ${summary.count} 個成就`;
    const total = Number(summary.total) || 0;
    const text = [summary.text, total > 0 ? `共獲得 ${total} 虛擬 In 幣` : ''].filter(Boolean).join('，');
    dialog.querySelector('.achievement-dialog__text').textContent = text;

    const list = dialog.querySelector('.achievement-dialog__badges');
    list.replaceChildren();
    const badges = summary.badges ?? [];
    badges.slice(0, ACHIEVEMENT_DIALOG_BADGE_LIMIT).forEach(item => {
        const li = document.createElement('li');
        const badge = createAchievementIcon(item.tier, item.icon, 'achievement-icon--large');
        badge.setAttribute('role', 'img');
        badge.setAttribute('aria-label', item.title ?? '');
        badge.title = item.title ?? '';
        li.append(badge);
        list.append(li);
    });
    if (badges.length > ACHIEVEMENT_DIALOG_BADGE_LIMIT) {
        const more = document.createElement('li');
        more.className = 'achievement-dialog__more';
        more.textContent = `+${badges.length - ACHIEVEMENT_DIALOG_BADGE_LIMIT}`;
        list.append(more);
    }

    isAchievementDialogOpen = true;
    bootstrap.Modal.getOrCreateInstance(dialog).show();
}

/**
 * 顯示成就解鎖通知；一次解鎖 4 個以上時改顯示彙總對話框
 * @param {Array<Object>} toasts - 一個包含 toast 物件的陣列
 * @param {string} toast.header - 成就名稱
 * @param {string} toast.body - 成就說明
 * @param {number} toast.award - 發放的虛擬 In 幣
 * @param {string} [toast.tier] - 等級（bronze、silver、gold、platinum），決定圖示顏色
 * @param {string} [toast.icon] - Font Awesome 圖示名稱
 */
function showGlobalToasts(toasts) {
    if (!Array.isArray(toasts) || toasts.length === 0) {
        return;
    }

    if (isAchievementDialogOpen) {
        queuedToasts.push(...toasts);
        return;
    }

    // 其他對話框開著時不疊第二個 modal（Bootstrap 不支援），改用 toast
    const hasOtherModal = document.querySelector('.modal.show:not(#achievement-dialog)') !== null;
    if (toasts.length >= ACHIEVEMENT_DIALOG_THRESHOLD && !hasOtherModal) {
        showAchievementDialog({
            title: '一次解鎖了好幾個成就',
            count: toasts.length,
            total: toasts.reduce((sum, toast) => sum + (Number(toast.award) || 0), 0),
            badges: toasts.map(toast => ({ title: toast.header, tier: toast.tier, icon: toast.icon })),
        });
        return;
    }

    const toastContainer = document.getElementById('toast-container');
    if (!toastContainer) {
        console.error('Toast container not found');
        return;
    }

    // 檢查 Bootstrap JS 是否已載入
    if (typeof bootstrap === 'undefined' || typeof bootstrap.Toast === 'undefined') {
        console.error('Bootstrap JS (bootstrap.Toast) is not loaded. Cannot show toast.');
        return;
    }

    toasts.forEach(toast => {
        const toastElement = document.createElement('div');
        toastElement.className = 'toast mb-3';
        toastElement.setAttribute('role', 'alert');
        toastElement.setAttribute('aria-live', 'assertive');
        toastElement.setAttribute('aria-atomic', 'true');
        toastElement.dataset.bsAutohide = 'false';
        toastElement.innerHTML = `
            <div class="toast-header gap-2">
                <strong class="me-auto"></strong>
                <button type="button" class="btn-close" data-bs-dismiss="toast" aria-label="關閉"></button>
            </div>
            <div class="toast-body">
                <p class="mb-0 achievement-toast__body"></p>
            </div>
        `;

        // 標題與內容來自資料庫，用 textContent 放入，不當成 HTML
        const header = toastElement.querySelector('.toast-header');
        header.prepend(createAchievementIcon(toast.tier, toast.icon, 'achievement-icon--small'));
        header.querySelector('strong').textContent = toast.header ?? '';
        toastElement.querySelector('.achievement-toast__body').textContent = toast.body ?? '';

        const award = Number(toast.award) || 0;
        if (award > 0) {
            const awardLine = document.createElement('p');
            awardLine.className = 'achievement-toast__award';
            awardLine.textContent = `獲得 ${award} 虛擬 In 幣`;
            toastElement.querySelector('.toast-body').append(awardLine);
        }

        toastContainer.append(toastElement);

        // Bootstrap 會從 data-bs-autohide="false" 讀取設定，不會自動消失
        const bsToast = new bootstrap.Toast(toastElement);
        bsToast.show();

        // Toast 隱藏後從 DOM 中移除
        toastElement.addEventListener('hidden.bs.toast', () => toastElement.remove());
    });
}

/**
 * 顯示完成任務的通知，附上「查看任務」連到成就頁的任務區塊（Issue #300）
 * @param {string} message - 任務訊息，例如「每週任務：投一次票 已完成，獲得 5 虛擬 In 幣。」
 * @param {string} [url] - 任務清單的網址；沒有時只顯示文字
 */
function showMissionToast(message, url) {
    const toastContainer = document.getElementById('toast-container');
    if (!message || !toastContainer || typeof bootstrap === 'undefined' || typeof bootstrap.Toast === 'undefined') {
        return;
    }

    const toastElement = document.createElement('div');
    toastElement.className = 'toast mb-3';
    toastElement.setAttribute('role', 'status');
    toastElement.setAttribute('aria-live', 'polite');
    toastElement.setAttribute('aria-atomic', 'true');
    toastElement.dataset.bsAutohide = 'false';
    toastElement.innerHTML = `
        <div class="toast-body d-flex align-items-start gap-2">
            <i class="fa-solid fa-list-check mt-1" aria-hidden="true"></i>
            <div class="me-auto">
                <p class="mb-0 mission-toast__message"></p>
            </div>
            <button type="button" class="btn-close" data-bs-dismiss="toast" aria-label="關閉"></button>
        </div>
    `;

    // 訊息與網址來自伺服器，用 textContent 與 href 放入，不當成 HTML
    const text = toastElement.querySelector('.mission-toast__message');
    text.textContent = message;
    if (url) {
        const link = document.createElement('a');
        link.href = url;
        link.textContent = '查看任務';
        text.append(' ', link);
    }

    toastContainer.append(toastElement);
    new bootstrap.Toast(toastElement).show();
    toastElement.addEventListener('hidden.bs.toast', () => toastElement.remove());
}

/**
 * 成就大放送：AchievementGiveaway 元件把彙總放在 data-giveaway，頁面載入後顯示一次
 */
const initAchievementGiveaway = () => {
    const source = document.getElementById('achievement-giveaway');
    if (!source) {
        return;
    }

    try {
        const giveaway = JSON.parse(source.dataset.giveaway);
        showAchievementDialog({
            title: '成就大放送',
            text: '成就系統改版了，依照你在 Involver 的紀錄重新頒發',
            count: giveaway.count,
            total: giveaway.total,
            badges: giveaway.badges,
        });
    } catch (error) {
        console.error('Failed to show achievement giveaway:', error);
    }
};

document.addEventListener('DOMContentLoaded', initAchievementGiveaway);

// Facebook SDK 只在有分享按鈕（.fb-share-button）的頁面由該頁自行載入，不在每一頁都下載

/**
 * 頁首的搜尋選單：Google 自訂搜尋的腳本約 200 KB，滑鼠移到搜尋按鈕、取得焦點或打開選單時才載入。
 * 腳本載入後會把選單裡的 .gcse-search 換成搜尋框，完成後把焦點移到輸入框
 */
const initSiteSearch = () => {
    const menu = document.querySelector('.site-search__menu[data-cse-src]');
    const toggle = menu?.parentElement.querySelector('[data-bs-toggle="dropdown"]');
    if (!menu || !toggle) {
        return;
    }

    let isLoaded = false;
    const loadSearch = () => {
        if (isLoaded) {
            return;
        }
        isLoaded = true;
        const hint = menu.querySelector('.site-search__loading');
        if (hint) {
            hint.textContent = '載入搜尋中…';
        }

        window.__gcse = {
            callback: () => {
                if (menu.classList.contains('show')) {
                    menu.querySelector('input.gsc-input')?.focus();
                }
            },
        };
        const script = document.createElement('script');
        script.async = true;
        script.src = menu.dataset.cseSrc;
        // 被廣告阻擋器擋下或網路失敗時告訴使用者，下次打開選單再試一次
        script.addEventListener('error', () => {
            script.remove();
            isLoaded = false;
            if (hint) {
                hint.textContent = '搜尋暫時無法使用，請稍後再試';
            }
            toggle.addEventListener('show.bs.dropdown', loadSearch, { once: true });
        });
        document.head.append(script);
    };

    toggle.addEventListener('pointerenter', loadSearch, { once: true });
    toggle.addEventListener('focus', loadSearch, { once: true });
    toggle.addEventListener('show.bs.dropdown', loadSearch, { once: true });
};

document.addEventListener('DOMContentLoaded', initSiteSearch);

/**
 * 文章目錄（_TableOfContentsSidebarPartial 的 #toc）：捲動時用 Bootstrap ScrollSpy 標出目前讀到的標題。
 * 等下一個畫面再量頂端導覽列的高度，讓 CSS、字體與版面先穩定
 */
const initTableOfContents = () => {
    if (!document.getElementById('toc')) {
        return;
    }

    requestAnimationFrame(() => {
        const topHead = document.querySelector('#TopHead');
        const headerHeight = topHead ? topHead.getBoundingClientRect().height + 16 : 0; // 和下方設定 --top-head-height 時一樣多留 16px

        new bootstrap.ScrollSpy(document.body, {
            offset: headerHeight,
            target: '#toc',
        });
    });
};

document.addEventListener('DOMContentLoaded', initTableOfContents);

/**
 * 判斷事件的目標是否在可編輯的區域內：輸入框、文字區、下拉選單，或 CKEditor 這類 contenteditable 的區域
 * @param {EventTarget|null} target - 事件的目標，selectstart 的目標可能是文字節點
 * @returns {boolean} 在可編輯區域內時為 true
 */
const isEditableTarget = (target) => {
    const element = target instanceof Element ? target : target?.parentElement;
    if (!element) {
        return false;
    }

    return Boolean(element.closest('input, textarea, select')) || element.isContentEditable;
};

/**
 * body 有 content-protected 的頁面（章節、文章、預覽）擋下正文的右鍵與選取，可編輯的區域照常使用
 * @param {Event} event - contextmenu 或 selectstart 事件
 */
const blockProtectedContentEvent = (event) => {
    if (!document.body.classList.contains('content-protected') || isEditableTarget(event.target)) {
        return;
    }

    event.preventDefault();
};

document.addEventListener('contextmenu', blockProtectedContentEvent);
document.addEventListener('selectstart', blockProtectedContentEvent);


/** 分享連結的來源參數值（?ref=share），和 ShareTrackingService.RefQueryValue 一致 */
const SHARE_REF = 'share';

/**
 * 從分享連結（?ref=share）進來時，記錄這位讀者（Issue #298），再把 ref 從網址列拿掉，
 * 讀者重新整理或再轉貼時不會重複帶著它。內容取自頁面上分享按鈕的 data-type／data-id；
 * 由 JS 送出，所以不執行 JS 的爬蟲與社群預覽卡不會算進來
 */
async function createShareVisitAsync() {
    const url = new URL(window.location.href);
    if (url.searchParams.get('ref') !== SHARE_REF) {
        return;
    }

    url.searchParams.delete('ref');
    window.history.replaceState(window.history.state, '', url.href);

    const shareButton = document.querySelector('.btn-copy-link[data-type][data-id]');
    const tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
    if (!shareButton || !tokenEl) {
        return;
    }

    const votingMatch = /^#voting-(\d+)$/.exec(url.hash);
    try {
        await fetch('/api/shares/visits', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': tokenEl.value },
            body: JSON.stringify({
                contentType: shareButton.dataset.type,
                contentId: Number(shareButton.dataset.id),
                votingId: votingMatch ? Number(votingMatch[1]) : null
            })
        });
    } catch (err) {
        console.error('Failed to record share visit.', err);
    }
}

/**
 * 處理複製分享連結到剪貼簿並追蹤分享事件
 * @param {HTMLElement} btn - 被點擊的按鈕元素。
 */
async function copyShareLinkAndTrackAsync(btn) {
    // 從 data-* 屬性獲取資料
    const contentType = btn.dataset.type;
    const contentId = btn.dataset.id;
    const baseUrl = `${window.location.protocol}//${window.location.host}`;
    // 按鈕有 data-share-url 時用它（討論、章節頁的網址是 ?id=，/Details/{id} 會 404）；沒有時依內容類型組出網址
    const url = new URL(btn.dataset.shareUrl || `/${contentType}s/Details/${contentId}`, baseUrl);
    // 來源參數：從這個連結進來的讀者算進「分享帶進的讀者」（Issue #298）；canonical 會去掉它
    url.searchParams.set('ref', SHARE_REF);
    const shareUrl = url.href;

    try {
        // 複製到剪貼簿
        await navigator.clipboard.writeText(shareUrl);

        // 顯示/隱藏 Bootstrap Tooltip
        const tooltip = bootstrap.Tooltip.getInstance(btn);
        if (tooltip) {
            tooltip.show();
            setTimeout(() => tooltip.hide(), 2000); // 2 秒後隱藏
        }

        // 獲取 anti-forgery token
        const tokenEl = document.querySelector('input[name="__RequestVerificationToken"]');
        const token = tokenEl ? tokenEl.value : null;

        if (!token) {
            console.log('Anti-forgery token not found. Skipping tracking.');
            // 即使沒有 token，複製也已經成功了，所以不用 throw error
            return;
        }

        // 使用 fetch API 發送追蹤請求
        const response = await fetch('/api/shares', {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'X-CSRF-TOKEN': token
            },
            body: JSON.stringify({
                contentId: contentId,
                contentType: contentType,
                method: 'CopyLink'
            })
        });

        // 處理 API 回應
        if (response.ok) {
            // 完成每週任務「分享作品或投票」時顯示通知
            const result = await response.json();
            if (result.missionMessage) {
                showMissionToast(result.missionMessage, result.missionUrl);
            }
        } else {
            if (response.status === 401) {
                // 未登入，靜默失敗
                console.log('User not authenticated for tracking share.');
            } else {
                // 其他錯誤
                console.error('Error tracking share event.', response.status, response.statusText);
            }
        }

    } catch (err) {
        console.error('Failed to copy or track: ', err);
    }
}

/**
 * DOM 載入完成後執行的統一初始化代碼
 */
document.addEventListener('DOMContentLoaded', () => {

    // --- 1. 通知：由 /js/notifications.js（ES module）自行載入 ---

    // --- 2. 複製連結按鈕邏輯 ---
    const copyLinkTooltips = document.querySelectorAll('.btn-copy-link');
    copyLinkTooltips.forEach(tooltipTriggerEl => {
        new bootstrap.Tooltip(tooltipTriggerEl, {
            trigger: 'manual',
            placement: 'bottom'
        });
    });

    // 使用事件委派附加點擊處理器
    document.addEventListener('click', (e) => {
        const copyButton = e.target.closest('.btn-copy-link');
        if (copyButton) {
            e.preventDefault();
            copyShareLinkAndTrackAsync(copyButton);
        }
    });

    // 從分享連結進來的讀者（Issue #298）
    createShareVisitAsync();

    // --- 3. UI 通用邏輯 (Loading, Nav, GoTop) ---
    const loadingElement = document.getElementById('loading');
    const goTopButton = document.getElementById('gotop');
    const topHeadNav = document.querySelector('#TopHead nav');

    // 隱藏載入畫面
    if (loadingElement) {
        loadingElement.style.display = 'none';
    }

    // 啟用通用 Bootstrap Tooltips
    const commonTooltips = document.querySelectorAll('[data-bs-toggle="tooltip"]');
    if (commonTooltips.length > 0) {
        commonTooltips.forEach(tooltipTriggerEl => {
            new bootstrap.Tooltip(tooltipTriggerEl);
        });
    }

    // --- 導覽列滾動效果 ---
    function handleNavScroll() {
        if (topHeadNav) {
            if (window.scrollY > 50) {
                topHeadNav.classList.add('navbar-scrolled');
            } else {
                topHeadNav.classList.remove('navbar-scrolled');
            }
        }
    }
    window.addEventListener('scroll', handleNavScroll);

    // --- GoTop & GoBottom 按鈕邏輯 ---
    const goBottomButton = document.getElementById('gobottom');
    let scrollTimeout;

    // 計時器函數，用於隱藏按鈕
    function setHideTimeout() {
        scrollTimeout = setTimeout(() => {
            if (goTopButton) goTopButton.classList.remove('visible');
            if (goBottomButton) goBottomButton.classList.remove('visible');
        }, 1500);
    }

    function handleScrollButtons() {
        // 顯示按鈕
        if (goTopButton) goTopButton.classList.add('visible');
        if (goBottomButton) goBottomButton.classList.add('visible');
        // 清除之前的計時器並重新設定
        clearTimeout(scrollTimeout);
        setHideTimeout();
    }
    window.addEventListener('scroll', handleScrollButtons);

    function setupButtonEvents(button) {
        if (button) {
            // 滑鼠移入時，清除計時器，保持按鈕可見
            button.addEventListener('mouseenter', () => clearTimeout(scrollTimeout));
            // 滑鼠移出時，重新設定計時器
            button.addEventListener('mouseleave', setHideTimeout);
        }
    }
    setupButtonEvents(goTopButton);
    setupButtonEvents(goBottomButton);

    if (goTopButton) {
        goTopButton.addEventListener('click', function (e) {
            e.preventDefault();
            window.scrollTo({ top: 0, behavior: 'smooth' });
            this.blur();
        });
    }

    if (goBottomButton) {
        goBottomButton.addEventListener('click', function (e) {
            e.preventDefault();
            window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'smooth' });
            this.blur();
        });
    }

    // 取 sticky nav 高度，避免 heading id anchor 被擋住
    const topHead = document.querySelector('#TopHead');
    const headerHeight = topHead ? topHead.offsetHeight + 16 : 0; // +16px，不要完全貼合 sticky nav

    // 寫到 root 的 CSS 變數
    document.documentElement.style.setProperty('--top-head-height', `${headerHeight}px`);

    initCheckedLimits(document);
    initAnnouncementBanner(document);
});

/**
 * 公告橫幅（AnnouncementBanner View Component）：按下關閉後把公告 ID 記在 cookie，
 * 伺服器之後就不再輸出同一則公告；有新公告時會再出現
 * @param {ParentNode} root - 要尋找橫幅的範圍
 * @returns {void}
 */
function initAnnouncementBanner(root) {
  const MAX_AGE_SECONDS = 60 * 60 * 24 * 30;

  root.querySelectorAll('[data-announcement-banner]').forEach((banner) => {
    const closeButton = banner.querySelector('[data-announcement-dismiss]');
    if (!closeButton) {
      return;
    }

    closeButton.addEventListener('click', () => {
      const id = encodeURIComponent(banner.dataset.announcementId);
      const secure = location.protocol === 'https:' ? '; secure' : '';
      document.cookie = `dismissed-announcement=${id}; path=/; max-age=${MAX_AGE_SECONDS}; samesite=lax${secure}`;
      banner.remove();
    });
  });
}

/**
 * 勾選數量上限：容器加上 data-max-checked="3"，勾滿後其他還沒勾的選項會停用（例如分類選擇）
 * @param {ParentNode} root - 要尋找容器的範圍
 * @returns {void}
 */
function initCheckedLimits(root) {
    root.querySelectorAll('[data-max-checked]').forEach((group) => {
        const max = Number(group.dataset.maxChecked);
        const boxes = [...group.querySelectorAll('input[type="checkbox"]')];
        const update = () => {
            const checked = boxes.filter((box) => box.checked).length;
            boxes.forEach((box) => {
                box.disabled = !box.checked && checked >= max;
            });
        };

        boxes.forEach((box) => box.addEventListener('change', update));
        update();
    });
}
/**
 * 把瀏覽器的時區（IANA 名稱，例如 Asia/Taipei）存進 tz cookie，
 * 伺服器判斷「凌晨讀完章節」這類成就時看使用者自己的時鐘（UserTimeZoneResolver）。
 * 時區沒變時不重寫 cookie
 * @returns {void}
 */
function saveTimeZoneCookie() {
  const MAX_AGE_SECONDS = 60 * 60 * 24 * 365;
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
  if (!timeZone) {
    return;
  }

  const value = encodeURIComponent(timeZone);
  if (document.cookie.split('; ').includes(`tz=${value}`)) {
    return;
  }

  const secure = location.protocol === 'https:' ? '; secure' : '';
  document.cookie = `tz=${value}; path=/; max-age=${MAX_AGE_SECONDS}; samesite=lax${secure}`;
}

saveTimeZoneCookie();

/**
 * 圖片載入失敗（網址失效、圖床刪圖）時換成 data-fallback-src 指定的預設圖。
 * error 事件不會冒泡，所以在 document 的捕獲階段監聽，之後才加進頁面的圖片（Vue、換頁、lazy loading）也接得到；
 * 預設圖本身也失敗時不再替換，避免無限重試，只留下容器的底色
 * @param {HTMLImageElement} img - 載入失敗的圖片
 * @returns {void}
 */
function useFallbackImage(img) {
  const fallback = img.dataset.fallbackSrc;
  if (!fallback || img.dataset.fallbackApplied === 'true') {
    return;
  }

  img.dataset.fallbackApplied = 'true';
  img.removeAttribute('srcset');
  img.src = fallback;
}

document.addEventListener('error', (event) => {
  if (event.target instanceof HTMLImageElement) {
    useFallbackImage(event.target);
  }
}, true);

// 這支腳本載入前就已經失敗的圖片：complete 但沒有尺寸。沒有固有尺寸的 SVG 也是 0，所以再用 decode() 確認真的壞了
document.querySelectorAll('img[data-fallback-src]').forEach((img) => {
  if (img.complete && img.naturalWidth === 0 && img.getAttribute('src')) {
    img.decode().catch(() => useFallbackImage(img));
  }
});
