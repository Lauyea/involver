import { createApp } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';
import { VOTING_TEMPLATES, findVotingTemplate, getTemplateDeadline } from '/js/components/voting-templates.js';

/** 未登入時選好的選項，登入回來後還原用（sessionStorage 的 key） */
const PENDING_VOTE_KEY = 'pendingVote';

const app = createApp({
    data() {
        return {
            votings: [],
            isLoading: true,
            error: null,
            selectedOptions: {},
            voteSettings: {},
            castingVotings: {}, // 投票請求進行中的 votingID，用來防止連點
            newVoting: {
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
            },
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
    async mounted() {
        const el = document.getElementById('voting-app');
        this.episodeId = parseInt(el.dataset.episodeId, 10);
        this.isProfessional = el.dataset.isProfessional === 'true';
        this.isAuthenticated = el.dataset.isAuthenticated === 'true';
        this.returnPath = el.dataset.returnPath;
        this.loginUrl = el.dataset.loginUrl;
        this.registerUrl = el.dataset.registerUrl;
        this.novelTitle = el.dataset.novelTitle || '';
        this.episodeTitle = el.dataset.episodeTitle || '';
        this.maxTitleLength = parseInt(el.dataset.maxTitleLength, 10) || this.maxTitleLength;
        this.maxOptionLength = parseInt(el.dataset.maxOptionLength, 10) || this.maxOptionLength;
        this.bindShareModalEvents();
        await this.fetchVotingsAsync();
        this.restorePendingVote();
        this.scrollToLinkedVoting();
    },
    watch: {
        votings(newVotings) {
            this.$nextTick(() => {
                newVotings.forEach(voting => {
                    // Initialize vote settings for each new voting
                    if (!this.voteSettings[voting.votingID]) {
                        this.voteSettings[voting.votingID] = {
                            isVirtual: true, // Default to virtual
                            value: voting.threshold // Default to minimum price
                        };
                    }

                    if (voting.limit === 0 && voting.deadLine && !voting.end) {
                        this.countDown(voting.deadLine, `CountDownID${voting.votingID}`);
                    }
                });
            });
        }
    },
    computed: {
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
        countDown(countDownTime, id) {
            const countDownDate = new Date(countDownTime).getTime();

            const x = setInterval(() => {
                const now = new Date().getTime();
                const distance = countDownDate - now;

                const days = Math.floor(distance / (1000 * 60 * 60 * 24));
                const hours = Math.floor((distance % (1000 * 60 * 60 * 24)) / (1000 * 60 * 60));
                const minutes = Math.floor((distance % (1000 * 60 * 60)) / (1000 * 60));
                const seconds = Math.floor((distance % (1000 * 60)) / 1000);

                const element = document.getElementById(id);
                if (element) {
                    if (distance < 0) {
                        clearInterval(x);
                        element.innerHTML = '投票已截止';
                        // Optionally, find the voting and set end = true
                        const voting = this.votings.find(v => `CountDownID${v.votingID}` === id);
                        if(voting) {
                            voting.end = true;
                        }
                    } else {
                        element.innerHTML = `剩餘: ${days}天 ${hours}時 ${minutes}分 ${seconds}秒 `;
                    }
                }
            }, 1000);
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

                    this.fetchVotingsAsync(); // Refresh UI
                } else if (response.status === 401) {
                    // 頁面開著的時候登入過期
                    this.isAuthenticated = false;
                    this.showLoginPrompt(votingId);
                } else {
                    const errorData = await response.text();
                    alert(`投票失敗: ${errorData}`);
                }
            } catch (err) {
                this.error = err.message;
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
                ...this.newVoting,
                // 範本的 placeholder 只是表單提示，不送出
                options: this.newVoting.options.map(({ content }) => ({ content }))
            };

            if (payload.deadLine === '') {
                payload.deadLine = null;
            }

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

                    const modalEl = document.getElementById('createVotingModal');
                    const modal = bootstrap.Modal.getInstance(modalEl); // 這裡可以用 getInstance 因為已經打開了
                    if (modal) {
                        modal.hide();
                    }

                    this.fetchVotingsAsync();
                }
                else if (response.status === 401) {
                    alert('請先登入，才能建立投票。');
                    window.location.href = '/Identity/Account/Login';
                } else {
                    const errorText = await response.text();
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
                this.error = err.message;
                console.error(err);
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
         * 網址帶 #voting-{id} 時（作品頁的投票卡、登入後回來），投票載入完才捲到那一場；瀏覽器載入時元素還不存在。
         * html 設了 scroll-behavior: smooth，平滑捲動會被頁面載入時的其他捲動打斷，所以用 instant，並等頁面載入完成
         */
        scrollToLinkedVoting() {
            const match = /^#voting-(\d+)$/.exec(window.location.hash);
            if (!match) {
                return;
            }

            const scroll = () => document.getElementById(`voting-${match[1]}`)?.scrollIntoView({ behavior: 'instant', block: 'start' });
            this.$nextTick(() => {
                if (document.readyState === 'complete') {
                    scroll();
                } else {
                    window.addEventListener('load', scroll, { once: true });
                }
            });
        },
        /**
         * 開啟這場投票的分享 modal，依目前的情勢產生預設的分享文字
         * @param {Object} voting - 投票
         */
        openShareModal(voting) {
            this.shareVotingId = voting.votingID;
            this.shareText = this.buildShareText(voting);
            this.shareError = '';
            this.shareStatusVotingId = null;
            bootstrap.Modal.getOrCreateInstance(document.getElementById('shareVotingModal')).show();
        },
        /**
         * 分享 modal 的焦點：開啟後移到分享文字；關閉後回到那場投票的分享按鈕（用程式開的 modal，Bootstrap 不會自己還原焦點）
         */
        bindShareModalEvents() {
            const modalEl = document.getElementById('shareVotingModal');
            modalEl.addEventListener('shown.bs.modal', () => document.getElementById('voting-share-text')?.focus());
            modalEl.addEventListener('hidden.bs.modal', () => {
                document.querySelector(`#voting-${this.shareVotingId} .voting-card__share`)?.focus();
                this.shareVotingId = null;
                this.shareText = '';
                this.shareError = '';
            });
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
            if (voting.limit === 0 && voting.deadLine) {
                const hours = Math.floor((new Date(voting.deadLine).getTime() - Date.now()) / (1000 * 60 * 60));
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
                bootstrap.Modal.getInstance(document.getElementById('shareVotingModal'))?.hide();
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
        showCreateVotingModal() {
            this.selectedTemplateKey = ''; // 每次打開都從「不套用」開始，才能再選同一個範本
            if (!this.isProfessional) {
                this.newVoting.policy = 0; // Force policy to Equality for non-pro users
            }

            const modalEl = document.getElementById('createVotingModal');
            const modal = bootstrap.Modal.getOrCreateInstance(modalEl);
            modal.show();
        },
        async fetchVotingsAsync() {
            this.isLoading = true;
            this.error = null;
            try {
                const response = await fetch(`/api/v1/votings/ByEpisode/${this.episodeId}`);
                if (response.ok) {
                    const data = await response.json();
                    this.votings = data;

                    // 同步建立 voteSettings，避免 undefined
                    data.forEach(voting => {
                        if (!this.voteSettings[voting.votingID]) {
                            this.voteSettings[voting.votingID] = {
                                isVirtual: true,
                                value: voting.threshold
                            };
                        }
                    });
                } else {
                    throw new Error('Failed to fetch votings');
                }
            } catch (err) {
                this.error = err.message;
                console.error(err);
            } finally {
                this.isLoading = false;
            }
        }
    }
});

app.mount('#voting-app');
