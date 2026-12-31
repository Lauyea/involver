/**
 * 設定無限滾動
 * @param {string} containerSelector - 內容容器的選擇器，例如 '#articles-container'
 * @param {string} loadingSelector - 加載指示器的選擇器，例如 '#loading'
 * @param {string} handlerName - Razor Page 中用於加載更多的處理器名稱，例如 'LoadMore'
 * @param {object} additionalParams - 附加到 AJAX 請求的額外參數
 */
function setupInfiniteScroll(containerSelector, loadingSelector, handlerName, additionalParams = {}) {
    // 登入過期時伺服器會把請求轉址到登入頁
    const LOGIN_PATH = '/Identity/Account/Login';

    // 已經載入的最後一頁；載入成功才往後推，失敗的那一頁可以重試
    let page = 1;
    let isLoading = false;
    // 沒有更多資料，或載入失敗、登入過期而停下來
    let isStopped = false;

    // 獲取加載指示器元素 (只查詢一次以提高效能)
    const loadingElement = document.querySelector(loadingSelector);

    if (!loadingElement) {
        console.error('無限滾動錯誤：找不到加載指示器', loadingSelector);
        return;
    }

    const containerElement = document.querySelector(containerSelector);

    if (!containerElement) {
        console.error('無限滾動錯誤：找不到內容容器', containerSelector);
        return;
    }

    /**
     * 停止自動載入，在清單下方顯示說明與下一步的按鈕或連結
     * @param {string} text - 說明
     * @param {HTMLElement} action - 按鈕或連結
     * @returns {HTMLElement} 顯示的提示
     */
    function showNotice(text, action) {
        isStopped = true;
        const message = document.createElement('p');
        message.className = 'text-body-secondary mb-2';
        message.textContent = text;
        const notice = document.createElement('div');
        notice.className = 'text-center py-3';
        notice.setAttribute('role', 'alert');
        notice.append(message, action);
        loadingElement.after(notice);
        return notice;
    }

    /**
     * 登入過期：請使用者重新登入，登入後回到這一頁
     */
    function showLoginNotice() {
        const returnUrl = window.location.pathname + window.location.search;
        const link = document.createElement('a');
        link.className = 'btn btn-outline-primary py-2';
        link.href = `${LOGIN_PATH}?returnUrl=${encodeURIComponent(returnUrl)}`;
        link.textContent = '重新登入';
        showNotice('登入已過期，請重新登入後再繼續看。', link);
    }

    /**
     * 載入失敗：由使用者按重試，從失敗的那一頁繼續
     */
    function showRetryNotice() {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'btn btn-outline-primary py-2';
        button.textContent = '重試';
        const notice = showNotice('載入失敗，請檢查網路後再試一次。', button);
        button.addEventListener('click', () => {
            notice.remove();
            isStopped = false;
            loadNextPageAsync();
        });
    }

    /**
     * 載入下一頁，接在清單後面
     */
    async function loadNextPageAsync() {
        isLoading = true;
        loadingElement.style.display = 'block';

        const params = new URLSearchParams({
            handler: handlerName,
            pageIndex: page + 1,
            ...additionalParams
        });

        try {
            const response = await fetch(`${window.location.pathname}?${params}`, {
                // 告知伺服器這是一個 AJAX 請求 (Razor Pages 可能需要)
                headers: { 'X-Requested-With': 'XMLHttpRequest' }
            });

            // 轉址後的回應是另一個完整的頁面（狀態碼仍是 200），不能接在清單後面
            if (response.redirected) {
                if (new URL(response.url).pathname === LOGIN_PATH) {
                    showLoginNotice();
                    return;
                }
                throw new Error(`被轉址到 ${response.url}`);
            }
            if (!response.ok) {
                throw new Error(`HTTP 錯誤! 狀態: ${response.status}`);
            }

            // 預期的是 HTML 片段；空的代表沒有更多資料
            const html = await response.text();
            if (html.trim().length === 0) {
                isStopped = true;
                return;
            }

            containerElement.insertAdjacentHTML('beforeend', html);
            page++;
        } catch (error) {
            console.error('加載更多內容時出錯:', error);
            showRetryNotice();
        } finally {
            isLoading = false;
            loadingElement.style.display = 'none';
        }

        // 再次檢查，以防新內容仍未填滿視窗導致無法滾動
        loadMoreIfNeeded();
    }

    /**
     * 捲到接近底部，或內容還沒填滿視窗時載入下一頁
     */
    function loadMoreIfNeeded() {
        if (isStopped || isLoading) {
            return;
        }

        // window.scrollY = 當前滾動的垂直距離
        // window.innerHeight = 瀏覽器視窗的可視高度
        // document.documentElement.scrollHeight = 整個文件的總高度
        const nearBottom = window.scrollY + window.innerHeight >= document.documentElement.scrollHeight - 200;
        const notScrollable = document.documentElement.scrollHeight <= window.innerHeight + 200;

        if (nearBottom || notScrollable) {
            loadNextPageAsync();
        }
    }

    // 綁定滾動事件
    window.addEventListener('scroll', loadMoreIfNeeded);

    // 初始化時先檢查一次
    // 使用 setTimeout 確保 DOM 初始渲染完成後再執行
    setTimeout(loadMoreIfNeeded, 100);
}

/* 觀看紀錄彈窗已改為 ES module：/js/charts/view-record-modal.js */
