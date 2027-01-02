import { createApp, markRaw } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';
import { createCountdownTimer, getCountdownEnd, getCountdownText } from '/js/countdown.js';
import { getVotingPercent } from '/js/components/voting-percent.js';
import { checkDiceSyntax } from '/js/dice-syntax.js';
import { hideModalAsync } from '/js/modal.js';
import { toTaiwanInputValue } from '/js/taiwan-time.js';
import { VOTINGS_CHANGED_EVENT, notifyVotingsChanged, openCreateVoting, openVoting } from '/js/voting-events.js';

/** 這個程式發出投票事件時的來源名稱 */
const EVENT_SOURCE = 'comments';

/** 介面擲骰的次數上限（DiceHelper.MaxUiRollTimes） */
const MAX_UI_ROLL_TIMES = 12;

/** 介面擲骰的面數上限（DiceHelper.MaxUiDiceSides） */
const MAX_UI_DICE_SIDES = 999;

/** 開放安價的預設截止時間（分鐘）：安價通常很即時（Issue #403） */
const ANKA_DEFAULT_MINUTES = 10;

/** 畫面少了這麼多高度（px）就當成手機鍵盤打開了；瀏覽器的網址列收合不會到這個高度 */
const KEYBOARD_MIN_HEIGHT = 150;

/**
 * 安價的預設截止時間，格式符合 <input type="datetime-local">（台灣時間，精確到分鐘）
 * @param {Date} [now] - 現在時間
 * @returns {string} 例如 2026-12-22T21:40
 */
const getAnkaDefaultDeadline = (now = new Date()) => toTaiwanInputValue(new Date(now.getTime() + ANKA_DEFAULT_MINUTES * 60 * 1000));

/**
 * 替安價狀態加上倒數的結束時間，收到 API 回應時馬上呼叫
 * @param {Object|null} anka - API 的安價狀態；沒有開放安價時為 null
 * @returns {Object|null} 加上 endsAt（瀏覽器時鐘的毫秒時間戳記）的安價狀態
 */
const addAnkaEnd = (anka) => anka && { ...anka, endsAt: getCountdownEnd(anka.remainingMilliseconds) };

/**
 * 替評論裡的投票摘要加上倒數的結束時間，收到 API 回應時馬上呼叫
 * @param {Object|null} voting - API 的投票摘要；沒有投票時為 null
 * @returns {Object|null} 加上 endsAt 的投票摘要；不是限時投票或已經截止時 endsAt 為 null
 */
const addVotingEnd = (voting) => voting && {
    ...voting,
    endsAt: voting.remainingMilliseconds === null ? null : getCountdownEnd(voting.remainingMilliseconds)
};

/**
 * 解析網址的評論錨點：#comment-123、#comment-123-messages（打開留言）或 #comment-123-message-456（打開留言並跳到那一則）
 * @returns {{focusId: number|null, shouldOpenMessages: boolean, messageId: number|null}} 評論 ID（不是評論錨點時為 null）、是否要打開留言、要跳到的留言 ID
 */
const getHashTarget = () => {
    const match = /^#comment-(\d+)(-messages|-message-(\d+))?$/.exec(window.location.hash);
    return {
        focusId: match ? parseInt(match[1], 10) : null,
        shouldOpenMessages: Boolean(match?.[2]),
        messageId: match?.[3] ? parseInt(match[3], 10) : null
    };
};

/**
 * 通知同一頁的安價列表（anka-list.js）重新載入：開放、截止、抽選安價，提出、刪除安價，或作者的評論有增減之後呼叫（Issue #420、#425）
 */
const notifyAnkaChanged = () => {
    document.dispatchEvent(new CustomEvent('involver:anka-changed'));
};

/**
 * 把簡單輸入框的純文字轉成編輯器可以載入的 HTML：跳脫特殊字元，換行轉成 <br>（和伺服器的 PlainTextToHtml 相同）
 * @param {string} text - 純文字
 * @returns {string} HTML；空字串時傳回空字串
 */
const plainTextToHtml = (text) => {
    const trimmed = text.trim();
    if (!trimmed) return '';
    const escaped = trimmed
        .replaceAll('&', '&amp;')
        .replaceAll('<', '&lt;')
        .replaceAll('>', '&gt;')
        .replaceAll('"', '&quot;')
        .replaceAll("'", '&#39;');
    return `<p>${escaped.split(/\r\n|\r|\n/).join('<br>')}</p>`;
};

/**
 * 把編輯器的 HTML 轉成純文字：區塊與 <br> 換行，其他格式拿掉
 * @param {string} html - 編輯器的 HTML
 * @returns {{text: string, hasFormatting: boolean}} 純文字，以及原本有沒有段落與換行以外的格式
 */
const htmlToPlainText = (html) => {
    const doc = new DOMParser().parseFromString(html, 'text/html');
    const hasFormatting = doc.body.querySelector(':not(p):not(br)') !== null;
    doc.querySelectorAll('br').forEach(br => br.replaceWith('\n'));
    doc.querySelectorAll('p, li, h1, h2, h3, h4, h5, h6, blockquote, pre, tr').forEach(block => block.append('\n'));
    return { text: doc.body.textContent.trimEnd(), hasFormatting };
};

/**
 * 讀出 API 失敗時的說明：{ error }，或內容沒通過驗證時的 { errors: { Content: [說明] } }
 * @param {Response} response - 失敗的回應
 * @param {string} fallback - 沒有說明時顯示的文字
 * @returns {Promise<string>} 給使用者看的說明
 */
const getErrorMessageAsync = async (response, fallback) => {
    try {
        const data = await response.json();
        return data?.error || data?.errors?.Content?.[0] || fallback;
    } catch {
        return fallback;
    }
};

/**
 * 延遲載入 CKEditor 並建立編輯器：只有使用者真的開啟留言編輯器時才下載 CKEditor，
 * 避免單純閱讀留言的訪客也要等待約 2MB 的編輯器腳本。
 * @param {HTMLElement} element - 要轉換成編輯器的元素
 * @param {Object} options - 傳給 createClassicEditorAsync 的選項
 * @returns {Promise<Object>} 建立完成的 CKEditor 實體
 */
const createClassicEditorAsync = async (element, options) => {
    const { createClassicEditorAsync: createEditorAsync } = await import('/js/ckeditor-setup.js');
    return createEditorAsync(element, options);
};

/**
 * 建立一個評論區的 Vue app。同一頁可以有多個評論區，所以 DOM 一律從 el 或 template ref 找，不用固定的 id。
 * @param {HTMLElement} el - 評論區的掛載點（帶 data-comment-section 的元素）
 * @returns {Object} 尚未掛載的 Vue app
 */
