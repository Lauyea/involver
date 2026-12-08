using System.ComponentModel.DataAnnotations;
using System.Reflection;

using DataAccess.Models;

namespace Involver.Models.ViewModels.Profiles;

/// <summary>
/// 每週任務的一個項目
/// </summary>
/// <param name="Label">任務名稱（取自 <see cref="Missions"/> 屬性的 Display 名稱）</param>
/// <param name="Done">這週是否已完成</param>
/// <param name="IsBonus">是否為「完成其他所有任務」的全勤獎勵</param>
public record WeeklyMissionItemViewModel(string Label, bool Done, bool IsBonus = false);

/// <summary>
/// 成就頁上的每週任務區塊，只有本人看得到
/// </summary>
public class WeeklyMissionsViewModel
{
    /// <summary>
    /// 任務項目，依顯示順序；全勤獎勵排在最後
    /// </summary>
    public required IReadOnlyList<WeeklyMissionItemViewModel> Items { get; init; }

    /// <summary>
    /// 每個任務獎勵的虛擬 In 幣
    /// </summary>
    public int AwardCoins { get; init; } = DataAccess.Common.Parameters.MissionAwardCoins;

    /// <summary>
    /// 一般任務的數量（不含全勤獎勵）
    /// </summary>
    public int Count => Items.Count(i => !i.IsBonus);

    /// <summary>
    /// 已完成的一般任務數量（不含全勤獎勵）
    /// </summary>
    public int DoneCount => Items.Count(i => i.Done && !i.IsBonus);

    /// <summary>
    /// 依任務旗標建立每週任務區塊；沒有任務資料時視為全部未完成
    /// </summary>
    /// <param name="missions">使用者的任務旗標</param>
    /// <returns>每週任務區塊</returns>
    public static WeeklyMissionsViewModel From(Missions missions) => new()
    {
        Items =
        [
            Item(nameof(Missions.WatchArticle), missions?.WatchArticle),
            Item(nameof(Missions.Vote), missions?.Vote),
            Item(nameof(Missions.LeaveComment), missions?.LeaveComment),
            Item(nameof(Missions.ViewAnnouncement), missions?.ViewAnnouncement),
            Item(nameof(Missions.ShareCreation), missions?.ShareCreation),
            Item(nameof(Missions.BeAgreed), missions?.BeAgreed),
            Item(nameof(Missions.DailyLogin), missions?.DailyLogin),
            Item(nameof(Missions.CompleteOtherMissions), missions?.CompleteOtherMissions, isBonus: true),
        ],
    };

    /// <summary>
    /// 建立一個任務項目，名稱取自 <see cref="Missions"/> 屬性的 Display 名稱
    /// </summary>
    private static WeeklyMissionItemViewModel Item(string property, bool? done, bool isBonus = false) => new(
        typeof(Missions).GetProperty(property)?.GetCustomAttribute<DisplayAttribute>()?.Name ?? property,
        done ?? false,
        isBonus);
}
