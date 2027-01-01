import { createApp } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';
import { createCountdownTimer, getCountdownEnd, getCountdownText } from '/js/countdown.js';
import { hideModalAsync } from '/js/modal.js';
import { CREATE_VOTING_EVENT, OPEN_VOTING_EVENT, VOTINGS_CHANGED_EVENT, notifyVotingsChanged } from '/js/voting-events.js';
import { VOTING_TEMPLATES, findVotingTemplate, getTemplateDeadline } from '/js/components/voting-templates.js';

/** 未登入時選好的選項，登入回來後還原用（sessionStorage 的 key） */
const PENDING_VOTE_KEY = 'pendingVote';

/** 這個程式發出投票事件時的來源名稱 */
const EVENT_SOURCE = 'voting';

/** 投票元件的根元素。用 data 屬性找，使用者內容（正文、評論）不能帶 data 屬性，不會找錯元素 */
const rootElement = document.querySelector('[data-voting-app]');

/**
 * 從失敗的回應內容取出說明：{ error } 用裡面的文字（例如帳號被封鎖），其他照原樣
 * @param {string} text - 回應內容
 * @returns {string} 給使用者看的說明
 */
const getErrorText = (text) => {
    try {
        return JSON.parse(text)?.error || text;
    } catch {
        return text;
    }
};

/**
 * 空白的新增投票表單
 * @returns {Object} 表單內容
 */
const createEmptyVoting = () => ({
    title: '',
    policy: 0,
    limit: 0,
    threshold: 0,
    numberLimit: null,
    coinLimit: null,
    deadLine: '',
    options: [
        { content: '' },
        { content: '' },
        { content: '' }
    ]
});

