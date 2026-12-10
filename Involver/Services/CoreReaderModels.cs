namespace Involver.Services;

/// <summary>
/// 核心讀者候選名單的排序指標（Issue #340）
/// </summary>
public enum CoreReaderSort
{
    /// <summary>投票次數</summary>
    Votes,

    /// <summary>評論數</summary>
    Comments,

    /// <summary>追蹤天數</summary>
    FollowDays,

    /// <summary>Involve 的 In 幣</summary>
    Involving,
}

/// <summary>
/// 讀者在一個系列裡的參與指標
/// </summary>
/// <param name="ProfileId">讀者</param>
/// <param name="UserName">讀者名稱</param>
/// <param name="Votes">在系列的投票投過的票數（不含撤銷的票）</param>
/// <param name="Comments">在系列的小說、章節與文章留過的評論數（不含被封鎖的評論）</param>
/// <param name="FollowDays">追蹤系列裡小說的天數（取最早的追蹤）；沒有追蹤時為 0</param>
/// <param name="Involving">對系列作品 Involve 的 In 幣總額</param>
public sealed record CoreReaderMetrics(string ProfileId, string UserName, int Votes, int Comments, int FollowDays, decimal Involving)
{
    /// <summary>
    /// 達到任一個候選門檻
    /// </summary>
    public bool MeetsAnyThreshold =>
        Votes >= DataAccess.Common.Parameters.CoreReaderMinVotes
        || Comments >= DataAccess.Common.Parameters.CoreReaderMinComments
        || FollowDays >= DataAccess.Common.Parameters.CoreReaderMinFollowDays
        || Involving >= DataAccess.Common.Parameters.CoreReaderMinInvolving;
}

/// <summary>
/// 目前的核心讀者
/// </summary>
/// <param name="ProfileId">讀者</param>
/// <param name="UserName">讀者名稱</param>
/// <param name="CreatedAt">成為核心讀者的時間（UTC）</param>
/// <param name="Metrics">在系列裡的參與指標</param>
public sealed record CoreReaderMember(string ProfileId, string UserName, DateTime CreatedAt, CoreReaderMetrics Metrics);

/// <summary>
/// 作者的核心讀者管理頁資料
/// </summary>
/// <param name="SeriesId">系列 ID</param>
/// <param name="SeriesTitle">系列標題</param>
/// <param name="Members">目前的核心讀者，依成為核心讀者的時間</param>
/// <param name="Candidates">候選讀者（不含已經是核心讀者的人），依指定的指標排序</param>
public sealed record CoreReaderPageData(int SeriesId, string SeriesTitle, IReadOnlyList<CoreReaderMember> Members, IReadOnlyList<CoreReaderMetrics> Candidates);

/// <summary>
/// 讀者是核心讀者的系列
/// </summary>
/// <param name="SeriesId">系列 ID</param>
/// <param name="SeriesTitle">系列標題</param>
public sealed record CoreReaderSeries(int SeriesId, string SeriesTitle);
