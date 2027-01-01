using System.IO.Compression;
using System.Threading.RateLimiting;

using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;

using DataAccess.Data;

using Involver.Areas.Identity;
using Involver.Authorization.Admin;
using Involver.Common;
using Involver.Extensions;
using Involver.Services;
using Involver.Services.Admin;
using Involver.Services.Email;
using Involver.Services.Monitoring;
using Involver.Services.Profiles;
using Involver.Services.Recaptcha;
using Involver.Services.Recommendations;
using Involver.Services.Sitemap;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

using OpenTelemetry.Instrumentation.AspNetCore;

using SendGrid;

var builder = WebApplication.CreateBuilder(args);

// Call AddOpenTelemetry() to add OpenTelemetry to your ServiceCollection.
// Call UseAzureMonitor() to fully configure OpenTelemetry.
// 本機開發（含容器）沒有 Application Insights 連線字串時略過，避免啟動失敗
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
    // 爬蟲試探 WordPress、PHP 等路徑的 request 不送進 Application Insights，避免干擾查錯
    builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
    {
        options.Filter = httpContext => !ScannerPaths.IsScannerPath(httpContext.Request.Path);
    });
}

// Issue #259：Error 以上的 Log 與指定 EventId 的業務事件另存到資料庫，給管理員後台的「重要事件」頁面使用
builder.Services.AddSingleton<ImportantEventQueue>();
builder.Services.AddHostedService<ImportantEventWriter>();
builder.Services.AddSingleton<BrokenLinkLoggingMiddleware>();
builder.Logging.Services.AddSingleton<ILoggerProvider, ImportantEventLoggerProvider>();

if (builder.Environment.IsProduction())
{
    builder.Configuration.AddAzureKeyVault(
        new Uri($"https://{builder.Configuration["KeyVaultName"]}.vault.azure.net/"),
        new DefaultAzureCredential());
}

var services = builder.Services;

// Cookie Policy
services.Configure<CookiePolicyOptions>(options =>
{
    // This lambda determines whether user consent for non-essential 
    // cookies is needed for a given request.
    options.CheckConsentNeeded = context => true;
    // requires using Microsoft.AspNetCore.Http;
    options.MinimumSameSitePolicy = SameSiteMode.None;
    // 同意 cookie 預設是 SameSite=None 但沒有 Secure，瀏覽器會拒收，提示列每頁都會再出現。
    // 這個 cookie 只在本站讀取，用 Lax 就好。
    options.ConsentCookie.SameSite = SameSiteMode.Lax;
});

// 轉址後的結果訊息（例如贊助成功）存在 TempData cookie。預設不是必要 cookie，會員沒按同意時不會保存，扣款後就看不到結果
services.Configure<CookieTempDataProviderOptions>(options => options.Cookie.IsEssential = true);

// Add services to the container.
services.AddHttpClient();
services.AddHttpClient<IRecaptchaVerifier, RecaptchaVerifier>(client => client.Timeout = TimeSpan.FromSeconds(5));

// App Service 前面有 Azure 的前端 proxy，RemoteIpAddress 要從 X-Forwarded-For 取得，rate limit 才能依使用者 IP 分區。
// 只取最右邊一筆（Azure 前端加上的），使用者自己偽造的前面幾筆不會被採用。
// 只在 App Service 上啟用（WEBSITE_SITE_NAME），而且平台已經用 ASPNETCORE_FORWARDEDHEADERS_ENABLED 處理過時不再處理第二次：
// 處理第二次會採用使用者自己寫的那一筆，IP 就能被偽造；沒有 Azure 前端時（本機、直接對外的容器）也不能相信這個 header。
var useForwardedHeaders = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"))
    && !string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);
services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

services.AddDbContext<ApplicationDbContext>(options =>
{
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("ConnectionStrings"),
        o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));

    // Use it when you need to analyze EF Core performance
    //options.EnableSensitiveDataLogging();
});

// Data Protection 金鑰（Antiforgery、登入 cookie、TempData）存在資料庫，正式環境再用 Key Vault 的 RSA Key 加密。
// 預設存在容器的檔案系統，每次部署都會換新金鑰，使用者被登出、部署前打開的表單送出時失敗
services.AddInvolverDataProtection(builder.Configuration);

services.AddDefaultIdentity<InvolverUser>(
    options => options.SignIn.RequireConfirmedAccount = true)
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>();
// 取代 Identity 預設的格式統一：查詢帳號的輸入加上長度上限
services.AddScoped<ILookupNormalizer, LengthLimitedLookupNormalizer>();