const app = createApp({
    data() {
        return {
            votings: [], // 這一章的投票，章節投票與評論投票（有 commentID）都在這裡
            isLoading: true,
            hasLoadError: false, // 最近一次載入失敗
            requestId: 0, // 最近一次載入的編號：連續載入時只採用最後一次的回應
            now: Date.now(), // 倒數用的現在時間（毫秒時間戳記），有開放中的限時投票時每秒更新
            hasEpisodeVoting: false, // 頁面載入時這一章就有章節投票，載入完成前先顯示投票區
            dialogVotingId: null, // 投票對話框裡的投票
            selectedOptions: {},
            voteSettings: {},
            castingVotings: {}, // 投票請求進行中的 votingID，用來防止連點
            newVoting: createEmptyVoting(),
            newVotingCommentId: null, // 新增的投票要放在哪一則評論；章節投票為 null
            isCreating: false, // 新增投票送出中，避免連點建立兩場
            votingTemplates: VOTING_TEMPLATES, // 建立投票時可以套用的範本（Issue #301）
            selectedTemplateKey: '', // 建立投票表單選的範本；空字串表示沒有套用
            episodeId: null,
            isProfessional: false,
            isAuthenticated: false,
            returnPath: '',
            loginUrl: '',
            registerUrl: '',
            loginPromptVotingId: null, // 顯示登入引導的投票
            novelTitle: '',
            episodeTitle: '',
            maxTitleLength: 20, // 投票標題的字數上限（Parameters.SmallContentLength），由 data-max-title-length 帶入
            maxOptionLength: 60, // 投票選項的字數上限（Parameters.VotingOptionContentLength），由 data-max-option-length 帶入
            shareVotingId: null, // 分享 modal 正在分享的投票
            shareText: '', // 分享文字，讀者可以修改
            shareError: '', // 分享 modal 裡的錯誤訊息
            isSharing: false,
            shareStatusVotingId: null, // 顯示分享結果訊息的投票
            shareStatus: ''
        };
    },
    created() {
        this.dialogTrigger = null; // 打開投票對話框的按鈕，關閉後焦點回到這裡
        this.createTrigger = null; // 打開新增投票的按鈕
        this.isSwitchingDialog = false; // 投票對話框是為了打開分享或跳到評論而關閉，先不還原焦點
        this.isSharingFromDialog = false; // 分享是從投票對話框打開的，關閉後要回到投票
        this.countdownTimer = createCountdownTimer(() => this.updateCountdown());
    },
    async mounted() {
        const el = rootElement;
        this.episodeId = parseInt(el.dataset.episodeId, 10);
        this.isProfessional = el.dataset.isProfessional === 'true';
        this.isAuthenticated = el.dataset.isAuthenticated === 'true';
        this.hasEpisodeVoting = el.dataset.hasEpisodeVoting === 'true';
        this.returnPath = el.dataset.returnPath;
        this.loginUrl = el.dataset.loginUrl;
        this.registerUrl = el.dataset.registerUrl;
        this.novelTitle = el.dataset.novelTitle || '';
        this.episodeTitle = el.dataset.episodeTitle || '';
        this.maxTitleLength = parseInt(el.dataset.maxTitleLength, 10) || this.maxTitleLength;
        this.maxOptionLength = parseInt(el.dataset.maxOptionLength, 10) || this.maxOptionLength;
        this.bindModalEvents();
        this.bindPageEvents();

        if (this.hasEpisodeVoting || el.dataset.hasCommentVoting === 'true') {
            await this.getVotingsAsync();
        } else {
            this.isLoading = false;
        }
        this.restorePendingVote();
        this.showLinkedVotingAsync();
    },
    watch: {
        // 全部投票共用一個計時器，沒有要倒數的投票時停掉
        hasCountdown(hasCountdown) {
            if (hasCountdown) {
                this.countdownTimer.start();
            } else {
                this.countdownTimer.stop();
            }
        }
    },
    computed: {
        /**
         * 章節投票：屬於整章，顯示在正文後面的投票區
         * @returns {Array<Object>} 投票
         */
        episodeVotings() {
            return this.votings.filter(voting => !voting.commentID);
        },
        /**
         * 要不要顯示投票區：這一章沒有章節投票時整區不顯示（Issue #426）
         * @returns {boolean} 有章節投票，或還在載入、載入失敗時為 true
         */
        isSectionVisible() {
            return this.episodeVotings.length > 0 || (this.hasEpisodeVoting && (this.isLoading || this.hasLoadError));
        },
        /**
         * 投票對話框裡的投票。用陣列是因為和投票區共用同一份卡片模板
         * @returns {Array<Object>} 一場投票；對話框沒開或還沒載入時是空陣列
         */
        dialogVotings() {
            return this.votings.filter(voting => voting.votingID === this.dialogVotingId);
        },
        /**
         * 投票對話框的標題，標明是哪一種投票
         * @returns {string} 「評論投票」「章節投票」；還沒載入時是「投票」
         */
        dialogTitle() {
            const [voting] = this.dialogVotings;
            if (!voting) return '投票';
            return voting.commentID ? '評論投票' : '章節投票';
        },
        /**
         * 投票對話框裡的投票所在的評論
         * @returns {number|null} 評論 ID；章節投票為 null
         */
        dialogCommentId() {
            return this.dialogVotings[0]?.commentID || null;
        },
        /**
         * 有沒有開放中的限時投票，有的話才需要倒數
         * @returns {boolean} 是否需要倒數
         */
        hasCountdown() {
            return this.votings.some(voting => !voting.end && voting.endsAt !== null);
        },
        /**
         * 瀏覽器是否有系統分享選單（Web Share API 不是 Baseline Widely available，沒有時改成複製文字與連結）
         * @returns {boolean} 支援時為 true
         */
        canWebShare() {
            return typeof navigator.share === 'function';
        },
        /**
         * 分享 modal 正在分享的投票
         * @returns {Object|null} 投票；modal 沒開時為 null
         */
        shareVoting() {
            return this.votings.find(v => v.votingID === this.shareVotingId) || null;
        },
        /**
         * 建立投票表單目前選的範本
         * @returns {Object|null} 範本；沒有選時為 null
         */
        selectedTemplate() {
            return findVotingTemplate(this.selectedTemplateKey) || null;
        }
    },
    methods: {
        /**
         * 綁定頁面上其他程式的事件與按鈕
         */
        bindPageEvents() {
            document.addEventListener(OPEN_VOTING_EVENT, ({ detail }) => this.showVotingDialogAsync(detail.votingId, detail.trigger));
            document.addEventListener(CREATE_VOTING_EVENT, ({ detail }) => this.showCreateVotingModal(detail.commentId, detail.trigger));
            document.addEventListener(VOTINGS_CHANGED_EVENT, ({ detail }) => {
                if (detail.source !== EVENT_SOURCE) {
                    this.getVotingsAsync();
                }
            });
            // 留在同一頁點了投票的連結，例如通知
            window.addEventListener('hashchange', () => this.showLinkedVotingAsync());
            // 章節上方工具列的「新增投票」：章節投票
            document.querySelectorAll('[data-create-voting]').forEach(button => {
                button.addEventListener('click', () => this.showCreateVotingModal(null, button));
            });
        },
        /**
         * 每秒更新倒數；時間到就先改成已截止，再重新載入（票數可能變多）
         */
        updateCountdown() {
            this.now = Date.now();
            const expired = this.votings.filter(voting => !voting.end && voting.endsAt !== null && voting.endsAt <= this.now);
            if (expired.length === 0) {
                return;
            }

            expired.forEach(voting => {
                voting.end = true;
            });
            this.getVotingsAsync();
        },
        /**
         * 限時投票的剩餘時間
         * @param {Object} voting - 投票
         * @returns {string} 例如「1天 0時 5分 0秒」
         */
        getCountdownText(voting) {
            return voting.endsAt === null ? '' : getCountdownText(voting.endsAt, this.now);
        },
        getDisplayText(voting, option) {
            return voting.policy === 1 ? `${option.totalCoins} In幣` : `${option.votesCount} 票`;
        },
        getPercent(voting, option) {
            if (voting.policy === 1) {
                const totalCoins = voting.totalCoins;
                if (totalCoins === 0) return '0';
                const ratio = (option.totalCoins / totalCoins) * 100;
                return ratio.toFixed(0);
            } else {
                const totalNumber = voting.totalNumber;
                if (totalNumber === 0) return '0';
                const ratio = (option.votesCount / totalNumber) * 100;
                return ratio.toFixed(0);
            }
        },
        async castVoteAsync(votingId) {
            if (!this.isAuthenticated) {
                this.showLoginPrompt(votingId);
                return;
            }

            if (this.castingVotings[votingId]) {
                return; // 上一次投票還在處理中，忽略重複點擊
            }

            const optionId = this.selectedOptions[votingId];
            if (!optionId) {
                alert('請選擇一個選項');
                return;
            }

            const voting = this.votings.find(v => v.votingID === votingId);
            const settings = this.voteSettings[votingId];

            let value = voting.policy === 0 ? voting.threshold : settings.value;

            if (value < voting.threshold) {
                alert(`票價至少需要 ${voting.threshold} In幣。`);
                return;
            }

            const payload = {
                votingId: votingId,
                optionId: optionId,
                value: value,
                isVirtual: settings.isVirtual
            };

            this.castingVotings[votingId] = true;

            try {
                const response = await fetch('/api/v1/votings/cast', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify(payload),
                });

                if (response.ok) {
                    const result = await response.json();

                    // Show achievement toasts
                    if (result.toasts && result.toasts.length > 0) {
                        showGlobalToasts(result.toasts);
                    }

                    // 完成任務時顯示通知，附上「查看任務」（showMissionToast 在 site.js）
                    if (result.missionMessage) {
                        showMissionToast(result.missionMessage, result.missionUrl);
                    }

                    notifyVotingsChanged(EVENT_SOURCE);
                    await this.getVotingsAsync();
                    this.focusResults(votingId);
                } else if (response.status === 401) {
                    // 頁面開著的時候登入過期
                    this.isAuthenticated = false;
                    this.showLoginPrompt(votingId);
                } else {
                    alert(`投票失敗: ${getErrorText(await response.text())}`);
                    this.getVotingsAsync(); // 可能剛截止或評論剛被封鎖，畫面換成最新的狀態
                }
            } catch (err) {
                console.error(err);
                alert(`發生錯誤: ${err.message}`);
            } finally {
                this.castingVotings[votingId] = false;
            }
        },
        /**
         * 投票標題或選項還可以輸入幾個字的提示（Issue #403）
         * @param {string} text - 目前輸入的文字
         * @param {number} maxLength - 字數上限
         * @returns {string} 例如「還可以輸入 12 字」
         */
        getRemainingTextLength(text, maxLength) {
            return `還可以輸入 ${Math.max(maxLength - (text || '').length, 0)} 字`;
        },
        async createVotingAsync() {
            if (this.isCreating) {
                return; // 上一次還在處理中，忽略重複點擊
            }

            const title = this.newVoting.title.trim();
            if (title.length < 2 || title.length > this.maxTitleLength) {
                alert(`投票標題要有 2 到 ${this.maxTitleLength} 個字。`);
                return;
            }

            const validOptions = this.newVoting.options.filter(opt => opt.content.trim() !== '');

            if (validOptions.length < 2) {
                alert('至少需要兩個選項。');
                return;
            }

            for (const opt of validOptions) {
                const length = opt.content.trim().length;
                if (length < 2 || length > this.maxOptionLength) {
                    alert(`每個選項要有 2 到 ${this.maxOptionLength} 個字。`);
                    return;
                }
            }

            const payload = {
                episodeId: this.episodeId,
                commentId: this.newVotingCommentId,
                ...this.newVoting,
                // 範本的 placeholder 只是表單提示，不送出
                options: this.newVoting.options.map(({ content }) => ({ content }))
            };

            if (payload.deadLine === '') {
                payload.deadLine = null;
            }

            this.isCreating = true;
            try {
                const response = await fetch('/api/v1/votings', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify(payload),
                });

                if (response.ok) {
                    const created = await response.json();
                    if (created.toasts && created.toasts.length > 0) {
                        showGlobalToasts(created.toasts);
                    }

                    this.newVoting = createEmptyVoting(); // 下一場投票從空白開始
                    notifyVotingsChanged(EVENT_SOURCE);
                    await Promise.all([this.getVotingsAsync(), hideModalAsync(this.$refs.createModal)]);
                    if (!created.commentID) {
                        this.scrollToVoting(created.votingID);
                    }
                }
                else if (response.status === 401) {
                    alert('請先登入，才能建立投票。');
                    const returnUrl = window.location.pathname + window.location.search;
                    window.location.href = `/Identity/Account/Login?returnUrl=${encodeURIComponent(returnUrl)}`;
                } else {
                    const errorText = getErrorText(await response.text());
                    try {
                        const errorData = JSON.parse(errorText);
                        // Handle validation errors from ModelState
                        let errorMessage = '請修正以下問題：\n';
                        for (const key in errorData.errors) {
                            errorMessage += `- ${errorData.errors[key].join('\n- ')}\n`;
                        }
                        alert(errorMessage);
                    } catch (e) {
                        // Handle simple string errors
                        alert(`建立投票失敗：${errorText}`);
                    }
                }
            } catch (err) {
                console.error(err);
                alert('建立投票失敗，請重試。');
            } finally {
                this.isCreating = false;
            }
        },
        /**
         * 未登入時按下投票：在這場投票下方顯示登入與註冊的引導，並記住已選的選項
         * @param {number} votingId - 投票 ID
         */
        showLoginPrompt(votingId) {
            this.loginPromptVotingId = votingId;
            const optionId = this.selectedOptions[votingId];
            if (optionId) {
                try {
                    sessionStorage.setItem(PENDING_VOTE_KEY, JSON.stringify({ votingId, optionId }));
                } catch {
                    // sessionStorage 不能用時（例如被封鎖），登入回來就不還原選項
                }
            }
        },
        /**
         * 組出登入或註冊頁的網址，登入後回到這場投票的位置
         * @param {string} baseUrl - 登入或註冊頁網址
         * @param {number} votingId - 投票 ID
         * @returns {string} 帶 returnUrl 的網址
         */
        getAuthUrl(baseUrl, votingId) {
            return `${baseUrl}?returnUrl=${encodeURIComponent(`${this.returnPath}#voting-${votingId}`)}`;
        },
        /**
         * 登入回來後，還原登入前選好的選項，讓讀者直接按投票
         */
        restorePendingVote() {
            if (!this.isAuthenticated) {
                return;
            }

            try {
                const saved = sessionStorage.getItem(PENDING_VOTE_KEY);
                if (!saved) {
                    return;
                }

                sessionStorage.removeItem(PENDING_VOTE_KEY);
                const { votingId, optionId } = JSON.parse(saved);
                const voting = this.votings.find(v => v.votingID === votingId);
                if (voting && !voting.voted && !voting.end && voting.options.some(o => o.normalOptionID === optionId)) {
                    this.selectedOptions[votingId] = optionId;
                }
            } catch {
                // 格式不對就忽略
            }
        },
        /**
         * 網址帶 #voting-{id} 時（通知、首頁、作品頁、分享、登入後回來）：章節投票捲過去，評論投票打開對話框（Issue #426）
         */
        async showLinkedVotingAsync() {
            const match = /^#voting-(\d+)$/.exec(window.location.hash);
            if (!match) {
                return;
            }

            const votingId = Number(match[1]);
            // 頁面開著時才新增的投票，手上還沒有
            if (!this.votings.some(v => v.votingID === votingId) && !this.hasLoadError) {
                await this.getVotingsAsync();
            }

            if (this.episodeVotings.some(v => v.votingID === votingId)) {
                this.scrollToVoting(votingId);
            } else {
                await this.showVotingDialogAsync(votingId, null);
            }
        },
        /**
         * 捲到投票區的一場投票，並把焦點移過去。
         * html 設了 scroll-behavior: smooth，平滑捲動會被頁面載入時的其他捲動打斷，所以用 instant，並等頁面載入完成
         * @param {number} votingId - 章節投票的 ID
         */
        scrollToVoting(votingId) {
            const scroll = () => {
                const card = document.getElementById(`voting-${votingId}`);
                card?.scrollIntoView({ behavior: 'instant', block: 'start' });
                card?.focus({ preventScroll: true });
            };
            this.$nextTick(() => {
                if (document.readyState === 'complete') {
                    scroll();
                } else {
                    window.addEventListener('load', scroll, { once: true });
                }
            });
        },
        /**
         * 打開投票對話框（Issue #426）。手上還沒有這場投票時，對話框先顯示載入中
         * @param {number} votingId - 投票 ID
         * @param {HTMLElement|null} trigger - 按下的按鈕，關閉後焦點回到這裡
         */
        async showVotingDialogAsync(votingId, trigger) {
            // 按上一頁回到 #voting-編號 時，留言、分享等 modal 可能還開著。Bootstrap 一次只支援一個，先關掉
            const otherModals = [...document.querySelectorAll('.modal.show')].filter(modalEl => modalEl !== this.$refs.votingModal);
            if (otherModals.length > 0) {
                this.isSharingFromDialog = false; // 分享關閉後不必再回到原本的投票
                await Promise.all(otherModals.map(modalEl => hideModalAsync(modalEl)));
            }

            this.dialogVotingId = votingId;
            this.dialogTrigger = trigger;
            bootstrap.Modal.getOrCreateInstance(this.$refs.votingModal).show();
            if (!this.votings.some(v => v.votingID === votingId)) {
                await this.getVotingsAsync();
            }
        },
        /**
         * 投完票後把焦點移到結果：「投票」按鈕已經不在畫面上，焦點會跑回頁面最上面
         * @param {number} votingId - 投票 ID
         */
        focusResults(votingId) {
            this.$nextTick(() => this.getCard(votingId)?.querySelector('.voting-card__results')?.focus());
        },
        /**
         * 目前看得到的投票卡片：對話框開著時是對話框裡的那張
         * @param {number} votingId - 投票 ID
         * @returns {HTMLElement|null} 卡片
         */
        getCard(votingId) {
            const prefix = this.dialogVotingId === votingId ? 'dialog-' : '';
            return document.getElementById(`${prefix}voting-${votingId}`);
        },
        /**
         * 從投票對話框跳到投票所在的評論。先關掉對話框再換網址，由 comments.js 載入評論所在的頁並捲過去
         * @param {MouseEvent} event - 點擊；按著 Ctrl、Cmd 或 Shift 是要開新分頁或視窗，不處理
         */
        async showDialogCommentAsync(event) {
            if (event.ctrlKey || event.metaKey || event.shiftKey) {
                return;
            }

            event.preventDefault();
            const hash = `#comment-${this.dialogCommentId}`;
            this.isSwitchingDialog = true;
            await hideModalAsync(this.$refs.votingModal);
            this.isSwitchingDialog = false;
            this.dialogVotingId = null;
            if (window.location.hash === hash) {
                window.dispatchEvent(new HashChangeEvent('hashchange'));
            } else {
                window.location.hash = hash;
            }
        },
        /**
         * 開啟這場投票的分享 modal，依目前的情勢產生預設的分享文字。從投票對話框打開時，先關掉投票
         * @param {Object} voting - 投票
         */
        async openShareModalAsync(voting) {
            this.shareVotingId = voting.votingID;
            this.shareText = this.buildShareText(voting);
            this.shareError = '';
            this.shareStatusVotingId = null;
            this.isSharingFromDialog = this.dialogVotingId !== null;
            if (this.isSharingFromDialog) {
                this.isSwitchingDialog = true;
                await hideModalAsync(this.$refs.votingModal);
                this.isSwitchingDialog = false;
            }
            bootstrap.Modal.getOrCreateInstance(this.$refs.shareModal).show();
        },
        /**
         * modal 的焦點：用程式開的 modal，Bootstrap 不會自己還原焦點
         */
        bindModalEvents() {
            const { votingModal, shareModal, createModal } = this.$refs;

            votingModal.addEventListener('hidden.bs.modal', () => {
                if (this.isSwitchingDialog) {
                    return;
                }

                const votingId = this.dialogVotingId;
                this.dialogVotingId = null;
                this.restoreFocus(this.dialogTrigger, `[data-open-voting="${votingId}"]`);
            });

            // 分享：開啟後移到分享文字；關閉後回到分享按鈕，從投票對話框打開的就先回到投票
            shareModal.addEventListener('shown.bs.modal', () => document.getElementById('voting-share-text')?.focus());
            shareModal.addEventListener('hidden.bs.modal', () => {
                const votingId = this.shareVotingId;
                this.shareVotingId = null;
                this.shareText = '';
                this.shareError = '';

                const focusShareButton = () => this.getCard(votingId)?.querySelector('.voting-card__share')?.focus();
                if (this.isSharingFromDialog) {
                    this.isSharingFromDialog = false;
                    votingModal.addEventListener('shown.bs.modal', focusShareButton, { once: true });
                    bootstrap.Modal.getOrCreateInstance(votingModal).show();
                } else {
                    focusShareButton();
                }
            });

            createModal?.addEventListener('hidden.bs.modal', () => this.restoreFocus(this.createTrigger));
        },
        /**
         * 對話框關閉後把焦點放回打開它的按鈕
         * @param {HTMLElement|null} trigger - 按下的按鈕
         * @param {string} [fallbackSelector] - 按鈕已經被重新繪製時，改找符合的元素
         */
        restoreFocus(trigger, fallbackSelector) {
            if (!trigger) {
                return; // 從網址打開的，沒有按鈕可以回去
            }

            const target = trigger.isConnected ? trigger : fallbackSelector && document.querySelector(fallbackSelector);
            target?.focus();
        },
        /**
         * 分享連結：章節頁加上來源參數 ref=share，錨點直接跳到這場投票
         * @param {Object} voting - 投票
         * @returns {string} 絕對網址
         */
        getShareUrl(voting) {
            const url = new URL(this.returnPath, window.location.origin);
            url.searchParams.set('ref', 'share');
            url.hash = `voting-${voting.votingID}`;
            return url.href;
        },
        /**
         * 產生預設的分享文字。投過票時帶上自己的選擇與目前情勢，例如「我投了 B，還差 3 票，剩 2 天」
         * @param {Object} voting - 投票
         * @returns {string} 分享文字
         */
        buildShareText(voting) {
            const source = this.novelTitle
                ? `《${this.novelTitle}》${this.episodeTitle ? ` ${this.episodeTitle}` : ''}的投票「${voting.title}」`
                : `投票「${voting.title}」`;

            if (voting.end) {
                return `${source}已經截止，來看看結果！`;
            }

            const remaining = this.getRemainingText(voting);
            const mine = voting.options.find(o => o.mine);
            if (!mine) {
                return `${source}正在進行${remaining}，一起來決定下一集！`;
            }

            return `我在${source}投了「${mine.content}」，${this.getStandingText(voting, mine)}${remaining}，快來幫忙投票！`;
        },
        /**
         * 自己的選項目前的情勢（平等投票比票數，自由投票比 In 幣）。投票是一起決定故事往哪走，不是比賽，
         * 所以不用領先／落後的說法（Issue #299）
         * @param {Object} voting - 投票
         * @param {Object} mine - 自己投的選項
         * @returns {string} 「目前最多人選」「和其他選項一樣多票」或「還差 3 票」
         */
        getStandingText(voting, mine) {
            const valueOf = option => (voting.policy === 1 ? option.totalCoins : option.votesCount);
            const unit = voting.policy === 1 ? ' In 幣' : ' 票';
            const others = voting.options.filter(o => o !== mine).map(valueOf);
            const best = others.length > 0 ? Math.max(...others) : 0;
            const diff = valueOf(mine) - best;

            if (diff > 0) {
                return '目前最多人選';
            }

            if (diff === 0) {
                return voting.policy === 1 ? '和其他選項一樣多 In 幣' : '和其他選項一樣多票';
            }

            return `還差 ${-diff}${unit}`;
        },
        /**
         * 投票還剩多少：限時投票是剩餘時間，限量是剩餘票數，限值是還差多少 In 幣
         * @param {Object} voting - 投票
         * @returns {string} 例如「，剩 2 天」；算不出來時是空字串
         */
        getRemainingText(voting) {
            if (voting.limit === 0 && voting.endsAt !== null) {
                const hours = Math.floor((voting.endsAt - Date.now()) / (1000 * 60 * 60));
                if (hours >= 24) {
                    return `，剩 ${Math.floor(hours / 24)} 天`;
                }

                return hours >= 1 ? `，剩 ${hours} 小時` : '，剩不到 1 小時';
            }

            if (voting.limit === 1 && voting.numberLimit) {
                return `，還剩 ${Math.max(voting.numberLimit - voting.totalNumber, 0)} 票`;
            }

            if (voting.limit === 2 && voting.coinLimit) {
                return `，還差 ${Math.max(voting.coinLimit - voting.totalCoins, 0)} In 幣截止`;
            }

            return '';
        },
        /**
         * 分享這場投票：支援時開啟系統分享選單，不支援或失敗時複製文字與連結；成功後記錄分享並完成每週任務
         * @param {Object} voting - 投票
         */
        async shareVotingAsync(voting) {
            const url = this.getShareUrl(voting);
            const text = this.shareText.trim();
            const data = { title: voting.title, text, url };
            let method = null;

            this.isSharing = true;
            try {
                if (this.canWebShare && (typeof navigator.canShare !== 'function' || navigator.canShare(data))) {
                    try {
                        await navigator.share(data);
                        method = 'WebShare';
                    } catch (err) {
                        if (err.name === 'AbortError') {
                            return; // 讀者關掉分享選單，不算分享
                        }
                    }
                }

                if (!method) {
                    await navigator.clipboard.writeText(text ? `${text}\n${url}` : url);
                    method = 'CopyLink';
                }

                this.showShareStatus(voting.votingID, method === 'WebShare' ? '已分享，謝謝你幫忙找人來投票！' : '已複製分享文字與連結，貼到 LINE、Discord 或社群就能分享。');
                await hideModalAsync(this.$refs.shareModal);
                await this.createShareAsync(voting.votingID, method);
            } catch (err) {
                console.error(err);
                this.shareError = '沒辦法複製，請手動選取上面的文字與連結。';
            } finally {
                this.isSharing = false;
            }
        },
        /**
         * 顯示分享結果的訊息（放在 role="status" 的區域，螢幕閱讀器會念出來）
         * @param {number} votingId - 投票 ID
         * @param {string} message - 訊息
         */
        showShareStatus(votingId, message) {
            this.shareStatusVotingId = votingId;
            this.shareStatus = message;
        },
        /**
         * 記錄分享；會員完成每週任務時顯示通知。記錄失敗不影響已經完成的分享
         * @param {number} votingId - 投票 ID
         * @param {string} method - 分享方式：WebShare 或 CopyLink
         */
        async createShareAsync(votingId, method) {
            try {
                const response = await fetch('/api/shares', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({ contentType: 'Episode', contentId: this.episodeId, votingId, method })
                });
                if (!response.ok) {
                    return;
                }

                const result = await response.json();
                if (result.missionMessage) {
                    showMissionToast(result.missionMessage, result.missionUrl);
                }
            } catch (err) {
                console.error('Failed to track share.', err);
            }
        },
        /**
         * 套用選的投票範本：填好標題、策略、限制、票價、期限與選項，覆寫表單目前的內容。作者之後仍可修改。
         */
        applyVotingTemplate() {
            const template = this.selectedTemplate;
            if (!template) {
                return;
            }

            this.newVoting = {
                ...this.newVoting,
                title: template.title,
                policy: template.policy,
                limit: template.limit,
                threshold: template.threshold,
                numberLimit: null,
                coinLimit: null,
                deadLine: getTemplateDeadline(),
                options: template.options.map(option => ({ ...option }))
            };
        },
        addOption() {
            if (this.newVoting.options.length < 5) {
                this.newVoting.options.push({ content: '' });
            }
        },
        removeOption() {
            if (this.newVoting.options.length > 2) {
                this.newVoting.options.pop();
            }
        },
        /**
         * 打開新增投票的對話框，只有作者的頁面上有
         * @param {number|null} commentId - 投票要放在哪一則評論；章節投票為 null
         * @param {HTMLElement|null} trigger - 按下的按鈕，關閉後焦點回到這裡
         */
        showCreateVotingModal(commentId, trigger) {
            if (!this.$refs.createModal) {
                return;
            }

            this.newVotingCommentId = commentId;
            this.createTrigger = trigger;
            this.selectedTemplateKey = ''; // 每次打開都從「不套用」開始，才能再選同一個範本
            if (!this.isProfessional) {
                this.newVoting.policy = 0; // Force policy to Equality for non-pro users
            }

            bootstrap.Modal.getOrCreateInstance(this.$refs.createModal).show();
        },
        /**
         * 載入這一章的投票。失敗時保留手上的投票，不打擾讀者
         */
        async getVotingsAsync() {
            const requestId = ++this.requestId;
            this.isLoading = true;
            try {
                const response = await fetch(`/api/v1/votings/ByEpisode/${this.episodeId}`);
                if (!response.ok) {
                    throw new Error(`Failed to fetch votings: ${response.status}`);
                }

                const votings = await response.json();
                if (requestId !== this.requestId) {
                    return;
                }

                // 票價與幣別的預設值要先建立，卡片才不會讀到 undefined
                votings.forEach(voting => {
                    this.voteSettings[voting.votingID] ??= { isVirtual: true, value: voting.threshold };
                });
                this.now = Date.now();
                this.votings = votings.map(voting => ({
                    ...voting,
                    endsAt: voting.remainingMilliseconds === null ? null : getCountdownEnd(voting.remainingMilliseconds)
                }));
                this.hasLoadError = false;
                this.updateVotingLink();
            } catch (err) {
                console.error(err);
                if (requestId === this.requestId) {
                    this.hasLoadError = true;
                }
            } finally {
                if (requestId === this.requestId) {
                    this.isLoading = false;
                }
            }
        },
        /**
         * 更新章節上方工具列的「前往投票」：有投票才顯示。有章節投票時到投票區，只有評論投票時到安價與投票列表
         */
        updateVotingLink() {
            document.querySelectorAll('[data-voting-link]').forEach(link => {
                link.hidden = this.votings.length === 0;
                link.href = this.episodeVotings.length > 0 ? '#voting-app' : '#episode-rounds';
            });
        }
    }
});

app.mount(rootElement);
