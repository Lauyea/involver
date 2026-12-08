import { createApp } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';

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
            episodeId: null,
            isProfessional: false,
            isAuthenticated: false,
            returnPath: '',
            loginUrl: '',
            registerUrl: '',
            loginPromptVotingId: null // 顯示登入引導的投票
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
        async createVotingAsync() {
            const validOptions = this.newVoting.options.filter(opt => opt.content.trim() !== '');

            if (validOptions.length < 2) {
                alert('At least two voting options are required.');
                return;
            }

            for (const opt of validOptions) {
                if (opt.content.trim().length < 2) {
                    alert('Option content must be at least 2 characters long.');
                    return;
                }
            }

            const payload = {
                episodeId: this.episodeId,
                ...this.newVoting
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
                        let errorMessage = 'Please correct the following errors:\n';
                        for (const key in errorData.errors) {
                            errorMessage += `- ${errorData.errors[key].join('\n- ')}\n`;
                        }
                        alert(errorMessage);
                    } catch (e) {
                        // Handle simple string errors
                        alert(`Error: ${errorText}`);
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