// 寄信：SendGrid 用戶端只在有 API Key 時註冊；沒有時 EmailSender 在開發環境改存成本機檔案，正式環境寫 Error log
services.Configure<AuthMessageSenderOptions>(builder.Configuration);
var sendGridKey = builder.Configuration["SendGridKey"];
if (!string.IsNullOrWhiteSpace(sendGridKey))
{
    services.AddSingleton<ISendGridClient>(new SendGridClient(sendGridKey));
}
services.AddScoped<IEmailDeliveryService, EmailSender>();
services.AddScoped<IEmailTemplateRenderer, RazorEmailTemplateRenderer>();
services.AddScoped<IAccountEmailService, AccountEmailService>();

//services.AddRazorPages();
services.AddMvc()
    .AddRazorPagesOptions(options =>
    {
        // 管理員後台：整個 Area 要有任一管理角色；各頁再以 [Authorize(Policy)] 細分
        options.Conventions.AuthorizeAreaFolder("Admin", "/", AdminPolicies.Access);
        // 創作者中心：只看自己的數據
        options.Conventions.AuthorizeFolder("/Creator");
        // 帳號管理：每次都確認登入狀態仍然有效，頁面續期登入狀態時才不會延長已經失效的登入
        options.Conventions.AddAreaFolderApplicationModelConvention("Identity", "/Account/Manage",
            model => model.Filters.Add(new TypeFilterAttribute<CurrentSignInPageFilter>()));
        // 後台：每次都確認登入狀態仍然有效，角色變更後不能再用舊的登入狀態操作
        options.Conventions.AddAreaFolderApplicationModelConvention("Admin", "/",
            model => model.Filters.Add(new TypeFilterAttribute<CurrentSignInPageFilter>()));
    });

services.AddAuthorization(AdminPolicies.Configure);

// 將預設的 IHtmlGenerator 替換為自訂的 HTML5 版本
services.AddSingleton<IHtmlGenerator, Html5ValidationHtmlGenerator>();

services.AddResponseCaching();

// 動態產生的 HTML、JSON 也壓縮（App Service 的前端不會幫忙壓縮；靜態檔案已由 MapStaticAssets 在建置時壓縮好，不會重複壓縮）。
// HTTPS 壓縮的 BREACH 風險：表單的 antiforgery token 每次回應都重新加密、內容不同，攻擊者無法從壓縮後的大小逐字猜出
services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
// 每個請求都要即時壓縮，用最快的等級：壓縮率和最佳等級差不多，CPU 時間少很多
services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);

//宣告 AJAX POST 使用的 Header 名稱
services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

services.AddControllers(config =>
{
    var policy = new AuthorizationPolicyBuilder()
                     .RequireAuthenticatedUser()
                     .Build();
    config.Filters.Add(new AuthorizeFilter(policy));
    // 被封鎖的會員不能送出會改資料的請求，要放行的入口標 [AllowBannedMember]
    config.Filters.Add<BannedMemberFilter>();
    // 頁面找不到內容時顯示說明
    config.Filters.Add<ContentNotFoundPageFilter>();
});

ServiceExtension.AddAuthorizationHandlers(services);

