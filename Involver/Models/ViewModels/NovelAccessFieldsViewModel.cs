using DataAccess.Common;

namespace Involver.Models.ViewModels;

/// <summary>
/// 小說新增、編輯頁的可見度與發言設定（Issue #396）
/// </summary>
/// <param name="Visibility">誰能看</param>
/// <param name="CommentPolicy">誰能發言</param>
/// <param name="NovelId">編輯中的小說，用來連到作品頁的成員名單；新增時為 null</param>
public sealed record NovelAccessFieldsViewModel(NovelVisibility Visibility, NovelCommentPolicy CommentPolicy, int? NovelId = null);
