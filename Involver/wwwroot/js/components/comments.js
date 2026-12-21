import { createApp, markRaw } from 'vue';
import { getCsrfHeaders } from '/js/api-client.js';
import { checkDiceSyntax } from '/js/dice-syntax.js';

/** 介面擲骰的次數上限（DiceHelper.MaxUiRollTimes） */
const MAX_UI_ROLL_TIMES = 12;

/** 介面擲骰的面數上限（DiceHelper.MaxUiDiceSides） */
const MAX_UI_DICE_SIDES = 999;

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
            inlineEditors: {}, // For inline editing, keyed by commentID
            newCommentDice: {
                rollTimes: 0,
                diceSides: 0
            },
            /** @type {Array<{text: string, hint: string}>} - 送出前找到的疑似寫錯的擲骰指令；有值時顯示提醒（Issue #301） */
            diceSyntaxIssues: [],
            maxLength: 10000, // Add maxLength with a default value
            /** @type {Array<Object>} - The list of messages for the currently active comment. */
            messages: [],
            /** @type {Object|null} - The comment object whose messages are currently being viewed or added to. */
            currentCommentForMessages: null,
            /** @type {boolean} - Flag to indicate if messages are currently being loaded from the API. */
            isLoadingMessages: false,
            /** @type {string} - The content of the new message being typed in the modal form. */
            newMessageContent: ''
        };
    },
    watch: {
        authorOnly(newValue, oldValue) {
            if (newValue !== oldValue) {
                this.getCommentsAsync(1);
            }
        }
    },
    computed: {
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
    mounted() {
        this.from = el.dataset.from;
        this.fromID = parseInt(el.dataset.fromId, 10);
        this.ownerId = el.dataset.ownerId;
        this.isOrderFixed = el.dataset.isOrderFixed === 'true';
        this.maxLength = parseInt(el.dataset.maxLength, 10) || 10000; // Read maxLength from data attribute

        if (this.isOrderFixed) {
            this.sortBy = 'oldest';
        }
        
        // 通知或分享連結：#comment-123 捲動到評論，#comment-123-messages 再打開留言
        const hashMatch = /^#comment-(\d+)(-messages)?$/.exec(window.location.hash);
        const focusId = hashMatch ? parseInt(hashMatch[1], 10) : null;
        const shouldOpenMessages = Boolean(hashMatch && hashMatch[2]);

        this.getCommentsAsync(1, focusId).then(() => {
            this.$nextTick(() => {
                const hash = window.location.hash;
                if (!hash) return;

                const scrollToHash = () => {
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
                            this.getMessagesAsync(comment);
                        }
                    }
                };

                const images = el.querySelectorAll('img');
                const loadingImages = Array.from(images).filter(img => !img.complete);

                if (loadingImages.length === 0) {
                    // All images are loaded or there are no images, scroll now
                    scrollToHash();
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
                        setTimeout(scrollToHash, 100);
                    });
                }
            });
        });

        const commentModalEl = this.$refs.commentModal;
        if (commentModalEl) {
            commentModalEl.addEventListener('shown.bs.modal', () => {
                if (this.mainEditor) {
                    this.mainEditor.setData('');
                } else if (!this.isMainEditorLoading) {
                    // CKEditor 為延遲載入，下載期間再次開啟 modal 不應重複建立編輯器
                    this.isMainEditorLoading = true;
                    createClassicEditorAsync(this.$refs.commentEditor, this.getEditorOptions(this.$refs.commentWordCount))
                        .then(editor => {
                            this.mainEditor = markRaw(editor);
                        })
                        .catch(error => {
                            console.error('Error creating main CKEditor instance:', error);
                        })
                        .finally(() => {
                            this.isMainEditorLoading = false;
                        });
                }
            });
        }
    },
    methods: {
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
         * Fetches comments from the server for a given page and sorting preference.
         * @param {number} [page=1] - The page number to fetch.
         * @param {number|null} [focusId=null] - 要定位的評論 ID；有值時後端會改回傳這則評論所在的頁。
         */
        async getCommentsAsync(page = 1, focusId = null) {
            this.isLoading = true;
            try {
                const focusParam = focusId ? `&focusId=${focusId}` : '';
                const url = `/api/v1/comments?from=${this.from}&fromID=${this.fromID}&page=${page}&sortBy=${this.sortBy}&authorOnly=${this.authorOnly}&ownerId=${this.ownerId}${focusParam}`;
                const response = await fetch(url);
                if (!response.ok) throw new Error('Failed to fetch comments');

                const paginationHeader = JSON.parse(response.headers.get('X-Pagination'));
                this.pagination = {
                    currentPage: paginationHeader.PageIndex,
                    totalPages: paginationHeader.TotalPages,
                    hasNextPage: paginationHeader.HasNextPage,
                    hasPreviousPage: paginationHeader.HasPreviousPage
                };

                const data = await response.json();
                this.comments = data.map(c => ({ ...c, isEditing: false, isBlockedContentVisible: false }));
            } catch (error) {
                console.error(error);
            } finally {
                this.isLoading = false;
            }
        },
        /**
         * Shows the modal for creating a new comment.
         */
        showNewCommentModal() {
            this.newCommentDice = { rollTimes: 0, diceSides: 0 };
            this.diceSyntaxIssues = [];

            const modal = bootstrap.Modal.getOrCreateInstance(this.$refs.commentModal);
            modal.show();
        },
        /**
         * Handles the submission from the main comment editor modal.
         * 送出前檢查擲骰指令，有疑似寫錯的先顯示提醒，讓作者選回去修改或照樣送出。
         * @param {boolean} [ignoreDiceSyntax=false] - 作者選「照樣送出」時為 true，不再檢查
         */
        async createCommentFromModalAsync(ignoreDiceSyntax = false) {
            if (!this.mainEditor) return;
            const content = this.mainEditor.data.get();
            if (!content) {
                alert('內容不能為空。');
                return;
            }

            // 介面擲骰的上限和伺服器的 CreateCommentDto 一致；超過時伺服器會拒絕，先在這裡提醒
            const { rollTimes = 0, diceSides = 0 } = this.newCommentDice || {};
            if (rollTimes < 0 || rollTimes > MAX_UI_ROLL_TIMES || diceSides < 0 || diceSides > MAX_UI_DICE_SIDES) {
                alert(`介面擲骰的次數最多 ${MAX_UI_ROLL_TIMES} 次、面數最多 ${MAX_UI_DICE_SIDES} 面。`);
                return;
            }

            if (!ignoreDiceSyntax) {
                const issues = checkDiceSyntax(content);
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
            await this.createCommentAsync(content);

            const modal = bootstrap.Modal.getInstance(this.$refs.commentModal); // 這裡可以用 getInstance 因為已經打開了
            if (modal) {
                modal.hide();
            }
        },
        /**
         * 骰子提醒的「回去修改」：收起提醒，游標回到編輯器。
         */
        dismissDiceSyntaxIssues() {
            this.diceSyntaxIssues = [];
            this.mainEditor?.editing.view.focus();
        },
        /**
         * Creates a new comment and adds it to the list.
         * @param {string} content - The HTML content of the comment.
         */
        async createCommentAsync(content) {
            try {
                const response = await fetch('/api/v1/comments', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({
                        content: content,
                        from: this.from,
                        fromID: this.fromID,
                        rollTimes: (this.newCommentDice && this.newCommentDice.rollTimes) || 0,
                        diceSides: (this.newCommentDice && this.newCommentDice.diceSides) || 0
                    })
                });
                if (response.status === 401) {
                    alert('請先登入才能發表評論。');
                    return;
                }
                if (!response.ok) throw new Error('Failed to add comment');

                const data = await response.json();

                // Show toasts
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }

                // Use the new total pages from the API response
                await this.getCommentsAsync(data.newTotalPages || 1);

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
            } catch (error) {
                console.error(error);
            }
        },
        /**
         * Opens the message modal for a specific comment and fetches its messages.
         * @param {Object} comment - The comment object to show messages for.
         */
        async getMessagesAsync(comment) {
            this.currentCommentForMessages = comment;
            this.isLoadingMessages = true;
            this.messages = [];

            const modal = bootstrap.Modal.getOrCreateInstance(this.$refs.messageModal);
            modal.show();

            try {
                const response = await fetch(`/api/v1/messages/ByComment/${comment.commentID}`);
                if (!response.ok) throw new Error('Failed to fetch messages');
                const messagesData = await response.json();
                // Add client-side state properties to each message
                this.messages = messagesData.map(m => ({ ...m, isEditing: false, editableContent: '' }));
            } catch (error) {
                console.error(error);
                alert('無法載入訊息');
            } finally {
                this.isLoadingMessages = false;
            }
        },
        /**
         * Submits a new message for the current comment.
         */
        async createNewMessageAsync() {
            if (!this.newMessageContent.trim()) {
                alert('訊息內容不能為空');
                return;
            }
            try {
                const response = await fetch('/api/v1/messages', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({
                        commentId: this.currentCommentForMessages.commentID,
                        content: this.newMessageContent
                    })
                });

                if (response.status === 401 || response.status === 403) {
                    alert('請先登入或確認您有權限發言');
                    return;
                }
                if (!response.ok) throw new Error('Failed to submit message');

                const createdMessage = await response.json();
                // Add client-side state to the new message
                this.messages.push({ ...createdMessage, isEditing: false, editableContent: '' });
                this.newMessageContent = '';
                // Update the count on the comment object
                this.currentCommentForMessages.messagesCount++;
            } catch (error) {
                console.error(error);
                alert('無法新增訊息');
            }
        },
        /**
         * Toggles the agree status for a message.
         * @param {Object} message - The message object to agree/disagree with.
         */
        async updateMessageAgreeAsync(message) {
            // Optimistic update
            const originalAgreed = message.isAgreedByCurrentUser;
            const originalCount = message.agrees.length;

            message.isAgreedByCurrentUser = !originalAgreed;
            message.agrees.length += originalAgreed ? -1 : 1;

            try {
                const response = await fetch(`/api/v1/messages/${message.messageID}/agree`, { method: 'POST', headers: getCsrfHeaders() });
                if (response.status === 401 || response.status === 403) {
                    alert('請先登入');
                    // Revert UI
                    message.isAgreedByCurrentUser = originalAgreed;
                    message.agrees.length = originalCount;
                    return;
                }
                if (!response.ok) throw new Error('Failed to toggle agree');
                const data = await response.json();
                // Update count with server's response
                message.agrees.length = data.agreesCount;

                // Show toasts for achievements
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }
            } catch (error) {
                console.error(error);
                // Revert UI on error
                message.isAgreedByCurrentUser = originalAgreed;
                message.agrees.length = originalCount;
            }
        },
        /**
         * Deletes a message after confirmation.
         * @param {Object} message - The message object to delete.
         */
        async deleteMessageAsync(message) {
            if (!confirm('確定要刪除這則訊息嗎？')) return;

            const originalMessages = [...this.messages];
            const messageIndex = this.messages.findIndex(m => m.messageID === message.messageID);
            if (messageIndex === -1) return; // Should not happen

            // Optimistic update
            this.messages.splice(messageIndex, 1);
            this.currentCommentForMessages.messagesCount--;

            try {
                const response = await fetch(`/api/v1/messages/${message.messageID}`, { method: 'DELETE', headers: getCsrfHeaders() });
                if (response.status === 401 || response.status === 403) {
                    alert('您沒有權限刪除此訊息');
                    this.messages.splice(messageIndex, 0, message); // Re-add the message
                    this.currentCommentForMessages.messagesCount++;
                    return;
                }
                if (!response.ok) throw new Error('Failed to delete message');
            } catch (error) {
                console.error(error);
                alert('刪除失敗，請重試');
                this.messages.splice(messageIndex, 0, message); // Re-add the message
                this.currentCommentForMessages.messagesCount++;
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
         * Saves the edited message content.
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
                    alert('您沒有權限編輯此訊息');
                    message.content = originalContent; // Revert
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
            } finally {
                message.isEditing = false;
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
                if (response.status === 401) {
                    alert('請先登入才能按讚。');
                    throw new Error('Unauthorized');
                }
                if (!response.ok) throw new Error('Failed to toggle agree');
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
                if (!response.ok) throw new Error('Failed to delete comment');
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
                if (!response.ok) throw new Error('Failed to toggle block');
                const data = await response.json();
                comment.isBlocked = data.isBlocked;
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
         * Handles the submission of an inline comment edit.
         * @param {Object} comment - The comment being edited.
         */
        async updateCommentFromInlineEditorAsync(comment) {
            const editor = this.inlineEditors[comment.commentID];
            if (!editor) return;

            const newContent = editor.data.get();
            await this.updateCommentAsync(comment, newContent);

            comment.isEditing = false;
            editor.destroy();
            delete this.inlineEditors[comment.commentID];
        },
        /**
         * Saves the updated content of a comment to the server.
         * @param {Object} comment - The comment object.
         * @param {string} newContent - The new HTML content.
         */
        async updateCommentAsync(comment, newContent) {
            const originalContent = comment.content;
            comment.content = newContent;
            try {
                const response = await fetch(`/api/v1/comments/${comment.commentID}`, {
                    method: 'PUT',
                    headers: { 'Content-Type': 'application/json', ...getCsrfHeaders() },
                    body: JSON.stringify({ content: newContent })
                });
                if (response.status === 401) {
                    alert('請先登入才能編輯評論。');
                    throw new Error('Unauthorized');
                }
                if (response.status === 403) {
                    alert('編輯失敗。');
                    throw new Error('Forbid');
                }
                if (!response.ok) throw new Error('Failed to save comment');

                const data = await response.json();

                // Show toasts for achievements
                if (data.toasts && data.toasts.length > 0) {
                    this.showToasts(data.toasts);
                }
            } catch (error) {
                console.error(error);
                comment.content = originalContent;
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
