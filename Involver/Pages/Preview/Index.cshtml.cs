using System;
using System.Threading.Tasks;
using DataAccess.Data;

using Involver.Models.ViewModels;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace Involver.Pages.Preview
{
    [AllowAnonymous]
    public class IndexModel : PageModel, IHasPageMeta
    {
        private readonly ApplicationDbContext _context;

        /// <summary>
        /// 試閱連結只給拿到權杖的人看：不讓搜尋引擎收錄、跟隨連結或保存副本（Issue #297 前寫在頁面的 Head 區塊）
        /// </summary>
        public PageMeta PageMeta { get; } = new() { Robots = "noindex, nofollow, noarchive" };

        public IndexModel(ApplicationDbContext context)
        {
            _context = context;
        }

        public string Token { get; set; } = string.Empty;
        public bool IsExpired { get; set; }
        public bool IsRevoked { get; set; }

        public async Task<IActionResult> OnGetAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return RedirectToPage("/Functions/Preview");
            }

            var preview = await _context.Previews.AsNoTracking().FirstOrDefaultAsync(p => p.Token == token);
            if (preview == null)
            {
                return NotFound();
            }

            Token = token;
            IsExpired = preview.ExpiresAt <= DateTime.UtcNow;
            IsRevoked = preview.RevokedAt != null;

            return Page();
        }
    }
}
