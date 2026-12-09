using DataAccess.Data;

using Microsoft.EntityFrameworkCore;

namespace Involver.Services;

/// <inheritdoc cref="IViewCountService"/>
public class ViewCountService(ApplicationDbContext context) : IViewCountService
{
    /// <inheritdoc />
    public async Task AddNovelViewAsync(int novelId, CancellationToken cancellationToken = default)
    {
        await context.Novels
            .Where(n => n.NovelID == novelId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(n => n.TotalViews, n => n.TotalViews + 1)
                .SetProperty(n => n.DailyView, n => n.DailyView + 1),
                cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddArticleViewAsync(int articleId, bool countDaily = true, CancellationToken cancellationToken = default)
    {
        var query = context.Articles.Where(a => a.ArticleID == articleId);

        if (countDaily)
        {
            await query.ExecuteUpdateAsync(s => s
                .SetProperty(a => a.TotalViews, a => a.TotalViews + 1)
                .SetProperty(a => a.DailyView, a => a.DailyView + 1),
                cancellationToken);
        }
        else
        {
            await query.ExecuteUpdateAsync(s => s
                .SetProperty(a => a.TotalViews, a => a.TotalViews + 1),
                cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task AddEpisodeViewAsync(int episodeId, CancellationToken cancellationToken = default)
    {
        await context.Episodes
            .Where(e => e.EpisodeID == episodeId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Views, e => e.Views + 1),
                cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddProfileViewAsync(string profileId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profileId);

        await context.Profiles
            .Where(p => p.ProfileID == profileId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Views, p => p.Views + 1),
                cancellationToken);
    }
}