services.TryAddSingleton(TimeProvider.System);
services.AddScoped<IAchievementMetricCalculator, AchievementMetricCalculator>();
services.AddScoped<IUserTimeZoneResolver, UserTimeZoneResolver>();
services.AddScoped<IAchievementService, AchievementService>();
services.AddScoped<IAchievementProfileService, AchievementProfileService>();
services.AddScoped<IAchievementCatalogService, AchievementCatalogService>();
services.AddScoped<IAchievementRevampService, AchievementRevampService>();
services.AddScoped<ICoinService, CoinService>();
services.AddScoped<IMissionService, MissionService>();
services.AddScoped<IViewCountService, ViewCountService>();
services.AddScoped<IViewRecordService, ViewRecordService>();
services.AddScoped<Involver.Services.Shares.ShareTrackingService>();
services.AddScoped<IUserAccountService, UserAccountService>();
services.AddScoped<IProfileSetupService, ProfileSetupService>();
services.AddScoped<ISignInCompletion, SignInCompletion>();
services.AddScoped<ITagService, TagService>();
services.AddScoped<ICategoryService, CategoryService>();
services.AddScoped<ISeriesService, SeriesService>();
services.AddScoped<ISideStoryService, SideStoryService>();
services.AddScoped<ICoreReaderService, CoreReaderService>();
services.AddScoped<INovelMemberService, NovelMemberService>();
services.AddScoped<IAnkaService, AnkaService>();
services.AddScoped<INovelExportService, NovelExportService>();
services.AddScoped<IVotingSummaryService, VotingSummaryService>();
services.AddScoped<ICharacterRecruitmentService, CharacterRecruitmentService>();
services.AddScoped<IResultCitationService, ResultCitationService>();
services.AddScoped<Involver.Services.ContentLists.IContentListService, Involver.Services.ContentLists.ContentListService>();
services.AddScoped<Involver.Services.ContentLists.WatchLaterLookup>();
services.AddScoped<IAdminAuditService, AdminAuditService>();
services.AddScoped<IVoteRevocationService, VoteRevocationService>();
services.AddScoped<ICreatorWithdrawalService, CreatorWithdrawalService>();
services.AddScoped<IPayoutService, PayoutService>();
services.AddMemoryCache();
services.AddScoped<IEpisodeReadService, EpisodeReadService>();
services.AddScoped<IHomeFeedService, HomeFeedService>();
services.AddScoped<IRelatedContentService, RelatedContentService>();
services.AddScoped<IProfileReadingService, ProfileReadingService>();
services.AddScoped<IProfileParticipationService, ProfileParticipationService>();
services.AddScoped<ISitemapService, SitemapService>();
services.AddScoped<IRecommendationSettingsService, RecommendationSettingsService>();
services.AddScoped<IRecommendationAnomalyService, RecommendationAnomalyService>();
services.AddScoped<PreviewStorageLimit>();
services.AddInvolverHealthChecks();
services.AddHttpContextAccessor();
// 讀者離開造成的查詢取消回 499，不轉錯誤頁、不記成例外（UseExceptionHandler 只認得 OperationCanceledException，SqlClient 丟的是 SqlException）
services.AddExceptionHandler<ClientAbortedExceptionHandler>();
// API 的請求超過大小上限時回 413 與說明，不當成 500
services.AddExceptionHandler<RequestTooLargeExceptionHandler>();
services.AddSingleton<IPasswordHasher<DataAccess.Models.Preview>, PasswordHasher<DataAccess.Models.Preview>>();

services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = RateLimitRejection.OnRejectedAsync;
    // 未登入流量依 IP 限流，擋下不理會 robots.txt 的爬蟲；登入的使用者不限制
    // 登入會員的寫入 API 依會員 ID 限流
    // 建立試閱另外有每 10 分鐘的上限；放在全域這一層，和頁面上的每日上限各自計數
    options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        AnonymousRateLimiter.Create(
            builder.Configuration.GetValue(AnonymousRateLimiter.PermitPerMinuteConfigKey, AnonymousRateLimiter.DefaultPermitPerMinute)),
        MemberWriteLimiter.Create(builder.Configuration.GetValue(MemberWriteLimiter.EnabledConfigKey, true)),
        RateLimitPolicies.CreateExtraLimiter(RateLimitPolicies.PreviewCreate, 10, TimeSpan.FromMinutes(10)));
    options.AddPolicy(RateLimitPolicies.PreviewAuth, httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
    // 只限制 POST：打開頁面（GET）不算次數
    options.AddPolicy(RateLimitPolicies.AccountEmail, httpContext =>
    {
        if (!HttpMethods.IsPost(httpContext.Request.Method))
        {
            return RateLimitPartition.GetNoLimiter("not-post");
        }

        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(10),
            QueueLimit = 0
        });
    });
    options.AddPolicy(RateLimitPolicies.PreviewCreate, httpContext => RateLimitPolicies.LimitPosts(httpContext, 30, TimeSpan.FromDays(1)));
    options.AddPolicy(RateLimitPolicies.ToolSubmit, httpContext => RateLimitPolicies.LimitPosts(httpContext, 20, TimeSpan.FromMinutes(1)));
});

services.Configure<IdentityOptions>(options =>
{
    // Password settings.
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequiredLength = 6;
    options.Password.RequiredUniqueChars = 1;

    // Lockout settings.
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;

    // User settings.
    options.User.AllowedUserNameCharacters =
    "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+";
    options.User.RequireUniqueEmail = true;
});

services.ConfigureApplicationCookie(options =>
{
    // Cookie settings
    options.Cookie.HttpOnly = true;
    options.ExpireTimeSpan = TimeSpan.FromDays(7);

    options.SlidingExpiration = true;

    // 顯示錯誤頁時不查資料庫確認登入狀態，資料庫出錯時登入中的讀者才看得到錯誤頁
    options.Events.OnValidatePrincipal = ErrorPageCookieValidation.SkipOnErrorPage(options.Events.OnValidatePrincipal);

    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        context.Response.Redirect(LoginRedirect.GetLoginUrl(context.Request));
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        context.Response.Redirect("/Identity/Account/AccessDenied");
        return Task.CompletedTask;
    };
});

