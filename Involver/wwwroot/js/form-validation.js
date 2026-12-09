document.addEventListener('DOMContentLoaded', function () {
    // Helper: 當使用 programmatic submit() 時，瀏覽器不會自動送出被點擊的 button 的 name/value。
    // 因此在 submit 前，若按鈕有 name 屬性，建立隱藏欄位以保留該值。
    function appendClickedButtonValue(button, form) {
        try {
            if (!button || !form) return;
            const name = button.getAttribute('name');
            if (!name) return; // 沒有 name 就不需處理

            // 移除先前自動產生的同名欄位，避免重複
            const existing = form.querySelector('input[data-generated-for="' + name + '"]');
            if (existing) existing.parentNode.removeChild(existing);

            const hidden = document.createElement('input');
            hidden.setAttribute('type', 'hidden');
            hidden.setAttribute('name', name);
            hidden.setAttribute('value', button.value || '');
            hidden.setAttribute('data-generated-for', name);
            form.appendChild(hidden);
        } catch (e) {
            console.error('appendClickedButtonValue error', e);
        }
    }

    // 防止連點：表單送出後鎖住，直到頁面跳轉。後端仍有交易保護，這裡只是避免使用者送出重複請求
    function lockForm(form, button) {
        // 開在新分頁的表單不會離開本頁，鎖住的話按鈕會一直停用
        if (form.target === '_blank' || button.formTarget === '_blank') return;

        form.dataset.submitting = 'true';
        button.disabled = true;
        button.dataset.lockedBySubmit = 'true';
    }

    function unlockForm(form) {
        delete form.dataset.submitting;
        form.querySelectorAll('[data-locked-by-submit]').forEach(function (button) {
            button.disabled = false;
            delete button.dataset.lockedBySubmit;
        });
    }

    // 使用者按「上一頁」時，瀏覽器可能從快取還原出仍被鎖住的表單，需要解鎖
    window.addEventListener('pageshow', function (event) {
        if (!event.persisted) return;
        document.querySelectorAll('form[data-submitting]').forEach(unlockForm);
    });

    // 尋找頁面上所有的提交按鈕
    const submitButtons = document.querySelectorAll('button[type="submit"], input[type="submit"]');

    submitButtons.forEach(function (button) {
        // 因為 submit 會在 Constraint Validation 之後才觸發，所以改監聽 click 事件。
        button.addEventListener('click', function (event) {
            // 由頁面自己的 JS 在 submit 事件處理送出的表單（例如呼叫 API 的對話框），
            // 交回瀏覽器原生流程：先做 Constraint Validation，再觸發 submit 事件
            if (button.closest('form[data-js-submit]')) {
                return;
            }

            // 立即停止預設行為 (提交表單)
            event.preventDefault(); 

            const form = button.closest('form'); // 找到這個按鈕所屬的表單
            if (!form) {
                return; // 如果按鈕不在表單中，不做任何事
            }

            if (form.dataset.submitting === 'true') {
                return; // 表單送出中，忽略重複點擊
            }

            // 沒有設定 reCAPTCHA_SiteKey（例如本機開發）時跳過 reCAPTCHA，照一般表單送出，
            // 否則按鈕按了會沒有任何反應
            const siteKey = form.getAttribute('data-sitekey');
            const needsRecaptcha = form.classList.contains('needs-recaptcha') && !!siteKey;
            if (form.classList.contains('needs-recaptcha') && !siteKey) {
                console.warn('表單沒有 reCAPTCHA site key，略過 reCAPTCHA 驗證直接送出。');
            }

            // --- 1. CKEditor 驗證 (優先) ---
            // 解決 "textarea not focusable" 的問題。
            // 只檢查編輯器所在的表單：同一頁的其他表單（例如使用者選單的登出）不能被空白內容擋下
            const editor = window.editor;
            const editorTextarea = editor && typeof editor.getData === 'function' ? editor.sourceElement : null;
            if (editorTextarea && form.contains(editorTextarea)) {
                editorTextarea.value = editor.getData(); // 同步內容

                // 必填與否跟著 Model：Html5ValidationHtmlGenerator 會把 [Required] 轉成 textarea 的 required，
                // 選填的欄位（例如個人檔案的自我介紹）可以留空
                if (editorTextarea.required && !editor.getData().trim()) {
                    alert('內容不能為空。');
                    return; // 驗證失敗，停止執行
                }
            }

            // --- 2. 手動觸發標準 HTML5 Constraint Validation ---
            if (!form.checkValidity()) {
                form.reportValidity(); // 顯示瀏覽器原生的驗證錯誤泡泡 
                return; // 驗證失敗，停止執行
            }

            // 表單有 data-confirm 時，驗證通過後再確認一次（例如作品名稱設定後不能更改）
            const confirmMessage = form.dataset.confirm;
            if (confirmMessage && !window.confirm(confirmMessage)) {
                return;
            }

            // --- 3. 提交處理 ---
            // 此時，所有前端驗證都已通過

            // 決定要提交到哪個 URL。
            // 優先使用按鈕上的 'formaction' 屬性 (由 asp-page-handler 產生)。
            // 如果按鈕上沒有，則使用 <form> 上的 'action' 屬性 (例如登出按鈕)。
            let submissionUrl;
            if (button.hasAttribute('formaction')) {
                // button.formAction 會回傳由 formaction 屬性解析後的完整 URL
                submissionUrl = button.formAction;
            } else {
                // form.action 會回傳由 form 的 action 屬性解析後的完整 URL
                submissionUrl = form.action;
            }

            if (!needsRecaptcha) {
                // 將表單的 action 指向指定的 URL
                form.action = submissionUrl;

                // 如果是標準表單
                // 由於我們使用 programmatic submit()，必須保留被點擊按鈕的 name/value
                appendClickedButtonValue(button, form);
                lockForm(form, button);
                form.submit(); // 直接提交
            } else {
                // 如果是 reCAPTCHA v3 表單
                if (typeof grecaptcha === 'undefined' || !grecaptcha.ready) {
                    console.error('reCAPTCHA v3 API尚未載入。');
                    alert('無法驗證您的請求，請重新整理頁面。');
                    return;
                }

                const action = form.getAttribute('data-action') || 'submit';

                // reCAPTCHA 驗證是非同步的，等待期間就要先鎖住，否則連點會送出多次
                lockForm(form, button);

                // 執行 v3 驗證
                grecaptcha.ready(function() {
                    grecaptcha.execute(siteKey, { action: action }).then(function(token) {                            
                            let tokenInput = form.querySelector('input[name="g-recaptcha-response"]');
                            if (!tokenInput) {
                                tokenInput = document.createElement('input');
                                tokenInput.setAttribute('type', 'hidden');
                                tokenInput.setAttribute('name', 'g-recaptcha-response');
                                form.appendChild(tokenInput);
                            }
                            tokenInput.value = token;

                            // 將表單的 action 指向指定的 URL
                            form.action = submissionUrl;

                            // 手動提交表單。因為是非同步去執行，需要等 reCAPTCHA 回應才能去 submit，
                            // 在使用 programmatic submit() 前，保留被點擊按鈕的 name/value
                            appendClickedButtonValue(button, form);
                            form.submit();

                        })
                        .catch(function (error) {
                            // 捕捉 execute 過程中的錯誤
                            console.error('reCAPTCHA v3 執行失敗: ', error);
                            alert('reCAPTCHA 驗證失敗，請檢查您的網路連線或稍後再試。');
                            unlockForm(form);
                        });
                });
            }
        });
    });
});