using System.ComponentModel.DataAnnotations;
using System.Reflection;

using DataAccess.Common;
using DataAccess.Models;

namespace Involver.Services;

/// <summary>
/// 完成任務時給使用者看的提示文字（Issue #300）。
/// 文字統一在這裡產生，提示區塊才能認出這是任務訊息，附上「查看任務」連到成就頁的任務區塊
/// </summary>
public static class MissionMessages
{
    /// <summary>
    /// 每週任務訊息的開頭
    /// </summary>
    private const string WeeklyPrefix = "每週任務：";

    /// <summary>
    /// 每日登入訊息的開頭
    /// </summary>
    private const string DailyLoginPrefix = "每日登入 已完成";

    /// <summary>
    /// 成就頁上每週任務區塊的錨點
    /// </summary>
    public const string Fragment = "missions";

    /// <summary>
    /// 完成任務的提示文字，例如「每週任務：投一次票 已完成，獲得 5 虛擬 In 幣。」
    /// </summary>
    /// <param name="mission">完成的任務</param>
    /// <returns>提示文字</returns>
    public static string Completed(MissionType mission) => mission == MissionType.DailyLogin
        ? $"{DailyLoginPrefix}，獲得 {Parameters.MissionAwardCoins} 虛擬 In 幣。"
        : $"{WeeklyPrefix}{Label(mission.ToString())} 已完成，獲得 {Parameters.MissionAwardCoins} 虛擬 In 幣。";

    /// <summary>
    /// 提示文字是否為完成任務的訊息（由 <see cref="Completed"/> 產生）
    /// </summary>
    /// <param name="message">提示文字</param>
    /// <returns>是任務訊息時為 true</returns>
    public static bool IsMissionMessage(string message) =>
        !string.IsNullOrEmpty(message)
            && (message.StartsWith(WeeklyPrefix, StringComparison.Ordinal) || message.StartsWith(DailyLoginPrefix, StringComparison.Ordinal));

    /// <summary>
    /// 任務名稱，取自 <see cref="Missions"/> 屬性的 Display 名稱
    /// </summary>
    /// <param name="property"><see cref="Missions"/> 的屬性名稱（與 <see cref="MissionType"/> 的名稱相同）</param>
    /// <returns>任務名稱；找不到 Display 名稱時回傳屬性名稱</returns>
    public static string Label(string property) =>
        typeof(Missions).GetProperty(property)?.GetCustomAttribute<DisplayAttribute>()?.Name ?? property;
}
