using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Data;

using Involver.Areas.Identity;
using Involver.Common;
using Involver.Services;
using Involver.Services.Profiles;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

namespace InvolverTest.Infrastructure
{
    /// <summary>
    /// 測試 Identity 頁面用的瀏覽器：記住各個 scheme 的登入狀態（等於 cookie），每個請求使用新的 DbContext。
    /// Identity 的服務都是真的，只有 cookie 的讀寫換成記憶體
    /// </summary>
    public sealed class IdentityTestBrowser : IAuthenticationService, IDisposable
    {
        private readonly Dictionary<string, AuthenticationTicket> _tickets = [];
        private readonly ServiceProvider _services;

        /// <summary>
        /// 建立瀏覽器；用同一個資料庫建立兩個，就是同一個會員的兩個瀏覽器
        /// </summary>
        /// <param name="database">資料庫</param>
        /// <param name="configure">Identity 設定</param>
        public IdentityTestBrowser(SqliteTestDatabase database, Action<IdentityOptions>? configure = null)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection();
            services.AddHttpContextAccessor();
            services.AddScoped(_ => database.CreateContext());
            services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
            services.AddIdentityCore<InvolverUser>(options => configure?.Invoke(options))
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>()
                .AddSignInManager()
                .AddDefaultTokenProviders();
            services.AddSingleton<IAuthenticationService>(this);
            _services = services.BuildServiceProvider();
        }

        /// <summary>
        /// 目前是否登入
        /// </summary>
        public bool IsSignedIn => _tickets.ContainsKey(IdentityConstants.ApplicationScheme);

        /// <summary>
        /// 登入 cookie 裡的 security stamp；沒有登入時為 null
        /// </summary>
        public string? SecurityStamp => _tickets.TryGetValue(IdentityConstants.ApplicationScheme, out var ticket)
            ? ticket.Principal.FindFirstValue(new ClaimsIdentityOptions().SecurityStampClaimType)
            : null;

        /// <summary>
        /// 送出一個請求
        /// </summary>
        /// <typeparam name="T">請求的結果</typeparam>
        /// <param name="action">請求要做的事</param>
        /// <returns>結果</returns>
        public async Task<T> SendAsync<T>(Func<IdentityTestRequest, Task<T>> action)
        {
            await using var scope = _services.CreateAsyncScope();
            var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            if (_tickets.TryGetValue(IdentityConstants.ApplicationScheme, out var ticket))
            {
                httpContext.User = ticket.Principal;
            }

            scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = httpContext;
            return await action(new IdentityTestRequest(httpContext));
        }

        /// <summary>
        /// 不經過密碼直接登入
        /// </summary>
        /// <param name="userId">帳號 ID</param>
        /// <returns>完成的工作</returns>
        public Task SignInAsync(string userId) => SendAsync(async request =>
        {
            await request.SignInManager.SignInAsync(await request.FindUserAsync(userId), isPersistent: false);
            return true;
        });

        /// <summary>
        /// 模擬從外部登入的網站回來
        /// </summary>
        /// <param name="provider">外部登入的名稱</param>
        /// <param name="providerKey">外部帳號的 ID</param>
        /// <param name="verifiedEmail">外部登入服務驗證過的 Email；沒有提供時為 null</param>
        public void ReturnFromExternalLogin(string provider, string providerKey, string? verifiedEmail = null)
        {
            List<Claim> claims = [new Claim(ClaimTypes.NameIdentifier, providerKey)];
            if (verifiedEmail != null)
            {
                claims.Add(new Claim(ClaimTypes.Email, verifiedEmail));
                claims.Add(new Claim(ExternalLoginClaims.EmailVerified, "true"));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, provider));
            var properties = new AuthenticationProperties(new Dictionary<string, string?> { ["LoginProvider"] = provider });
            _tickets[IdentityConstants.ExternalScheme] = new AuthenticationTicket(principal, properties, IdentityConstants.ExternalScheme);
        }

        /// <inheritdoc />
        public void Dispose() => _services.Dispose();

        /// <inheritdoc />
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(_tickets.TryGetValue(scheme ?? IdentityConstants.ApplicationScheme, out var ticket)
                ? AuthenticateResult.Success(ticket)
                : AuthenticateResult.NoResult());

        /// <inheritdoc />
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            scheme ??= IdentityConstants.ApplicationScheme;
            _tickets[scheme] = new AuthenticationTicket(principal, properties, scheme);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            _tickets.Remove(scheme ?? IdentityConstants.ApplicationScheme);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();

        /// <inheritdoc />
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }

    /// <summary>
    /// <see cref="IdentityTestBrowser"/> 的一個請求
    /// </summary>
    /// <param name="httpContext">請求</param>
    public sealed class IdentityTestRequest(HttpContext httpContext)
    {
        /// <summary>
        /// 請求的 HttpContext
        /// </summary>
        public HttpContext HttpContext => httpContext;

        /// <summary>
        /// 請求的資料庫
        /// </summary>
        public ApplicationDbContext Context => httpContext.RequestServices.GetRequiredService<ApplicationDbContext>();

        /// <summary>
        /// 使用者管理
        /// </summary>
        public UserManager<InvolverUser> UserManager => httpContext.RequestServices.GetRequiredService<UserManager<InvolverUser>>();

        /// <summary>
        /// 登入管理
        /// </summary>
        public SignInManager<InvolverUser> SignInManager => httpContext.RequestServices.GetRequiredService<SignInManager<InvolverUser>>();

        /// <summary>
        /// 讀出帳號
        /// </summary>
        /// <param name="userId">帳號 ID</param>
        /// <returns>帳號</returns>
        public async Task<InvolverUser> FindUserAsync(string userId) =>
            await UserManager.FindByIdAsync(userId) ?? throw new InvalidOperationException($"找不到帳號 {userId}");

        /// <summary>
        /// 把頁面接上這個請求
        /// </summary>
        /// <typeparam name="TPage">頁面的型別</typeparam>
        /// <param name="page">頁面</param>
        /// <returns>同一個頁面</returns>
        public TPage Attach<TPage>(TPage page) where TPage : PageModel
        {
            page.PageContext = new PageContext { HttpContext = httpContext };
            page.TempData = new TempDataDictionary(httpContext, Substitute.For<ITempDataProvider>());
            page.Url = Substitute.For<IUrlHelper>();
            page.Url.Content("~/").Returns("/");
            page.Url.IsLocalUrl(default).ReturnsForAnyArgs(call => RedirectHttpResult.IsLocalUrl(call.Arg<string?>()));
            return page;
        }

        /// <summary>
        /// 建立登入後的處理。Profile、任務與獎勵都寫進資料庫，只有成就是替身
        /// </summary>
        /// <returns>登入後的處理</returns>
        public SignInCompletion CreateSignInCompletion()
        {
            var coinService = new CoinService(Context);
            var achievementService = Substitute.For<IAchievementService>();
            achievementService.EvaluateAsync(default, default!, default).ReturnsForAnyArgs([]);
            return new SignInCompletion(
                Context,
                new ProfileSetupService(Context, coinService, NullLogger<ProfileSetupService>.Instance),
                new MissionService(Context, coinService),
                achievementService,
                NullLogger<SignInCompletion>.Instance);
        }
    }
}
