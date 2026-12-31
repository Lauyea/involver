using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

using DataAccess.Common;
using DataAccess.Data;
using DataAccess.Services;

using Involver.Common;
using Involver.Extensions;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Involver.Controllers
{
    [AllowAnonymous]
    [Route("api/[controller]")]
    [ApiController]
    public class ViewsController : ControllerBase
    {
        /// <summary>
        /// 批次查詢一次最多幾個作品 ID。列表頁一頁是 <see cref="Parameters.ArticlePageSize"/> 部，留四倍的餘裕
        /// </summary>
        public const int MaxBatchIds = Parameters.ArticlePageSize * 4;

        private readonly ApplicationDbContext _context;

        public ViewsController(ApplicationDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 目前的使用者：看不到的作品不回傳標題與觀看數
        /// </summary>
        private ContentViewer Viewer => User.ToContentViewer(User.FindFirstValue(ClaimTypes.NameIdentifier));

        // GET: api/Views/GetArticleViews/5
        /// <summary>
        /// 文章過去 30 天的每日觀看數
        /// </summary>
        /// <param name="id">作品 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>每日觀看數；看不到的作品沒有資料</returns>
        [HttpGet("GetArticleViews/{id}")]
        public async Task<IActionResult> GetArticleViewsAsync(int id, CancellationToken cancellationToken = default)
        {
            var daysAgo = DateTime.Now.Date.AddDays(Parameters.ViewRecordDays);

            var views = await _context.Views
                .Where(v => v.ArticleId == id && v.CreateTime >= daysAgo)
                .WhereArticleReadable(v => v.Article, Viewer)
                .GroupBy(v => v.CreateTime.Date)
                .Select(g => new { Date = g.Key, Views = g.Count() })
                .OrderBy(g => g.Date)
                .ToListAsync(cancellationToken);

            return Ok(views);
        }

        // GET: api/Views/GetNovelViews/5
        /// <summary>
        /// 小說過去 30 天的每日觀看數
        /// </summary>
        /// <param name="id">作品 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>每日觀看數；看不到的作品沒有資料</returns>
        [HttpGet("GetNovelViews/{id}")]
        public async Task<IActionResult> GetNovelViewsAsync(int id, CancellationToken cancellationToken = default)
        {
            var daysAgo = DateTime.Now.Date.AddDays(Parameters.ViewRecordDays);

            var views = await _context.Views
                .Where(v => v.NovelId == id && v.CreateTime >= daysAgo)
                .WhereNovelReadable(v => v.Novel, Viewer)
                .GroupBy(v => v.CreateTime.Date)
                .Select(g => new { Date = g.Key, Views = g.Count() })
                .OrderBy(g => g.Date)
                .ToListAsync(cancellationToken);

            return Ok(views);
        }

        // POST: api/Views/GetBatchArticleViews
        /// <summary>
        /// 多篇文章過去 30 天的每日觀看數
        /// </summary>
        /// <param name="ids">作品 ID，最多 <see cref="MaxBatchIds"/> 個</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>作品 ID → 每日觀看數；看不到的作品不列出。沒有 ID 或超過上限時 400</returns>
        [AllowBannedMember("唯讀，只是用 POST 帶內容")]
        [HttpPost("GetBatchArticleViews")]
        [IgnoreAntiforgeryToken] // 唯讀查詢，只是用 POST 帶 ID 陣列；列表頁的訪客不一定有 token
        public async Task<IActionResult> GetBatchArticleViewsAsync([FromBody] int[] ids, CancellationToken cancellationToken = default)
        {
            if (ids == null || ids.Length == 0 || ids.Length > MaxBatchIds)
            {
                return BadRequest();
            }

            var daysAgo = DateTime.Now.Date.AddDays(Parameters.ViewRecordDays);

            var views = await _context.Views
                .Where(v => v.ArticleId.HasValue && ids.Contains(v.ArticleId.Value) && v.CreateTime >= daysAgo)
                .WhereArticleReadable(v => v.Article, Viewer)
                .GroupBy(v => new { v.ArticleId, v.CreateTime.Date })
                .Select(g => new { g.Key.ArticleId, Date = g.Key.Date, Views = g.Count() })
                .ToListAsync(cancellationToken);

            var result = views
                .GroupBy(v => v.ArticleId.Value)
                .ToDictionary(g => g.Key, g => g.Select(v => new { v.Date, v.Views }).OrderBy(v => v.Date));

            return Ok(result);
        }

        // POST: api/Views/GetBatchNovelViews
        /// <summary>
        /// 多部小說過去 30 天的每日觀看數
        /// </summary>
        /// <param name="ids">作品 ID，最多 <see cref="MaxBatchIds"/> 個</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>作品 ID → 每日觀看數；看不到的作品不列出。沒有 ID 或超過上限時 400</returns>
        [AllowBannedMember("唯讀，只是用 POST 帶內容")]
        [HttpPost("GetBatchNovelViews")]
        [IgnoreAntiforgeryToken] // 唯讀查詢，只是用 POST 帶 ID 陣列；列表頁的訪客不一定有 token
        public async Task<IActionResult> GetBatchNovelViewsAsync([FromBody] int[] ids, CancellationToken cancellationToken = default)
        {
            if (ids == null || ids.Length == 0 || ids.Length > MaxBatchIds)
            {
                return BadRequest();
            }

            var daysAgo = DateTime.Now.Date.AddDays(Parameters.ViewRecordDays);

            var views = await _context.Views
                .Where(v => v.NovelId.HasValue && ids.Contains(v.NovelId.Value) && v.CreateTime >= daysAgo)
                .WhereNovelReadable(v => v.Novel, Viewer)
                .GroupBy(v => new { v.NovelId, v.CreateTime.Date })
                .Select(g => new { g.Key.NovelId, Date = g.Key.Date, Views = g.Count() })
                .ToListAsync(cancellationToken);

            var result = views
                .GroupBy(v => v.NovelId.Value)
                .ToDictionary(g => g.Key, g => g.Select(v => new { v.Date, v.Views }).OrderBy(v => v.Date));

            return Ok(result);
        }

        /// <summary>
        /// 觀看紀錄彈窗的資料：過去 30 天的每日觀看數與累積觀看數（取代原本的 /StatisticalData/PartialViewRecord）
        /// </summary>
        /// <param name="type">novel 或 article</param>
        /// <param name="id">作品或文章 ID</param>
        /// <param name="cancellationToken">取消權杖</param>
        /// <returns>標題、日期、每日與累積觀看數；作品不存在，或目前的使用者看不到時 404</returns>
        // GET: api/Views/Daily?type=novel&id=5
        [HttpGet("Daily")]
        public async Task<IActionResult> GetDailyViewsAsync([FromQuery] string type, [FromQuery] int id, CancellationToken cancellationToken)
        {
            var today = DateTime.Now.Date;
            var days = -Parameters.ViewRecordDays;
            var start = today.AddDays(1 - days);

            string title;
            long totalViews;
            IQueryable<DataAccess.Models.View> views;

            if (string.Equals(type, "novel", StringComparison.OrdinalIgnoreCase))
            {
                var novel = await _context.Novels
                    .WhereReadable(Viewer)
                    .Where(n => n.NovelID == id)
                    .Select(n => new { n.Title, n.TotalViews })
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if (novel == null)
                {
                    return NotFound();
                }

                (title, totalViews) = (novel.Title, novel.TotalViews);
                views = _context.Views.Where(v => v.NovelId == id);
            }
            else if (string.Equals(type, "article", StringComparison.OrdinalIgnoreCase))
            {
                var article = await _context.Articles
                    .WhereReadable(Viewer)
                    .Where(a => a.ArticleID == id)
                    .Select(a => new { a.Title, a.TotalViews })
                    .AsNoTracking()
                    .FirstOrDefaultAsync(cancellationToken);
                if (article == null)
                {
                    return NotFound();
                }

                (title, totalViews) = (article.Title, article.TotalViews);
                views = _context.Views.Where(v => v.ArticleId == id);
            }
            else
            {
                return BadRequest(new { message = "type 必須是 novel 或 article。" });
            }

            var counts = await views
                .Where(v => v.CreateTime >= start)
                .GroupBy(v => v.CreateTime.Date)
                .Select(g => new { Date = g.Key, Count = g.Count() })
                .AsNoTracking()
                .ToDictionaryAsync(g => g.Date, g => g.Count, cancellationToken);

            var dates = Enumerable.Range(0, days).Select(i => start.AddDays(i)).ToList();
            var daily = dates.Select(d => counts.GetValueOrDefault(d)).ToArray();

            // 由目前的總觀看數往回推每天結束時的累積數
            var cumulative = new long[daily.Length];
            if (cumulative.Length > 0)
            {
                cumulative[^1] = totalViews;
                for (var i = cumulative.Length - 2; i >= 0; i--)
                {
                    cumulative[i] = cumulative[i + 1] - daily[i + 1];
                }
            }

            return Ok(new
            {
                title,
                labels = dates.Select(d => d.ToString("MM/dd")),
                daily,
                cumulative,
            });
        }
    }
}