// 本機開發沒有外部登入金鑰時略過該 provider，避免 OAuth 選項驗證失敗
var authenticationBuilder = services.AddAuthentication();

var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrEmpty(googleClientId) && !string.IsNullOrEmpty(googleClientSecret))
{
    authenticationBuilder.AddGoogle(options =>
    {
        options.ClientId = googleClientId;
        options.ClientSecret = googleClientSecret;
        // Google 已驗證的 Email 可以直接視為已驗證，不用再寄驗證信
        options.ClaimActions.MapJsonKey(ExternalLoginClaims.EmailVerified, "email_verified");
        options.ClaimActions.MapJsonKey(ExternalLoginClaims.EmailVerified, "verified_email");
    });
}

var facebookAppId = builder.Configuration["Authentication:Facebook:AppId"];
var facebookAppSecret = builder.Configuration["Authentication:Facebook:AppSecret"];
if (!string.IsNullOrEmpty(facebookAppId) && !string.IsNullOrEmpty(facebookAppSecret))
{
    authenticationBuilder.AddFacebook(facebookOptions =>
    {
        facebookOptions.AppId = facebookAppId;
        facebookOptions.AppSecret = facebookAppSecret;
    });
}

services.AddDistributedMemoryCache();

// 不再使用 Session 去紀錄 dark mode parameter
//services.AddSession(options =>
//{
//    options.Cookie.Name = "_DarkMode";
//    options.IdleTimeout = TimeSpan.FromDays(365);
//    options.Cookie.HttpOnly = true;
//    options.Cookie.IsEssential = true;
//});

var app = builder.Build();

//using (var scope = app.Services.CreateScope())
//{
//    var serviceProvider = scope.ServiceProvider;
//    var context = serviceProvider.GetRequiredService<ApplicationDbContext>();
//    context.Database.Migrate();
//    // requires using Microsoft.Extensions.Configuration;
//    // Set password with the Secret Manager tool.
//    // dotnet user-secrets set SeedUserPW <pw>

//    var testUserPw = builder.Configuration.GetValue<string>("SeedUserPW");

//    await SeedData.InitializeAsync(serviceProvider, testUserPw);
//}

// Configure the HTTP request pipeline.
if (useForwardedHeaders)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    // createScopeForErrors：錯誤頁用新的 scope，不沿用出錯的 DbContext 與失敗的登入檢查（見 ErrorPageCookieValidation）
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

// 放在產生回應的 middleware（錯誤頁、轉址、Razor Pages、API）之前，它們的回應才會被壓縮
app.UseResponseCompression();

// 放在靜態檔案之前，壞掉的圖片連結也記得到
app.UseMiddleware<BrokenLinkLoggingMiddleware>();

// www 轉到主網域、已搬移或刪除的頁面，永久轉址
app.UseRewriter(InvolverRewriteExtensions.CreateInvolverRewriteOptions());

// 使用者打開的網址沒有對應的頁面時顯示 404 頁。放在 UseRouting 之前，重新執行時才會重新比對路由
app.UseNotFoundPage();

// 靜態檔案由下面的 MapStaticAssets().ShortCircuit() 在這裡就回應，後面的 middleware（限流、驗證等）都不會執行
app.UseRouting();

app.UseCookiePolicy();

app.UseAuthentication();

// 放在 UseAuthentication 之後：全域限流要分得出是否登入
app.UseRateLimiter();

app.UseResponseCaching();

app.UseAuthorization();

//app.UseSession(); // 暫時沒有用到 Session

// 靜態檔案：建置時就壓縮（gzip、Brotli）並依內容產生指紋與 ETag。
// ShortCircuit 讓靜態檔案比對到就直接回應，不經過限流與驗證，和原本的 UseStaticFiles 一樣
app.MapStaticAssets().ShortCircuit();

// 本站沒有 /webfonts（Font Awesome 的字型在 /lib/fontawesome-free/ 底下），但 AdSense 爬蟲會把樣式表裡的 ../webfonts/ 解析成 /webfonts/，一分鐘抓一百多次。
// 在 UseRouting 就回 404，不占用它的限流額度，否則接著抓的頁面也會收到 429
app.MapShortCircuit(StatusCodes.Status404NotFound, "webfonts");

// WithStaticAssets：asp-append-version 等 tag helper 改用建置時算好的指紋
app.MapRazorPages().WithStaticAssets();
//加上MapDefaultControllerRoute()
app.MapDefaultControllerRoute();
//支援透過Attribute指定路由
app.MapControllers();
// 部署後確認新版已經啟動（.github/workflows/deploy.yml）
app.MapInvolverHealthChecks();

app.Run();