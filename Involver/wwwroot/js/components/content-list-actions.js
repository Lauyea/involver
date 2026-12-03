import { createApp } from 'vue';
import { sendJsonAsync } from '/js/api-client.js';

/**
 * 作品頁的「喜歡」（Issue #286）。旁邊的「加入清單」由全站共用的 content-list-dialog.js 處理。
 * 每個 [data-content-list-actions] 元素是獨立的 Vue app；未登入時按鈕導向登入頁，API 回 401 時也一樣。
 */
document.querySelectorAll('[data-content-list-actions]:not([data-v-app])').forEach((el) => {
  createApp({
    data() {
      return {
        isSignedIn: false,
        liked: false,
        likeUrl: '',
        loginUrl: '',
        isSavingLike: false,
        likeError: null,
      };
    },
    watch: {},
    computed: {},
    mounted() {
      this.isSignedIn = el.dataset.signedIn === 'true';
      this.liked = el.dataset.liked === 'true';
      this.likeUrl = el.dataset.likeUrl;
      this.loginUrl = el.dataset.loginUrl;
    },
    methods: {
      /**
       * 導向登入頁，登入後回到這一頁
       */
      redirectToLogin() {
        window.location.href = this.loginUrl;
      },

      /**
       * 切換喜歡，以伺服器回傳的狀態更新按鈕
       * @returns {Promise<void>}
       */
      async updateLikeAsync() {
        if (!this.isSignedIn) {
          this.redirectToLogin();
          return;
        }

        // 送出中不停用按鈕（停用會讓鍵盤焦點掉到 body），改成忽略重複的點擊
        if (this.isSavingLike) {
          return;
        }

        this.isSavingLike = true;
        this.likeError = null;
        try {
          const response = await sendJsonAsync(this.likeUrl, this.liked ? 'DELETE' : 'PUT');
          const result = await response.json();
          this.liked = result.liked;
        } catch (error) {
          // sendJsonAsync 失敗時的訊息含狀態碼
          if (error.message.endsWith(' 401')) {
            this.redirectToLogin();
            return;
          }
          this.likeError = '操作失敗，請稍後再試';
        } finally {
          this.isSavingLike = false;
        }
      },
    },
  }).mount(el);
});