const createCommentSectionApp = (el) => createApp({
    data() {
        return {
            comments: [],
            pagination: { currentPage: 1, totalPages: 1 },
            isLoading: true,
            sortBy: 'oldest',
            from: '',
            fromID: 0,
            ownerId: null,
            authorOnly: false,
            isOrderFixed: false,
            mainEditor: null, // For the modal
            isMainEditorLoading: false, // True while CKEditor is being lazily loaded for the modal
            /** @type {Promise<Object|null>|null} - 載入中的 CKEditor，避免重複建立 */
            mainEditorPromise: null,
            /** @type {boolean} - 新增評論用完整版（CKEditor、開放安價、介面擲骰）；預設是簡單輸入框 */
            isFullEditor: false,
            /** @type {string} - 簡單輸入框的內容（純文字） */
            newCommentText: '',
            /** @type {boolean} - 評論送出中，避免連點建立兩則 */
            isCreatingComment: false,
            inlineEditors: {}, // For inline editing, keyed by commentID
            newCommentDice: {
                rollTimes: 0,
                diceSides: 0
            },
            /** @type {Array<{text: string, hint: string}>} - 送出前找到的疑似寫錯的擲骰指令；有值時顯示提醒（Issue #301） */
            diceSyntaxIssues: [],
            maxLength: 10000, // Add maxLength with a default value
            /** @type {Array<Object>} - 回覆視窗已經載入的回覆，由舊到新、中間沒有缺；前後可能還有沒載入的 */
            messages: [],
            /** @type {{earlierCount: number, laterCount: number}} - 已經載入的回覆之前與之後還有幾則 */
            messagePaging: { earlierCount: 0, laterCount: 0 },
            /** @type {number} - 最近一次打開回覆視窗的編號，只採用最後一次的回應 */
            messagesRequestId: 0,
            /** @type {'earlier'|'later'|'focus'|'all'|null} - 正在載入哪一邊的回覆，避免連點 */
            loadingDirection: null,
            /** @type {string} - 載入回覆失敗的說明，附上重試按鈕 */
            messagesError: '',
            /** @type {string} - 給螢幕報讀器的載入結果 */
            messagesStatus: '',
            /** @type {boolean} - 連結指到的回覆找不到，例如已經刪除 */
            isMessageMissing: false,
            /** @type {number|null} - 剛跳到的回覆；視窗的開啟動畫結束後，焦點要再移過去一次 */
            highlightedMessageId: null,
            /** @type {boolean} - 作者過濾時，全部的安價都載入了才能抽選 */
            isAnkaListComplete: false,
            /** @type {boolean} - 作者過濾時，一般留言也全部載入了 */
            isAllMessagesLoaded: false,
            /** @type {Object|null} - The comment object whose messages are currently being viewed or added to. */
            currentCommentForMessages: null,
            /** @type {boolean} - Flag to indicate if messages are currently being loaded from the API. */
            isLoadingMessages: false,
            isMessageModalShown: false, // 回覆視窗的開啟動畫已經結束
            isMessageFormFocusPending: false, // 從「提出安價」打開，等載入完再把焦點移到輸入框
            /** @type {string} - The content of the new message being typed in the modal form. */
            newMessageContent: '',
            /** @type {boolean} - 留言送出中，避免連點建立兩則 */
            isCreatingMessage: false,
            /** @type {boolean} - 目前的使用者是作品作者，可以在自己的留言開放安價（Issue #403） */
            canOpenAnka: false,
            /** @type {{enabled: boolean, deadline: string}} - 新增評論時的開放安價設定 */
            newCommentAnka: { enabled: false, deadline: '' },
            /** @type {boolean} - 評論送出後接著打開新增投票的對話框（Issue #426）；和開放安價只能選一種 */
            isNewCommentWithVoting: false,
            /** @type {Object|null} - 開放安價或修改截止時間的對象評論 */
            ankaModalComment: null,
            /** @type {string} - 開放安價視窗的截止時間（datetime-local 格式） */
            ankaModalDeadline: '',
            /** @type {boolean} - 讀者這則回覆是安價 */
            newMessageIsAnka: false,
            /** @type {Object<number, {adopted: boolean, note: string, reason: string}>} - 作者過濾安價的勾選、採用的備註與不採用的理由（分開暫存，改勾選時不會混在一起），以回覆 ID 為鍵 */
            ankaReviews: {},
            /** @type {boolean} - 作者過濾安價時也列出一般留言；預設只列出安價（Issue #425） */
            isShowingAllMessages: false,
            /** @type {boolean} - 抽選送出中，避免連點 */
            isDrawingAnka: false,
            /** @type {number} - 安價與投票倒數用的現在時間（毫秒時間戳記），有開放中的安價或投票時每秒更新（Issue #420、#426） */
            now: Date.now(),
            /** @type {number} - 最近一次載入評論的編號 */
            commentsRequestId: 0
        };
    },
    watch: {
        // 整個評論區共用一個計時器：換頁或重新載入後還有要倒數的安價或投票就繼續用，沒有了就停掉
        hasCountdown(hasCountdown) {
            if (hasCountdown) {
                this.countdownTimer.start();
            } else {
                this.countdownTimer.stop();
            }
        },
        // 過濾途中狀態變了（例如作者在別的分頁延長截止時間或抽選）：只載入了安價，要重新載入才有一般留言
        isAnkaDrawMode(isDrawMode) {
            if (!isDrawMode && this.isAnkaListComplete && !this.isAllMessagesLoaded) {
                this.getMessagesAsync(this.currentCommentForMessages);
            }
        },
        isShowingAllMessages(isShowingAll) {
            if (isShowingAll && this.isAnkaDrawMode) {
                this.getOrdinaryMessagesAsync();
            }
        },
        authorOnly(newValue, oldValue) {
            if (newValue !== oldValue) {
                this.getCommentsAsync(1);
            }
        }
    },
    computed: {
        /**
         * 回覆視窗所屬評論的安價狀態；沒有開放安價時為 null
         * @returns {Object|null} 安價狀態
         */
        currentAnka() {
            return this.currentCommentForMessages?.anka || null;
        },
        /**
         * 這一頁有沒有要倒數的安價或投票
         * @returns {boolean} 是否需要倒數
         */
        hasCountdown() {
            return this.comments.some(({ anka, voting }) => anka?.isOpen || (voting?.isOpen && voting.endsAt !== null));
        },
        /**
         * 作者在截止後、抽選前打開回覆視窗時，顯示過濾與抽選的介面
         * @returns {boolean} 是否在過濾與抽選
         */
        isAnkaDrawMode() {
            const anka = this.currentAnka;
            return Boolean(anka && anka.canManage && !anka.isOpen && !anka.isDrawn);
        },
        /**
         * 回覆視窗要列出的回覆：作者過濾安價時預設只列出安價，正在編輯的留言不隱藏；其他情況全部列出
         * @returns {Array<Object>} 回覆
         */
        visibleMessages() {
            if (!this.isAnkaDrawMode || this.isShowingAllMessages) return this.messages;
            return this.messages.filter(message => message.isAnka || message.isEditing);
        },
        /**
         * 作者過濾安價時，一般留言（不是安價）的則數；還沒載入時用總數扣掉安價
         * @returns {number} 則數
         */
        ordinaryMessageCount() {
            const ankaCount = this.messages.filter(message => message.isAnka).length;
            const total = this.isAllMessagesLoaded ? this.messages.length : this.currentCommentForMessages.messagesCount;
            return Math.max(0, total - ankaCount);
        },
        /**
         * 抽中的安價的回覆 ID；還沒抽選時為 null
         * @returns {number|null} 回覆 ID
         */
        drawnMessageId() {
            return this.currentAnka?.entries.find(entry => entry.isDrawn)?.messageId ?? null;
        },
        /**
         * 目前勾選採用的安價則數
         * @returns {number} 則數
         */
        adoptedAnkaCount() {
            return Object.values(this.ankaReviews).filter(review => review.adopted).length;
        },
        pages() {
            const pages = [];
            let startPage = Math.max(1, this.pagination.currentPage - 2);
            let endPage = Math.min(this.pagination.totalPages, this.pagination.currentPage + 2);

            if (endPage - startPage < 4) {
                if (startPage === 1) {
                    endPage = Math.min(this.pagination.totalPages, 5);
                } else {
                    startPage = Math.max(1, this.pagination.totalPages - 4);
                }
            }

            for (let i = startPage; i <= endPage; i++) {
                pages.push(i);
            }
            return pages;
        }
    },
    created() {
        this.countdownTimer = createCountdownTimer(() => this.updateCountdown());
    },
    beforeUnmount() {
        this.countdownTimer.stop();
        window.removeEventListener('hashchange', this.showHashCommentAsync);
        document.removeEventListener(VOTINGS_CHANGED_EVENT, this.updateCommentStatusesAsync);
    },
    mounted() {
        this.from = el.dataset.from;
        this.fromID = parseInt(el.dataset.fromId, 10);
        this.ownerId = el.dataset.ownerId;
        this.isOrderFixed = el.dataset.isOrderFixed === 'true';
        this.maxLength = parseInt(el.dataset.maxLength, 10) || 10000; // Read maxLength from data attribute
        this.canOpenAnka = el.dataset.canOpenAnka === 'true';

        if (this.isOrderFixed) {
            this.sortBy = 'oldest';
        }
        
        // 通知或分享連結：捲動到評論，需要時再打開留言並跳到那一則
        const target = getHashTarget();
        this.getCommentsAsync(1, target.focusId).then(() => this.scrollToHash(target));
        window.addEventListener('hashchange', this.showHashCommentAsync);
        // 新增投票、投了一票，或評論被封鎖之後，更新這一頁的投票摘要（Issue #426）
        document.addEventListener(VOTINGS_CHANGED_EVENT, this.updateCommentStatusesAsync);

        // Bootstrap 在開啟動畫結束時把焦點移到視窗，要跳到的回覆如果已經載入，再移回去
        this.$refs.messageModal.addEventListener('shown.bs.modal', () => {
            this.isMessageModalShown = true;
            if (this.highlightedMessageId) {
                this.getMessageElement(this.highlightedMessageId)?.focus({ preventScroll: true });
            }
            this.focusMessageForm();
        });
        this.$refs.messageModal.addEventListener('hidden.bs.modal', () => {
            this.isMessageModalShown = false;
            this.isMessageFormFocusPending = false;
            this.fitMessageModalToKeyboard();
        });
        window.visualViewport?.addEventListener('resize', this.fitMessageModalToKeyboard);
        window.visualViewport?.addEventListener('scroll', this.fitMessageModalToKeyboard);

        const commentModalEl = this.$refs.commentModal;
        if (commentModalEl) {
            // 預設是簡單輸入框；CKEditor 到切換成完整版時才載入（Issue #403）
            commentModalEl.addEventListener('shown.bs.modal', () => {
                this.mainEditor?.setData('');
                this.$refs.commentTextarea?.focus();
            });
        }
    },
    methods: {
        /**
         * 評論載入後捲動到網址的錨點
         * @param {{focusId: number|null, shouldOpenMessages: boolean, messageId: number|null}} target - getHashTarget 的結果
         */
        scrollToHash({ focusId, shouldOpenMessages, messageId }) {
            this.$nextTick(() => {
                const hash = window.location.hash;
                if (!hash) return;

                const scroll = () => {
                    // 不是評論錨點時，評論載入後版面可能位移，再捲動一次到原本的錨點
                    if (!focusId) {
                        document.getElementById(decodeURIComponent(hash.substring(1)))?.scrollIntoView({ behavior: 'smooth', block: 'start' });
                        return;
                    }

                    // 同一頁有多個評論區時，只由包含這則評論的評論區處理
                    const element = el.querySelector(`#comment-${focusId}`);
                    if (!element) return;

                    element.scrollIntoView({ behavior: 'smooth', block: 'start' });
                    element.classList.add('new-comment-highlight');
                    setTimeout(() => element.classList.remove('new-comment-highlight'), 3000);

                    if (shouldOpenMessages) {
                        const comment = this.comments.find(c => c.commentID === focusId);
                        if (comment) {
                            this.getMessagesAsync(comment, false, messageId);
                        }
                    }
                };

                // 延遲載入的圖片（頭像）離畫面太遠時不會開始下載，等它們的話永遠不會捲動
                const images = el.querySelectorAll('img');
                const loadingImages = Array.from(images).filter(img => !img.complete && img.loading !== 'lazy');

                if (loadingImages.length === 0) {
                    // All images are loaded or there are no images, scroll now
                    scroll();
                } else {
                    // Wait for the remaining images to load
                    const promises = loadingImages.map(img =>
                        new Promise(resolve => {
                            img.onload = resolve;
                            img.onerror = resolve; // Also resolve on error
                        })
                    );
                    Promise.all(promises).then(() => {
                        // Add a small delay for rendering after image load
                        setTimeout(scroll, 100);
                    });
                }
            });
        },
        /**
         * 載入指定評論所在的頁。「只看作者」把它篩掉時取消篩選，讓使用者看得到
         * @param {number} page - 伺服器算不出評論在第幾頁時（依讚數排序）要載入的頁碼
         * @param {number} commentId - 要看到的評論 ID
         */
        async getCommentPageAsync(page, commentId) {
            await this.getCommentsAsync(page, commentId);

            if (this.authorOnly && !this.comments.some(comment => comment.commentID === commentId)) {
                // authorOnly 的 watch 會先載入第 1 頁，等它送出後再載入評論所在的頁
                this.authorOnly = false;
                await this.$nextTick();
                await this.getCommentsAsync(page, commentId);
            }
        },

        /**
         * 留在同一頁點了評論的連結（例如章節的安價列表，Issue #420）：評論不在目前這一頁時先載入它所在的頁，再捲過去
         */
        async showHashCommentAsync() {
            const target = getHashTarget();
            const { focusId } = target;
            if (!focusId) return;

            // 還在載入別頁時也要重新載入，否則晚一點回來的那一頁會把畫面換掉
            if (this.isLoading || !this.comments.some(comment => comment.commentID === focusId)) {
                // 依讚數排序時伺服器算不出評論在第幾頁，改成依時間排序
                if (this.sortBy === 'most_agrees') {
                    this.sortBy = 'oldest';
                }
                await this.getCommentPageAsync(1, focusId);
            }
            this.scrollToHash(target);
        },
        /**
         * 能不能回覆這則評論：所在的作品能發言，評論也沒有被封鎖。伺服器另外檢查
         * @param {Object} comment - 評論
         * @returns {boolean} 可以回覆時為 true
         */
        canReplyTo(comment) {
            return comment.canReply && !comment.isBlocked;
        },
        /**
         * 能不能贊同這則評論：所在的作品能互動，評論也沒有被封鎖。伺服器另外檢查
         * @param {Object} comment - 評論
         * @returns {boolean} 可以互動時為 true
         */
        canInteractWith(comment) {
            return comment.canInteract && !comment.isBlocked;
        },
        /**
         * 作者能不能在這則評論開放安價或修改截止時間：作品作者自己的評論，沒有被封鎖
         * @param {Object} comment - 評論
         * @returns {boolean} 是否顯示開放安價的選項
         */
        canOpenAnkaOn(comment) {
            return this.canOpenAnka && comment.profileID === this.ownerId && !comment.isBlocked && !comment.voting && !(comment.anka && comment.anka.isDrawn);
        },
        /**
         * 作者能不能在這則評論新增投票：作品作者自己的評論，還沒有安價與投票，也沒有被封鎖（Issue #426）
         * @param {Object} comment - 評論
         * @returns {boolean} 是否顯示新增投票的選項
         */
        canCreateVotingOn(comment) {
            return this.canOpenAnka && comment.profileID === this.ownerId && !comment.anka && !comment.voting && !comment.isBlocked;
        },
        /**
         * 打開投票對話框（voting.js）
         * @param {MouseEvent} event - 點擊
         * @param {Object} voting - 評論裡的投票摘要
         */
        showVoting(event, voting) {
            openVoting(voting.votingId, event.currentTarget);
        },
        /**
         * 從評論的「更多操作」打開新增投票的對話框（voting.js）
         * @param {Object} comment - 作者自己的評論
         */
        showCreateVoting(comment) {
            // 選單項目關閉後看不到，焦點要回到打開選單的按鈕
            openCreateVoting(comment.commentID, el.querySelector(`#comment-${comment.commentID} [data-bs-toggle="dropdown"]`));
        },
        /**
         * 簡易投票結果的百分比，和投票卡片同一套算法
         */
        getVotingPercent,
        /**
         * 投票摘要的說明文字
         * @param {Object} voting - 評論裡的投票摘要
         * @returns {string} 例如「2026/12/24 18:00 截止，目前 3 票」
         */
        getVotingStatusText(voting) {
            const votes = `${voting.isOpen ? '目前' : '共'} ${voting.votesCount} 票`;
            // 限量、限值的投票截止後，截止條件已經沒有意義
            const isClosingShown = voting.closingText && (voting.isOpen || !voting.closingText.startsWith('滿'));
            return isClosingShown ? `${voting.closingText}，${votes}` : votes;
        },
        /**
         * 讀者現在能不能提出安價：開放中、不是作者、還沒提過
         * @param {Object} anka - 評論的安價狀態
         * @returns {boolean} 是否顯示「提出安價」
         */
        canSubmitAnka(anka) {
            return anka.isOpen && !anka.canManage && !anka.hasCurrentUserAnka;
        },
        /**
         * 安價狀態的說明文字
         * @param {Object} anka - 評論的安價狀態
         * @returns {string} 例如「2026/12/24 18:00 截止，目前 3 則」
         */
        getAnkaStatusText(anka) {
            if (anka.isOpen) {
                return `${anka.deadline} 截止，目前 ${anka.count} 則`;
            }
            if (!anka.isDrawn) {
                return `${anka.deadline} 截止，共 ${anka.count} 則，等待作者抽選`;
            }
            return `${anka.deadline} 截止，${anka.drawnAt} 抽選，採用 ${anka.sides} 則`;
        },
        /**
         * 開放中的安價或投票還剩多少時間
         * @param {Object} round - 評論的安價狀態或投票摘要
         * @returns {string} 例如「9分 32秒」
         */
        getRemainingText(round) {
            return getCountdownText(round.endsAt, this.now);
        },
        /**
         * 每秒更新安價與投票的倒數；時間到就先把畫面改成已截止，再向伺服器確認
         */
        updateCountdown() {
            this.now = Date.now();
            const isExpired = (round) => Boolean(round?.isOpen && round.endsAt !== null && round.endsAt <= this.now);
            const expiredVotings = this.comments.filter(comment => isExpired(comment.voting));
            const expired = this.comments.filter(comment => isExpired(comment.anka));
            if (expired.length === 0 && expiredVotings.length === 0) return;

            expiredVotings.forEach(comment => {
                comment.voting.isOpen = false;
            });
            expired.forEach(comment => {
                comment.anka.isOpen = false;
            });
            this.updateExpiredRoundsAsync(expired);
        },
        /**
         * 倒數結束後向伺服器確認狀態，再更新正在看的回覆視窗。作者可能已經延長截止時間，所以要等確認完才鎖住安價
         * @param {Array<Object>} expired - 倒數結束的安價所在的評論
         */
        async updateExpiredRoundsAsync(expired) {
            await this.updateCommentStatusesAsync();

            // 正在看這則安價的回覆：截止後不能再編輯，作者的抽選名單也要包含視窗打開之後才提出的安價
            // 視窗淡入期間還沒有 show 這個 class，所以載入中也算開著
            const current = this.currentCommentForMessages;
            const isModalOpen = this.isLoadingMessages || this.$refs.messageModal.classList.contains('show');
            if (isModalOpen && !this.currentAnka?.isOpen && expired.some(comment => comment.commentID === current.commentID)) {
                this.updateMessagesAfterAnkaExpiredAsync(current);
            }
        },
        /**
         * 重新取得這一頁的安價與投票狀態：倒數結束，或投票有變動時呼叫。則數與票數可能已經變多，作者也可能延長了安價的截止時間。
         * 只更新安價與投票相關的欄位，不重畫整個評論區，讀者正在做的事不會被打斷
         */
        async updateCommentStatusesAsync() {
            if (this.comments.length === 0) return;
            try {
                const response = await fetch(this.getCommentsUrl(this.pagination.currentPage, this.comments[0].commentID));
                if (!response.ok) throw new Error('Failed to refresh comment statuses');
                const latest = new Map((await response.json()).map(c => [c.commentID, c]));
                this.now = Date.now();
                this.comments.filter(comment => latest.has(comment.commentID)).forEach(comment => {
                    const { anka, voting, canDelete, messagesCount } = latest.get(comment.commentID);
                    comment.anka = addAnkaEnd(anka);
                    comment.voting = addVotingEnd(voting);
                    comment.canDelete = canDelete;
                    comment.messagesCount = messagesCount;
                });
            } catch (error) {
                // 少了最新的則數或票數而已，不打擾讀者
                console.error(error);
            }
        },
        /**
         * 回覆視窗開著時安價截止：讀者只要鎖住安價，不必重新載入；作者要載入全部安價才能過濾，視窗打開之後才提出的也要列出
         * @param {Object} comment - 截止的評論
         */
        async updateMessagesAfterAnkaExpiredAsync(comment) {
            if (!this.isAnkaDrawMode) {
                this.messages.filter(message => message.isAnka).forEach(message => {
                    message.canUpdate = false;
                    message.canDelete = false;
                    message.isEditing = false;
                });
                return;
            }
            // 第一次載入還沒完成：改用過濾的方式重新載入
            if (this.isLoadingMessages) {
                await this.getMessagesAsync(comment);
                return;
            }

            const requestId = ++this.messagesRequestId;
            this.loadingDirection = null;
            try {
                const ankas = await this.getAllMessagesAsync(comment.commentID, requestId, true);
                if (!ankas) return;
                this.mergeMessages(ankas);
                // 安價全部載入了；一般留言改用「顯示全部留言」載入，不再分段
                this.messagePaging = { earlierCount: 0, laterCount: 0 };
                this.initializeAnkaReviews();
            } catch (error) {
                console.error(error);
                if (requestId === this.messagesRequestId) {
                    this.messagesError = '安價已截止，但無法載入全部的安價，還不能抽選。';
                }
            }
        },
        /**
         * 作者過濾安價：預設全部採用，已封鎖的不採用。要在全部的安價都載入之後呼叫，之後才能抽選。不在過濾與抽選時不做事
         */
        initializeAnkaReviews() {
            if (!this.isAnkaDrawMode) return;
            this.isAnkaListComplete = true;
            this.ankaReviews = Object.fromEntries(this.messages
                .filter(m => m.isAnka)
                .map(m => [m.messageID, { adopted: !m.isBlocked, note: '', reason: '' }]));
        },
        /**
         * 回覆上的安價標籤
         * @param {Object} message - 回覆
         * @returns {string} 例如「安價 #2 抽中」
         */
        getAnkaMessageLabel(message) {
            if (message.isAnkaDrawn) {
                return `安價 #${message.ankaNumber} 抽中`;
            }
            if (message.ankaNumber) {
                return `安價 #${message.ankaNumber}`;
            }
            if (message.isAnkaAdopted === false) {
                return '安價（未採用）';
            }
            return '安價';
        },
        /**
         * 打開開放安價（或修改截止時間）的視窗
         * @param {Object} comment - 作者自己的評論
         */
        showAnkaModal(comment) {
            this.ankaModalComment = comment;
            this.ankaModalDeadline = comment.anka ? comment.anka.deadlineInput : getAnkaDefaultDeadline();
            bootstrap.Modal.getOrCreateInstance(this.$refs.ankaModal).show();
        },
        /**
         * 開放安價或修改截止時間，成功後重新載入這一頁評論
         */
        async updateAnkaDeadlineAsync() {
            if (!this.ankaModalComment || !this.ankaModalDeadline) {
                alert('請選擇截止時間。');
                return;
            }
            const response = await fetch(`/api/v1/comments/${this.ankaModalComment.commentID}/anka`, {
                method: 'PUT',
                headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                body: JSON.stringify({ deadline: this.ankaModalDeadline })
            });
            if (!response.ok) {
                alert(await getErrorMessageAsync(response, '無法開放安價，請重試。'));
                return;
            }
            bootstrap.Modal.getInstance(this.$refs.ankaModal)?.hide();
            notifyAnkaChanged();
            await this.getCommentsAsync(this.pagination.currentPage);
        },
        /**
         * 提早截止安價
         * @param {Object} comment - 開放安價的評論
         */
        async closeAnkaAsync(comment) {
            if (!confirm('確定要立即截止安價嗎？截止後讀者不能再提出，已經提出的安價也不能編輯或刪除。')) return;
            const response = await fetch(`/api/v1/comments/${comment.commentID}/anka/close`, { method: 'POST', headers: getCsrfHeaders() });
            if (!response.ok) {
                alert(await getErrorMessageAsync(response, '無法截止安價，請重試。'));
                return;
            }
            notifyAnkaChanged();
            await this.getCommentsAsync(this.pagination.currentPage);
        },
        /**
         * 作者過濾安價後擲骰抽選，成功後重新載入評論，並跳到抽中的安價
         */
        async createAnkaDrawAsync() {
            if (!this.isAnkaListComplete) return;
            if (this.adoptedAnkaCount === 0) {
                alert('至少要採用一則安價。');
                return;
            }
            if (!confirm(`採用 ${this.adoptedAnkaCount} 則安價，由網站擲 1D${this.adoptedAnkaCount} 抽出一則。抽選後不能重抽或修改，確定嗎？`)) return;

            const commentId = this.currentCommentForMessages.commentID;
            const reviews = Object.entries(this.ankaReviews).map(([messageId, review]) => ({
                messageId: Number(messageId),
                adopted: review.adopted,
                note: (review.adopted ? review.note : review.reason).trim() || null
            }));

            this.isDrawingAnka = true;
            try {
                const response = await fetch(`/api/v1/comments/${commentId}/anka/draw`, {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({ reviews })
                });
                if (!response.ok) {
                    alert(await getErrorMessageAsync(response, '抽選失敗，請重試。'));
                    return;
                }
                notifyAnkaChanged();
                await this.getCommentsAsync(this.pagination.currentPage);
                const comment = this.comments.find(c => c.commentID === commentId);
                if (comment) {
                    await this.getMessagesAsync(comment, false, comment.anka?.entries.find(entry => entry.isDrawn)?.messageId ?? null);
                }
            } finally {
                this.isDrawingAnka = false;
            }
        },
        /**
         * 封鎖或解除封鎖回覆
         * @param {Object} message - 回覆
         */
        async updateMessageBlockAsync(message) {
            const response = await fetch(`/api/v1/messages/${message.messageID}/block`, { method: 'POST', headers: getCsrfHeaders() });
            if (!response.ok) {
                alert(response.status === 429 ? await getErrorMessageAsync(response, '操作太頻繁，請稍後再試。') : '您沒有權限執行此操作。');
                return;
            }
            const data = await response.json();
            message.isBlocked = data.isBlocked;
            message.isBlockedContentVisible = false;
            if (this.isAnkaDrawMode && message.isBlocked && this.ankaReviews[message.messageID]) {
                this.ankaReviews[message.messageID].adopted = false;
            }
        },
        /**
         * 介面擲骰的骰子。指令骰只留一顆面數 0 的佔位骰（用來鎖住編輯），結果已經在正文的標籤裡，不另外畫（Issue #403）
         * @param {Object} comment - 留言
         * @returns {Array<{value: number, sides: number}>} 面數不是 0 的骰子
         */
        getUiDices(comment) {
            return (comment.dices || []).filter(dice => dice.sides !== 0);
        },
        /**
         * Builds the options passed to the shared CKEditor factory (ckeditor-setup.js).
         * @param {HTMLElement|null} wordCountContainer - The element that hosts the word count.
         * @returns {Object} Options for createClassicEditorAsync.
         */
        getEditorOptions(wordCountContainer) {
            return {
                maxLength: this.maxLength,
                onLimitExceeded: characters => {
                    console.warn(`Character limit exceeded: ${characters}/${this.maxLength}`);
                },
                wordCountContainer: wordCountContainer
            };
        },
        /**
         * 取得一頁評論的 API 網址，帶上目前的排序與篩選
         * @param {number} page - 頁碼
         * @param {number|null} [focusId=null] - 要定位的評論 ID；有值時後端會改回傳這則評論所在的頁
         * @returns {string} API 網址
         */
        getCommentsUrl(page, focusId = null) {
            const focusParam = focusId ? `&focusId=${focusId}` : '';
            return `/api/v1/comments?from=${this.from}&fromID=${this.fromID}&page=${page}&sortBy=${this.sortBy}&authorOnly=${this.authorOnly}&ownerId=${this.ownerId}${focusParam}`;
        },
        /**
         * Fetches comments from the server for a given page and sorting preference.
         * @param {number} [page=1] - The page number to fetch.
         * @param {number|null} [focusId=null] - 要定位的評論 ID；有值時後端會改回傳這則評論所在的頁。
         */
        async getCommentsAsync(page = 1, focusId = null) {
            // 上一個請求還沒回來就換頁或跳到別則評論時，只採用最後一次的回應
            const requestId = ++this.commentsRequestId;
            this.isLoading = true;
            try {
                const response = await fetch(this.getCommentsUrl(page, focusId));
                if (!response.ok) throw new Error('Failed to fetch comments');

                const data = await response.json();
                if (requestId !== this.commentsRequestId) return;

                const paginationHeader = JSON.parse(response.headers.get('X-Pagination'));
                this.pagination = {
                    currentPage: paginationHeader.PageIndex,
                    totalPages: paginationHeader.TotalPages,
                    hasNextPage: paginationHeader.HasNextPage,
                    hasPreviousPage: paginationHeader.HasPreviousPage
                };

                this.now = Date.now();
                this.comments = data.map(c => ({ ...c, anka: addAnkaEnd(c.anka), voting: addVotingEnd(c.voting), isEditing: false, isBlockedContentVisible: false }));
            } catch (error) {
                console.error(error);
            } finally {
                if (requestId === this.commentsRequestId) {
                    this.isLoading = false;
                }
            }
        },
        /**
         * Shows the modal for creating a new comment.
         */
        showNewCommentModal() {
            this.newCommentDice = { rollTimes: 0, diceSides: 0 };
            this.newCommentAnka = { enabled: false, deadline: getAnkaDefaultDeadline() };
            this.isNewCommentWithVoting = false;
            this.diceSyntaxIssues = [];
            this.isFullEditor = false;
            this.newCommentText = '';

            const modal = bootstrap.Modal.getOrCreateInstance(this.$refs.commentModal);
            modal.show();
        },
        /**
         * Handles the submission from the main comment editor modal.
         * 送出前檢查擲骰指令，有疑似寫錯的先顯示提醒，讓作者選回去修改或照樣送出。
         * @param {boolean} [ignoreDiceSyntax=false] - 作者選「照樣送出」時為 true，不再檢查
         */
        async createCommentFromModalAsync(ignoreDiceSyntax = false) {
            if (this.isCreatingComment || (this.isFullEditor && !this.mainEditor)) return;
            const content = this.isFullEditor ? this.mainEditor.data.get() : this.newCommentText.trim();
            if (!content) {
                alert('內容不能為空。');
                return;
            }

            // 介面擲骰與開放安價只在完整版送出，簡單輸入框不檢查
            if (this.isFullEditor) {
                // 介面擲骰的上限和伺服器的 CreateCommentDto 一致；超過時伺服器會拒絕，先在這裡提醒
                const { rollTimes = 0, diceSides = 0 } = this.newCommentDice || {};
                if (rollTimes < 0 || rollTimes > MAX_UI_ROLL_TIMES || diceSides < 0 || diceSides > MAX_UI_DICE_SIDES) {
                    alert(`介面擲骰的次數最多 ${MAX_UI_ROLL_TIMES} 次、面數最多 ${MAX_UI_DICE_SIDES} 面。`);
                    return;
                }

                if (this.newCommentAnka.enabled && !this.newCommentAnka.deadline) {
                    alert('請選擇安價的截止時間。');
                    return;
                }
            }

            if (!ignoreDiceSyntax) {
                const issues = checkDiceSyntax(this.isFullEditor ? content : plainTextToHtml(content));
                if (issues.length > 0) {
                    this.diceSyntaxIssues = issues;
                    this.$nextTick(() => {
                        this.$refs.diceSyntaxAlert?.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
                        this.$refs.diceSyntaxAlert?.focus();
                    });
                    return;
                }
            }

            this.diceSyntaxIssues = [];
            const isCreatingVoting = this.isFullEditor && this.canOpenAnka && this.isNewCommentWithVoting;
            // 視窗關完才能再送出，關閉動畫期間也不會送出第二則
            this.isCreatingComment = true;
            try {
                const createdId = await this.createCommentAsync(content);
                if (createdId === null) return;

                await hideModalAsync(this.$refs.commentModal);
                // 評論已經送出，接著設定投票；作者取消的話，之後可以從評論的「更多操作」再新增（Issue #426）
                if (isCreatingVoting) {
                    this.showCreateVoting({ commentID: createdId });
                }
            } finally {
                this.isCreatingComment = false;
            }
        },
        /**
         * 開放安價和新增投票只能選一種：打開其中一個就關掉另一個
         * @param {string} round - 剛切換的選項，'anka' 或 'voting'
         */
        onNewCommentRoundChange(round) {
            if (round === 'voting' && this.isNewCommentWithVoting) {
                this.newCommentAnka.enabled = false;
            }
            if (round === 'anka' && this.newCommentAnka.enabled) {
                this.isNewCommentWithVoting = false;
            }
        },
        /**
         * 骰子提醒的「回去修改」：收起提醒，游標回到編輯器。
         */
        dismissDiceSyntaxIssues() {
            this.diceSyntaxIssues = [];
            if (this.isFullEditor) {
                this.mainEditor?.editing.view.focus();
            } else {
                this.$refs.commentTextarea?.focus();
            }
        },
        /**
         * 新增評論切換「簡單」與「完整編輯器」分頁。切到完整版時才載入 CKEditor，並帶入已經打的文字；
         * 切回簡單輸入框時只保留文字，有格式時先確認
         * @param {boolean} isFull - 要切到完整編輯器
         */
        async setFullEditorAsync(isFull) {
            if (isFull === this.isFullEditor || this.isMainEditorLoading) return;
            if (this.isFullEditor) {
                const { text, hasFormatting } = htmlToPlainText(this.mainEditor ? this.mainEditor.data.get() : '');
                if (hasFormatting && !confirm('切回簡單輸入框會拿掉粗體、清單等格式，只保留文字。確定嗎？')) return;
                this.newCommentText = text;
                this.isFullEditor = false;
                this.diceSyntaxIssues = [];
                return;
            }

            this.isFullEditor = true;
            this.diceSyntaxIssues = [];
            const editor = await this.getMainEditorAsync();
            if (!editor) {
                this.isFullEditor = false;
                alert('無法載入編輯器，請重試。');
                return;
            }
            editor.setData(plainTextToHtml(this.newCommentText));
        },
        /**
         * 分頁標籤的鍵盤操作（WAI-ARIA tabs）：左右鍵、Home、End 切換並移動焦點
         * @param {KeyboardEvent} event - 鍵盤事件
         */
        async onComposeTabKeydown(event) {
            const targets = { ArrowLeft: !this.isFullEditor, ArrowRight: !this.isFullEditor, Home: false, End: true };
            if (!(event.key in targets)) return;
            event.preventDefault();
            // await 之後 event.currentTarget 會變成 null，先取得分頁
            const tabs = event.currentTarget.parentElement.querySelectorAll('[role="tab"]');
            await this.setFullEditorAsync(targets[event.key]);
            tabs[this.isFullEditor ? 1 : 0]?.focus();
        },
        /**
         * 取得新增評論的 CKEditor，第一次呼叫時才載入；載入中再呼叫會等同一個編輯器
         * @returns {Promise<Object|null>} 編輯器；載入失敗時為 null
         */
        async getMainEditorAsync() {
            if (this.mainEditor) return this.mainEditor;
            if (!this.mainEditorPromise) {
                this.isMainEditorLoading = true;
                this.mainEditorPromise = createClassicEditorAsync(this.$refs.commentEditor, this.getEditorOptions(this.$refs.commentWordCount))
                    .then(editor => {
                        this.mainEditor = markRaw(editor);
                        return this.mainEditor;
                    })
                    .catch(error => {
                        console.error('Error creating main CKEditor instance:', error);
                        this.mainEditorPromise = null;
                        return null;
                    })
                    .finally(() => {
                        this.isMainEditorLoading = false;
                    });
            }
            return this.mainEditorPromise;
        },
        /**
         * Creates a new comment and adds it to the list.
         * @param {string} content - The HTML content of the comment.
         * @returns {Promise<number|null>} 建立的評論 ID；失敗時為 null，不關閉視窗，讓作者修改
         */
        async createCommentAsync(content) {
            try {
                const response = await fetch('/api/v1/comments', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    // 介面擲骰與開放安價只在完整版提供；簡單輸入框送出純文字，由伺服器轉成 HTML
                    body: JSON.stringify({
                        content: content,
                        from: this.from,
                        fromID: this.fromID,
                        isPlainText: !this.isFullEditor,
                        rollTimes: (this.isFullEditor && this.newCommentDice && this.newCommentDice.rollTimes) || 0,
                        diceSides: (this.isFullEditor && this.newCommentDice && this.newCommentDice.diceSides) || 0,
                        ankaDeadline: this.isFullEditor && this.canOpenAnka && this.newCommentAnka.enabled ? this.newCommentAnka.deadline : null
                    })
                });
                if (response.status === 401) {
                    alert('請先登入才能發表評論。');
                    return null;
                }
                if (!response.ok) {
                    alert(await getErrorMessageAsync(response, '無法新增評論，請重試。'));
                    return null;
                }

                const data = await response.json();

                // Show toasts
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }

                // 作者的評論不管有沒有開放安價，都會變成列表上「作者的最新評論」
                if (this.canOpenAnka) {
                    notifyAnkaChanged();
                }

                // 載入新評論所在的頁，由伺服器依目前的排序計算。依讚數排序時伺服器算不出來，新評論沒有讚，排在最後一頁
                await this.getCommentPageAsync(data.newTotalPages || 1, data.comment.commentID);

                // After the DOM updates, scroll to and highlight the new comment
                this.$nextTick(() => {
                    const newCommentId = data.comment.commentID;
                    // The comment container must have an id like 'comment-123'
                    const newCommentElement = el.querySelector(`#comment-${newCommentId}`);

                    if (newCommentElement) {
                        // Scroll to the element
                        newCommentElement.scrollIntoView({ behavior: 'smooth', block: 'center' });

                        // Add highlight class
                        newCommentElement.classList.add('new-comment-highlight');

                        // Remove the class after 3 seconds (matching the CSS animation)
                        setTimeout(() => {
                            newCommentElement.classList.remove('new-comment-highlight');
                        }, 3000);
                    }
                });
                return data.comment.commentID;
            } catch (error) {
                console.error(error);
                alert('無法新增評論，請重試。');
                return null;
            }
        },
        /**
         * 取得一則評論的一段回覆，由舊到新排列；每次幾則由伺服器決定
         * @param {number} commentId - 評論 ID
         * @param {{beforeId?: number, afterId?: number, focusId?: number, ankaOnly?: boolean}} [options={}] - 從哪裡開始取；都不給時是最新的一段
         * @returns {Promise<{messages: Array<Object>, totalCount: number, earlierCount: number, laterCount: number}>} 回覆、總數，以及前面與後面還有幾則
         */
        async getMessagePageAsync(commentId, options = {}) {
            const params = new URLSearchParams(Object.entries(options).filter(([, value]) => value));
            const response = await fetch(`/api/v1/messages/ByComment/${commentId}?${params}`);
            if (!response.ok) throw new Error(`Failed to fetch messages: ${response.status}`);
            const { TotalCount, EarlierCount, LaterCount } = JSON.parse(response.headers.get('X-Pagination'));
            return { messages: await response.json(), totalCount: TotalCount, earlierCount: EarlierCount, laterCount: LaterCount };
        },
        /**
         * 分批取得一則評論的全部回覆，作者過濾安價時用
         * @param {number} commentId - 評論 ID
         * @param {number} requestId - 這次載入的編號；期間又開始別的載入時停止
         * @param {boolean} ankaOnly - 只取安價
         * @returns {Promise<Array<Object>|null>} 全部回覆；已經有別的載入取代時為 null
         */
        async getAllMessagesAsync(commentId, requestId, ankaOnly) {
            const messages = [];
            let page;
            do {
                page = await this.getMessagePageAsync(commentId, { beforeId: messages[0]?.messageID, ankaOnly });
                if (requestId !== this.messagesRequestId) return null;
                messages.unshift(...page.messages);
            } while (page.earlierCount > 0 && page.messages.length > 0);
            return messages;
        },
        /**
         * 把取得的回覆併入目前的列表，依回覆 ID 排序；已經在列表裡的保留正在編輯的內容
         * @param {Array<Object>} incoming - API 的回覆
         */
        mergeMessages(incoming) {
            const merged = new Map(this.messages.map(message => [message.messageID, message]));
            incoming.forEach(message => {
                const existing = merged.get(message.messageID);
                if (existing) {
                    // 更新同一個物件：還在送出的按讚、封鎖或編輯改的是它
                    Object.assign(existing, message, { isEditing: existing.isEditing && message.canUpdate });
                } else {
                    merged.set(message.messageID, { ...message, isEditing: false, editableContent: '', isBlockedContentVisible: false });
                }
            });
            this.messages = [...merged.values()].sort((a, b) => a.messageID - b.messageID);
        },
        /**
         * 用一段回覆取代目前的列表：打開視窗、跳到別則回覆，或回到最新的回覆
         * @param {{messages: Array<Object>, totalCount: number, earlierCount: number, laterCount: number}} page - 一段回覆
         */
        replaceMessages(page) {
            this.messages = [];
            this.mergeMessages(page.messages);
            this.messagePaging = { earlierCount: page.earlierCount, laterCount: page.laterCount };
            this.currentCommentForMessages.messagesCount = page.totalCount;
        },
        /**
         * 打開一則評論的回覆視窗並載入回覆：預設是最新的一段；作者過濾安價時載入全部的安價，載完才能抽選
         * @param {Object} comment - 評論
         * @param {boolean} [isSubmittingAnka=false] - 從「提出安價」打開：先勾好「這是安價」，直接送出就會進入抽選（Issue #425），載入後捲到輸入框（Issue #487）
         * @param {number|null} [messageId=null] - 要跳到的回覆 ID，例如通知連到的那一則
         */
        async getMessagesAsync(comment, isSubmittingAnka = false, messageId = null) {
            const requestId = ++this.messagesRequestId;
            this.currentCommentForMessages = comment;
            this.isLoadingMessages = true;
            this.loadingDirection = null;
            this.messages = [];
            this.messagePaging = { earlierCount: 0, laterCount: 0 };
            this.messagesError = '';
            this.messagesStatus = '';
            this.isMessageMissing = false;
            this.highlightedMessageId = null;
            this.newMessageIsAnka = isSubmittingAnka;
            this.isMessageFormFocusPending = isSubmittingAnka;
            this.ankaReviews = {};
            this.isAnkaListComplete = false;
            this.isAllMessagesLoaded = false;
            this.isShowingAllMessages = false;

            // 視窗已經開著時（例如點了別則留言的連結），不要停在上一個列表的位置
            this.$refs.messageModalBody.scrollTop = 0;
            const modal = bootstrap.Modal.getOrCreateInstance(this.$refs.messageModal);
            modal.show();

            try {
                if (this.isAnkaDrawMode) {
                    const ankas = await this.getAllMessagesAsync(comment.commentID, requestId, true);
                    if (!ankas) return;
                    this.mergeMessages(ankas);
                    this.initializeAnkaReviews();
                    // 要跳到的是一般留言：過濾時預設不列出，要先載入全部
                    if (messageId && !this.hasMessage(messageId)) {
                        this.isShowingAllMessages = true;
                        await this.getOrdinaryMessagesAsync();
                    }
                } else {
                    const page = await this.getMessagePageAsync(comment.commentID, { focusId: messageId });
                    if (requestId !== this.messagesRequestId) return;
                    this.replaceMessages(page);
                }
            } catch (error) {
                console.error(error);
                if (requestId === this.messagesRequestId) {
                    this.messagesError = '無法載入留言。';
                }
            } finally {
                if (requestId === this.messagesRequestId) {
                    this.isLoadingMessages = false;
                }
            }
            if (messageId && requestId === this.messagesRequestId && !this.messagesError) {
                this.showLoadedMessage(messageId);
            }
            await this.$nextTick();
            this.focusMessageForm();
        },
        /**
         * 從「提出安價」打開時，捲到輸入框並取得焦點。要等留言載入、視窗也打開完：
         * Bootstrap 在開啟動畫結束時會把焦點移到視窗，太早取得會被搶走
         */
        focusMessageForm() {
            if (!this.isMessageFormFocusPending || !this.isMessageModalShown || this.isLoadingMessages) return;
            this.isMessageFormFocusPending = false;
            this.$refs.messageTextarea?.focus({ preventScroll: true });
            this.scrollToMessageForm();
        },
        /**
         * 捲到回覆視窗的最下面：輸入框、「這是安價」與送出按鈕都在那裡
         */
        scrollToMessageForm() {
            const body = this.$refs.messageModalBody;
            body.scrollTop = body.scrollHeight;
        },
        /**
         * 手機鍵盤打開時，把回覆視窗縮到鍵盤上方，輸入框與送出按鈕才不會被擋住；鍵盤收起或視窗關閉後還原。
         * 鍵盤只改變 visual viewport，CSS 的高度單位不會跟著變
         * @param {Event} [event] - visualViewport 的 resize 或 scroll
         */
        fitMessageModalToKeyboard(event) {
            const { visualViewport } = window;
            const modal = this.$refs.messageModal;
            if (!visualViewport || !modal) return;
            // 用手指放大畫面時 visual viewport 也會變小，不是鍵盤
            const isKeyboardOpen = this.isMessageModalShown && visualViewport.scale < 1.01
                && document.documentElement.clientHeight - visualViewport.height > KEYBOARD_MIN_HEIGHT;
            modal.classList.toggle('message-modal--keyboard', isKeyboardOpen);
            modal.style.height = isKeyboardOpen ? `${visualViewport.height}px` : '';
            modal.style.top = isKeyboardOpen ? `${visualViewport.offsetTop}px` : '';
            // 只在高度改變時捲過去：平移畫面也會觸發 scroll，讀者往上看留言時不能被拉回來
            if (isKeyboardOpen && event?.type === 'resize' && document.activeElement === this.$refs.messageTextarea) {
                this.scrollToMessageForm();
            }
        },
        /**
         * 作者過濾安價時打開「顯示全部留言」：載入其餘的一般留言
         */
        async getOrdinaryMessagesAsync() {
            if (this.isAllMessagesLoaded || this.loadingDirection) return;
            const requestId = this.messagesRequestId;
            this.loadingDirection = 'all';
            try {
                const messages = await this.getAllMessagesAsync(this.currentCommentForMessages.commentID, requestId, false);
                if (!messages) return;
                this.mergeMessages(messages);
                this.isAllMessagesLoaded = true;
            } catch (error) {
                console.error(error);
                if (requestId === this.messagesRequestId) {
                    this.isShowingAllMessages = false;
                    alert('無法載入一般留言，請重試。');
                }
            } finally {
                if (requestId === this.messagesRequestId) {
                    this.loadingDirection = null;
                }
            }
        },
        /**
         * 載入較早或較新的一段回覆，接在目前的列表前面或後面。正在看的內容不會移動
         * @param {'earlier'|'later'} direction - 往前或往後
         */
        async getMoreMessagesAsync(direction) {
            if (this.loadingDirection) return;
            const isEarlier = direction === 'earlier';
            const requestId = this.messagesRequestId;
            const comment = this.currentCommentForMessages;
            const getEdgeId = () => this.messages.at(isEarlier ? 0 : -1)?.messageID;
            const edgeId = getEdgeId();
            this.loadingDirection = direction;
            try {
                const page = await this.getMessagePageAsync(comment.commentID, isEarlier ? { beforeId: edgeId } : { afterId: edgeId });
                // 等待時列表已經換成別的一段（例如送出留言後回到最新），併進去中間會缺一段
                if (requestId !== this.messagesRequestId || edgeId !== getEdgeId()) return;

                const body = this.$refs.messageModalBody;
                const distanceToBottom = body.scrollHeight - body.scrollTop;
                const countKey = isEarlier ? 'earlierCount' : 'laterCount';
                this.mergeMessages(page.messages);
                this.messagePaging[countKey] = page[countKey];
                comment.messagesCount = page.totalCount;
                const label = isEarlier ? '較早' : '較新';
                this.messagesStatus = `已載入 ${page.messages.length} 則${label}的留言，${page[countKey] > 0 ? `還有 ${page[countKey]} 則` : `沒有更${isEarlier ? '早' : '新'}的了`}。`;

                await this.$nextTick();
                if (isEarlier) {
                    body.scrollTop = body.scrollHeight - distanceToBottom;
                }
                // 按鈕消失後焦點會不見，移到剛載入的第一則
                if (page[countKey] === 0 && page.messages.length > 0) {
                    this.getMessageElement(page.messages[0].messageID)?.focus({ preventScroll: true });
                }
            } catch (error) {
                console.error(error);
                if (requestId === this.messagesRequestId) {
                    alert('無法載入更多留言，請重試。');
                }
            } finally {
                if (requestId === this.messagesRequestId) {
                    this.loadingDirection = null;
                }
            }
        },
        /**
         * 回覆是不是已經載入
         * @param {number} messageId - 回覆 ID
         * @returns {boolean} 已經在列表裡時為 true
         */
        hasMessage(messageId) {
            return this.messages.some(message => message.messageID === messageId);
        },
        /**
         * 找出視窗裡的一則回覆
         * @param {number} messageId - 回覆 ID
         * @returns {HTMLElement|null} 回覆的元素；沒有列出時為 null
         */
        getMessageElement(messageId) {
            return this.$refs.messageModal.querySelector(`[data-message-id="${messageId}"]`);
        },
        /**
         * 換掉目前的列表之前，還沒儲存的編輯要先確認
         * @returns {boolean} 可以換掉時為 true
         */
        canDiscardMessageEdits() {
            const isDirty = this.messages.some(message => message.isEditing && message.editableContent !== message.content);
            return !isDirty || confirm('正在編輯的留言還沒儲存，繼續的話修改的內容會不見。確定嗎？');
        },
        /**
         * 跳到一則回覆（例如抽中的安價）：還沒載入時，載入它與前後的回覆
         * @param {number} messageId - 回覆 ID
         */
        async showMessageAsync(messageId) {
            if (this.loadingDirection) return;
            if (!this.hasMessage(messageId)) {
                if (!this.canDiscardMessageEdits()) return;
                const requestId = this.messagesRequestId;
                this.loadingDirection = 'focus';
                try {
                    const page = await this.getMessagePageAsync(this.currentCommentForMessages.commentID, { focusId: messageId });
                    if (requestId !== this.messagesRequestId) return;
                    this.replaceMessages(page);
                } catch (error) {
                    console.error(error);
                    alert('無法載入這則留言，請重試。');
                    return;
                } finally {
                    if (requestId === this.messagesRequestId) {
                        this.loadingDirection = null;
                    }
                }
            }
            this.showLoadedMessage(messageId);
        },
        /**
         * 捲動到已經載入的回覆並標示；找不到（例如已經刪除）時說明
         * @param {number} messageId - 回覆 ID
         * @param {boolean} [isFocused=true] - 焦點也移過去；剛送出留言時留在輸入框旁邊
         */
        showLoadedMessage(messageId, isFocused = true) {
            this.isMessageMissing = !this.hasMessage(messageId);
            if (this.isMessageMissing) return;

            this.highlightedMessageId = isFocused ? messageId : null;
            this.$nextTick(() => {
                const element = this.getMessageElement(messageId);
                if (!element) return;
                element.scrollIntoView({ block: isFocused ? 'center' : 'nearest' });
                element.classList.add('new-comment-highlight');
                setTimeout(() => element.classList.remove('new-comment-highlight'), 3000);
                if (isFocused) {
                    element.focus({ preventScroll: true });
                }
            });
        },
        /**
         * 送出回覆後更新列表：載入上次之後的回覆，別人同時送出的也會一起出現；列表停在較舊的位置時改成最新的一段
         * @param {Object} comment - 評論
         * @param {Object} createdMessage - 剛送出的回覆
         * @param {number} requestId - 送出時的載入編號；已經換成別的評論時不更新
         */
        async getMessagesAfterCreateAsync(comment, createdMessage, requestId) {
            const isCreatedIn = (page) => page.messages.some(message => message.messageID === createdMessage.messageID);
            try {
                const lastId = this.messages.at(-1)?.messageID;
                const isAtEnd = this.messagePaging.laterCount === 0 && lastId !== undefined;
                let page = await this.getMessagePageAsync(comment.commentID, isAtEnd ? { afterId: lastId } : {});
                if (requestId !== this.messagesRequestId) return;
                // 等待時跳到別則回覆的話，列表的結尾已經不同，不能直接接在後面
                const isStillAtEnd = isAtEnd && this.messages.at(-1)?.messageID === lastId;
                if (isStillAtEnd && isCreatedIn(page)) {
                    this.mergeMessages(page.messages);
                    this.messagePaging.laterCount = page.laterCount;
                    comment.messagesCount = page.totalCount;
                } else {
                    if (isAtEnd) {
                        page = await this.getMessagePageAsync(comment.commentID);
                        if (requestId !== this.messagesRequestId) return;
                    }
                    this.replaceMessages(page);
                }
            } catch (error) {
                // 回覆已經送出，只是沒有取得別人的新回覆
                console.error(error);
                if (requestId !== this.messagesRequestId) return;
                this.mergeMessages([createdMessage]);
                comment.messagesCount++;
            }
            this.showLoadedMessage(createdMessage.messageID, false);
        },
        /**
         * Submits a new message for the current comment.
         */
        async createNewMessageAsync() {
            if (this.isCreatingMessage) return;
            if (!this.newMessageContent.trim()) {
                alert('訊息內容不能為空');
                return;
            }
            // 勾了「這是安價」但送出前剛好截止：先說明，不要默默變成一般留言
            if (this.newMessageIsAnka && !this.currentAnka?.isOpen) {
                this.newMessageIsAnka = false;
                alert('安價已截止，這則內容沒有送出。要當成一般留言的話，請再按一次「送出」。');
                return;
            }
            // 列表停在較舊的位置時，送出後會改成最新的一段
            if (this.messagePaging.laterCount > 0 && !this.canDiscardMessageEdits()) return;
            const comment = this.currentCommentForMessages;
            const requestId = this.messagesRequestId;
            this.isCreatingMessage = true;
            try {
                const response = await fetch('/api/v1/messages', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({
                        commentId: comment.commentID,
                        content: this.newMessageContent,
                        isAnka: this.newMessageIsAnka
                    })
                });

                if (response.status === 401) {
                    alert('請先登入或確認您有權限發言');
                    return;
                }
                if ([400, 403, 404, 409, 413, 429].includes(response.status)) {
                    alert(await getErrorMessageAsync(response, '無法新增訊息'));
                    return;
                }
                if (!response.ok) throw new Error('Failed to submit message');

                const createdMessage = await response.json();
                this.newMessageContent = '';
                if (createdMessage.isAnka && this.currentAnka) {
                    this.currentAnka.count++;
                    this.currentAnka.hasCurrentUserAnka = true;
                    this.newMessageIsAnka = false;
                    notifyAnkaChanged();
                }
                // 作者過濾安價時送出的是一般留言，切換成全部才看得到剛送出的內容
                if (this.isAnkaDrawMode && requestId === this.messagesRequestId) {
                    this.mergeMessages([createdMessage]);
                    comment.messagesCount++;
                    this.isShowingAllMessages = true;
                } else {
                    await this.getMessagesAfterCreateAsync(comment, createdMessage, requestId);
                }
            } catch (error) {
                console.error(error);
                alert('無法新增訊息');
            } finally {
                this.isCreatingMessage = false;
            }
        },
        /**
         * Toggles the agree status for a message.
         * @param {Object} message - The message object to agree/disagree with.
         */
        async updateMessageAgreeAsync(message) {
            // Optimistic update
            const originalAgreed = message.isAgreedByCurrentUser;
            const originalCount = message.agreesCount;

            message.isAgreedByCurrentUser = !originalAgreed;
            message.agreesCount += originalAgreed ? -1 : 1;

            try {
                const response = await fetch(`/api/v1/messages/${message.messageID}/agree`, { method: 'POST', headers: getCsrfHeaders() });
                if (!response.ok) {
                    alert(response.status === 401 ? '請先登入' : await getErrorMessageAsync(response, '目前不能按讚，請重新整理後再試。'));
                    throw new Error(`Failed to toggle agree: ${response.status}`);
                }
                const data = await response.json();
                // Update count with server's response
                message.agreesCount = data.agreesCount;

                // Show toasts for achievements
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }
            } catch (error) {
                console.error(error);
                // Revert UI on error
                message.isAgreedByCurrentUser = originalAgreed;
                message.agreesCount = originalCount;
            }
        },
        /**
         * Deletes a message after confirmation.
         * @param {Object} message - The message object to delete.
         */
        async deleteMessageAsync(message) {
            if (!confirm('確定要刪除這則訊息嗎？')) return;

            // Optimistic update
            const comment = this.currentCommentForMessages;
            const requestId = this.messagesRequestId;
            this.messages = this.messages.filter(m => m.messageID !== message.messageID);
            comment.messagesCount--;
            // 刪除失敗時放回原本的位置；已經換成別的評論時只還原則數
            const restore = () => {
                comment.messagesCount++;
                if (requestId === this.messagesRequestId) {
                    this.mergeMessages([message]);
                }
            };

            try {
                const response = await fetch(`/api/v1/messages/${message.messageID}`, { method: 'DELETE', headers: getCsrfHeaders() });
                if (response.status === 401 || response.status === 403) {
                    alert('您沒有權限刪除此訊息');
                    restore();
                    return;
                }
                if (response.status === 400 || response.status === 429) {
                    alert(await getErrorMessageAsync(response, '刪除失敗，請重試'));
                    restore();
                    return;
                }
                if (!response.ok) throw new Error('Failed to delete message');
                if (message.isAnka && this.currentAnka) {
                    this.currentAnka.count--;
                    this.currentAnka.hasCurrentUserAnka = false;
                    notifyAnkaChanged();
                }
            } catch (error) {
                console.error(error);
                alert('刪除失敗，請重試');
                restore();
                return;
            }

            // 載入的都刪掉了，但前後還有：重新載入最新的一段
            const { earlierCount, laterCount } = this.messagePaging;
            if (requestId === this.messagesRequestId && this.messages.length === 0 && earlierCount + laterCount > 0) {
                await this.getMessagesAsync(comment);
            }
        },
        /**
         * Toggles the editing state for a message.
         * @param {Object} message - The message object to edit.
         */
        toggleMessageEdit(message) {
            if (!message.isEditing) {
                message.editableContent = message.content;
            }
            message.isEditing = !message.isEditing;
        },
        /**
         * Cancels editing a message.
         * @param {Object} message - The message object being edited.
         */
        cancelMessageEdit(message) {
            message.isEditing = false;
            message.editableContent = '';
        },
        /**
         * Saves the edited message content. 沒有存成時留在編輯模式，使用者打的內容不會不見
         * @param {Object} message - The message object to save.
         */
        async updateMessageAsync(message) {
            if (!message.editableContent.trim()) {
                alert('訊息內容不能為空');
                return;
            }

            const originalContent = message.content;
            message.content = message.editableContent; // Optimistic update

            try {
                const response = await fetch(`/api/v1/messages/${message.messageID}`, {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({ content: message.editableContent })
                });

                if (response.status === 401 || response.status === 403) {
                    alert(await getErrorMessageAsync(response, '您沒有權限編輯此訊息'));
                    message.content = originalContent; // Revert
                    return;
                }
                if ([400, 413, 429].includes(response.status)) {
                    alert(await getErrorMessageAsync(response, '儲存失敗，請重試'));
                    message.content = originalContent;
                    return;
                }

                if (!response.ok) throw new Error('Failed to save message');

                const updatedMessage = await response.json();
                // Update local message with server response
                const index = this.messages.findIndex(m => m.messageID === updatedMessage.messageID);
                if (index !== -1) {
                    this.messages[index] = { ...this.messages[index], ...updatedMessage, isEditing: false, editableContent: '' };
                }
            } catch (error) {
                console.error(error);
                alert('儲存失敗，請重試');
                message.content = originalContent; // Revert
            }
        },
        /**
         * Toggles the agree status for a comment.
         * @param {Object} comment - The comment object to agree/disagree with.
         */
        async updateCommentAgreeAsync(comment) {
            const originalAgreesCount = comment.agreesCount;
            const originalIsAgreed = comment.isAgreedByCurrentUser;
            comment.isAgreedByCurrentUser = !originalIsAgreed;
            comment.agreesCount += originalIsAgreed ? -1 : 1;

            try {
                const response = await fetch(`/api/v1/comments/${comment.commentID}/agree`, { method: 'POST', headers: getCsrfHeaders() });
                if (!response.ok) {
                    alert(response.status === 401 ? '請先登入才能按讚。' : await getErrorMessageAsync(response, '目前不能按讚，請重新整理後再試。'));
                    throw new Error(`Failed to toggle agree: ${response.status}`);
                }
                const data = await response.json();
                comment.agreesCount = data.agreesCount;

                // Show toasts for achievements
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }
            } catch (error) {
                console.error(error);
                comment.agreesCount = originalAgreesCount;
                comment.isAgreedByCurrentUser = originalIsAgreed;
            }
        },
        /**
         * Deletes a comment after confirmation.
         * @param {Object} comment - The comment object to delete.
         */
        async deleteCommentAsync(comment) {
            if (!confirm('確定要刪除這則評論嗎？')) return;
            const originalComments = [...this.comments];
            this.comments = this.comments.filter(c => c.commentID !== comment.commentID);
            try {
                const response = await fetch(`/api/v1/comments/${comment.commentID}`, { method: 'DELETE', headers: getCsrfHeaders() });
                if (response.status === 401) {
                    alert('請先登入才能刪除評論。');
                    throw new Error('Unauthorized');
                }
                if (response.status === 400 || response.status === 429) {
                    alert(await getErrorMessageAsync(response, '無法刪除評論。'));
                    throw new Error(`Failed to delete comment: ${response.status}`);
                }
                if (!response.ok) throw new Error('Failed to delete comment');
                if (comment.anka || comment.profileID === this.ownerId) {
                    notifyAnkaChanged();
                }
            } catch (error) {
                console.error(error);
                this.comments = originalComments;
            }
        },
        /**
         * Toggles the blocked status of a comment.
         * @param {Object} comment - The comment object to block/unblock.
         */
        async updateCommentBlockAsync(comment) {
            const originalIsBlocked = comment.isBlocked;
            comment.isBlocked = !comment.isBlocked;
            try {
                const response = await fetch(`/api/v1/comments/${comment.commentID}/block`, { method: 'POST', headers: getCsrfHeaders() });
                if (response.status === 401 || response.status === 403) {
                    alert('您沒有權限執行此操作。');
                    throw new Error('Unauthorized');
                }
                if (response.status === 429) {
                    alert(await getErrorMessageAsync(response, '操作太頻繁，請稍後再試。'));
                }
                if (!response.ok) throw new Error(`Failed to toggle block: ${response.status}`);
                const data = await response.json();
                comment.isBlocked = data.isBlocked;
                // 只有作者的評論會有安價與投票，封鎖後都不列出；安價與投票列表也會收到這個事件
                if (comment.profileID === this.ownerId) {
                    notifyVotingsChanged(EVENT_SOURCE);
                }
            } catch (error) {
                console.error(error);
                comment.isBlocked = originalIsBlocked;
            }
        },
        /**
         * Toggles the editing state for a comment.
         * @param {Object} comment - The comment object to edit.
         */
        toggleCommentEdit(comment) {
            comment.isEditing = !comment.isEditing;
            if (comment.isEditing) {
                // Entering edit mode
                this.$nextTick(() => {
                    createClassicEditorAsync(
                        el.querySelector(`#editor-${comment.commentID}`),
                        this.getEditorOptions(el.querySelector(`#word-count-${comment.commentID}`)))
                        .then(editor => {
                            this.inlineEditors[comment.commentID] = markRaw(editor);
                            editor.setData(comment.content);
                        })
                        .catch(error => {
                            console.error(`Error creating inline editor for comment ${comment.commentID}:`, error);
                        });
                });
            } else {
                // Canceling edit mode
                const editor = this.inlineEditors[comment.commentID];
                if (editor) {
                    editor.destroy();
                    delete this.inlineEditors[comment.commentID];
                }
            }
        },
        /**
         * Handles the submission of an inline comment edit. 沒有存成時不關閉編輯器，讓使用者修改後再送出
         * @param {Object} comment - The comment being edited.
         */
        async updateCommentFromInlineEditorAsync(comment) {
            const editor = this.inlineEditors[comment.commentID];
            if (!editor) return;

            const newContent = editor.data.get();
            if (!await this.updateCommentAsync(comment, newContent)) return;

            comment.isEditing = false;
            editor.destroy();
            delete this.inlineEditors[comment.commentID];
        },
        /**
         * Saves the updated content of a comment to the server.
         * @param {Object} comment - The comment object.
         * @param {string} newContent - The new HTML content.
         * @returns {Promise<boolean>} 是否存成
         */
        async updateCommentAsync(comment, newContent) {
            const originalContent = comment.content;
            comment.content = newContent;
            // 連線中斷時沒有回應，用這個說明
            let errorMessage = '無法儲存評論，請重試。';
            try {
                const response = await fetch(`/api/v1/comments/${comment.commentID}`, {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({ content: newContent })
                });
                if (!response.ok) {
                    errorMessage = response.status === 401 ? '請先登入才能編輯評論。' : await getErrorMessageAsync(response, errorMessage);
                    throw new Error(`Failed to save comment: ${response.status}`);
                }
                if (comment.anka) {
                    notifyAnkaChanged();
                }

                const data = await response.json();

                // Show toasts for achievements
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }
                return true;
            } catch (error) {
                console.error(error);
                comment.content = originalContent;
                alert(errorMessage);
                return false;
            }
        },
        /**
         * Changes the current page of comments.
         * @param {number} page - The page number to navigate to.
         */
        async changePage(page) {
            if (page < 1 || page > this.pagination.totalPages) return;
            await this.getCommentsAsync(page);

            this.$nextTick(() => {
                this.$refs.head?.scrollIntoView({ behavior: 'smooth', block: 'center' });
            });
        },

        /**
         * Changes the sorting order and re-fetches the comments.
         */
        changeSort() {
            this.getCommentsAsync(1);
        },
        /**
         * Displays global toast notifications.
         * @param {Array<Object>} toasts - An array of toast objects to display.
         */
        showToasts(toasts) {
            showGlobalToasts(toasts);
        },
    }
});

// 掛載頁面上所有評論區，每個評論區是獨立的 Vue app
document.querySelectorAll('[data-comment-section]:not([data-v-app])').forEach((el) => {
    createCommentSectionApp(el).mount(el);
});
