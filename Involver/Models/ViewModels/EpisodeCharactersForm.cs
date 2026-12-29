using Involver.Services;

using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Involver.Models.ViewModels;

/// <summary>
/// 新增／編輯章節時勾選「這一章出場的讀者原創角色」。可選的角色每次都由伺服器重新查詢
/// </summary>
public class EpisodeCharactersForm
{
    /// <summary>
    /// 角色超過這個數量時顯示搜尋欄位
    /// </summary>
    public const int SearchThreshold = 8;

    /// <summary>
    /// 勾選的投稿 ID
    /// </summary>
    public List<int> SelectedIds { get; set; } = [];

    /// <summary>
    /// 開啟表單時已經勾選的投稿 ID。儲存時只處理和它不同的部分，填表單期間在募集管理頁改過的標記才不會被蓋掉
    /// </summary>
    public List<int> OriginalIds { get; set; } = [];

    /// <summary>
    /// 可以勾選的角色，不從表單綁定
    /// </summary>
    [BindNever]
    [ValidateNever]
    public IReadOnlyList<EpisodeCharacterOption> Options { get; set; } = [];

    /// <summary>
    /// 依募集的小說分組的角色
    /// </summary>
    [ValidateNever]
    public IEnumerable<IGrouping<(int NovelId, string NovelTitle), EpisodeCharacterOption>> OptionGroups
        => Options.GroupBy(o => (o.NovelId, o.NovelTitle));

    /// <summary>
    /// 建立剛開啟的表單：已經標記出場的角色先勾選
    /// </summary>
    /// <param name="options">可以勾選的角色</param>
    /// <returns>表單</returns>
    public static EpisodeCharactersForm Create(IReadOnlyList<EpisodeCharacterOption> options)
    {
        var marked = options.Where(o => o.IsMarked).Select(o => o.SubmissionId).ToList();
        return new EpisodeCharactersForm { Options = options, SelectedIds = marked, OriginalIds = [.. marked] };
    }
}
