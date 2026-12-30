namespace Involver.Models.ViewModels;

/// <summary>
/// 404 畫面（_NotFoundPanelPartial）要顯示的文字
/// </summary>
/// <param name="Title">標題</param>
/// <param name="Text">說明可能的原因</param>
public record NotFoundPanel(string Title, string Text);
