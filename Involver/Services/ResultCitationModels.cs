namespace Involver.Services;

/// <summary>
/// 影響回流通知的一位讀者（Issue #340）
/// </summary>
/// <param name="ReaderId">讀者</param>
/// <param name="SideStoryTitle">支線標題</param>
/// <param name="VotingTitle">投票標題；只有 Involve 過支線時為 null</param>
/// <param name="OptionContent">讀者選的、被選中的選項；只有 Involve 過支線時為 null</param>
public sealed record CitationNotice(string ReaderId, string SideStoryTitle, string VotingTitle, string OptionContent);

/// <summary>
/// 可以引用的支線結果，或已經引用的結果
/// </summary>
/// <param name="Value">表單值：投票為 v:ID，整條支線為 n:ID</param>
/// <param name="Label">顯示文字，例如「第 2 集〈要和哪個勢力結盟？〉：被選中的是「北方」」</param>
/// <param name="Url">支線的投票或小說頁</param>
public sealed record CitationOption(string Value, string Label, string Url);

/// <summary>
/// 一條正典支線與它可以引用的結果
/// </summary>
/// <param name="NovelId">支線小說 ID</param>
/// <param name="Title">支線標題</param>
/// <param name="Options">整條支線，加上已結束的投票</param>
public sealed record CitationSideStory(int NovelId, string Title, IReadOnlyList<CitationOption> Options);

/// <summary>
/// 已經引用的結果
/// </summary>
/// <param name="CitationId">引用紀錄 ID</param>
/// <param name="SideStoryTitle">支線標題</param>
/// <param name="Option">引用的結果</param>
/// <param name="IsOutdated">標記之後支線改了定位、不再公開，或投票已經沒有有效票，現在不能再引用；仍然列出來，作者才能取消</param>
public sealed record CitationView(int CitationId, string SideStoryTitle, CitationOption Option, bool IsOutdated = false);

/// <summary>
/// 作者標記引用的頁面
/// </summary>
/// <param name="EpisodeId">主線章節 ID</param>
/// <param name="EpisodeTitle">主線章節標題</param>
/// <param name="NovelId">主線小說 ID</param>
/// <param name="NovelTitle">主線小說標題</param>
/// <param name="SeriesId">系列 ID；小說已經不在系列裡時為 null</param>
/// <param name="SeriesTitle">系列標題；小說已經不在系列裡時為 null</param>
/// <param name="CanCite">小說現在是系列的主線，可以標記新的引用；false 時只能取消之前標記的</param>
/// <param name="Citations">已經引用的結果</param>
/// <param name="SideStories">可以引用的正典支線（不含已經引用的結果）</param>
public sealed record CitationEditor(
    int EpisodeId,
    string EpisodeTitle,
    int NovelId,
    string NovelTitle,
    int? SeriesId,
    string SeriesTitle,
    bool CanCite,
    IReadOnlyList<CitationView> Citations,
    IReadOnlyList<CitationSideStory> SideStories);

/// <summary>
/// 主線章節末尾顯示的引用
/// </summary>
/// <param name="SideStoryId">支線小說 ID</param>
/// <param name="SideStoryTitle">支線標題</param>
/// <param name="Label">引用的結果；引用整條支線時為 null</param>
/// <param name="Url">投票所在的章節或支線小說頁</param>
public sealed record EpisodeCitationLink(int SideStoryId, string SideStoryTitle, string Label, string Url);

/// <summary>
/// 標記引用的結果
/// </summary>
/// <param name="ErrorMessage">失敗原因；成功時為 null</param>
/// <param name="NotifiedCount">通知了幾位讀者</param>
public sealed record CitationResult(string ErrorMessage, int NotifiedCount = 0)
{
    /// <summary>
    /// 是否成功
    /// </summary>
    public bool Succeeded => ErrorMessage == null;
}
