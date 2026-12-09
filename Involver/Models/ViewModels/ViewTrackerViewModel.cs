using Involver.Services;

namespace Involver.Models.ViewModels;

/// <summary>
/// 頁面上的觀看數回報（_ViewTrackerPartial）：讀者停留一段時間後由 view-tracker.js 回報一次觀看
/// </summary>
/// <param name="ContentType">觀看的對象類型</param>
/// <param name="ContentId">對象 ID；個人頁是會員 ID</param>
public sealed record ViewTrackerViewModel(ViewTargetType ContentType, string ContentId);
