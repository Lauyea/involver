#nullable enable

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Involver.Services.Judge;

/// <summary>
/// 判定助手的輸入不合法（算式看不懂、超過上限等），訊息會直接顯示給作者
/// </summary>
/// <param name="message">繁體中文的錯誤說明</param>
public sealed class JudgeValidationException(string message) : Exception(message);

/// <summary>
/// 門檻判定的比較方式
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<JudgeComparison>))]
public enum JudgeComparison
{
    /// <summary>
    /// 擲出的數值大於等於門檻就成功
    /// </summary>
    AtLeast,

    /// <summary>
    /// 擲出的數值小於等於門檻就成功
    /// </summary>
    AtMost
}

/// <summary>
/// 計算判定機率的請求
/// </summary>
public class ProbabilityRequest
{
    /// <summary>
    /// 骰子算式，例如 <c>2D6+3</c>
    /// </summary>
    [StringLength(DiceExpression.MaxInputLength, ErrorMessage = "算式太長。")]
    public string Expression { get; set; } = string.Empty;

    /// <summary>
    /// 成功的門檻；不填時只算分布
    /// </summary>
    public int? Target { get; set; }

    /// <summary>
    /// 比較方式
    /// </summary>
    public JudgeComparison Comparison { get; set; } = JudgeComparison.AtLeast;

    /// <summary>
    /// 對抗判定的對手算式；有填時另外算出勝率
    /// </summary>
    [StringLength(DiceExpression.MaxInputLength, ErrorMessage = "對手的算式太長。")]
    public string? OpponentExpression { get; set; }
}

/// <summary>
/// 機率分布圖的一根長條
/// </summary>
/// <param name="From">這一條包含的最小值</param>
/// <param name="To">這一條包含的最大值</param>
/// <param name="Probability">落在這一條的機率</param>
public record DistributionBar(int From, int To, double Probability);

/// <summary>
/// 對抗判定的結果
/// </summary>
/// <param name="OpponentExpression">整理過的對手算式</param>
/// <param name="WinProbability">我方擲出的數值比對手大的機率</param>
/// <param name="TieProbability">平手的機率</param>
/// <param name="LoseProbability">我方比對手小的機率</param>
/// <param name="PlusOneWinProbability">我方算式 +1 時的勝率，用來看每一點的份量</param>
public record OpposedResult(
    string OpponentExpression,
    double WinProbability,
    double TieProbability,
    double LoseProbability,
    double PlusOneWinProbability);

/// <summary>
/// 判定機率的計算結果
/// </summary>
public class ProbabilityResult
{
    /// <summary>
    /// 整理過的算式
    /// </summary>
    public string Expression { get; init; } = string.Empty;

    /// <summary>
    /// 最小值
    /// </summary>
    public int Min { get; init; }

    /// <summary>
    /// 最大值
    /// </summary>
    public int Max { get; init; }

    /// <summary>
    /// 平均值
    /// </summary>
    public double Mean { get; init; }

    /// <summary>
    /// 標準差
    /// </summary>
    public double StandardDeviation { get; init; }

    /// <summary>
    /// 分布圖，數值多時合併成區間
    /// </summary>
    public IReadOnlyList<DistributionBar> Bars { get; init; } = [];

    /// <summary>
    /// 成功的機率；沒有門檻時為 null
    /// </summary>
    public double? SuccessProbability { get; init; }

    /// <summary>
    /// 擲出的數值 +1 時的成功機率；沒有門檻時為 null
    /// </summary>
    public double? PlusOneSuccessProbability { get; init; }

    /// <summary>
    /// 對抗判定的結果；沒有對手時為 null
    /// </summary>
    public OpposedResult? Opposed { get; init; }

    /// <summary>
    /// 可以貼到留言、由網站擲骰的文字
    /// </summary>
    public string CommentText { get; init; } = string.Empty;

    /// <summary>
    /// 提醒事項，例如多顆骰子相加的分布不平均、留言擲骰不支援的骰子
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// 結果表的一個選項
/// </summary>
public class OutcomeOption
{
    /// <summary>
    /// 結果的說明，例如「成功找到突破口」
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// 權重：數字越大越容易出現
    /// </summary>
    public int Weight { get; set; } = 1;
}

/// <summary>
/// 產生結果表的請求
/// </summary>
public class OutcomeTableRequest
{
    /// <summary>
    /// 選結果用的骰子面數，例如 10 表示 1D10
    /// </summary>
    public int Sides { get; set; } = 10;

    /// <summary>
    /// 選項與權重
    /// </summary>
    public List<OutcomeOption> Options { get; set; } = [];

    /// <summary>
    /// 是否把最後一面留給大成功／大失敗（再擲 1D2）
    /// </summary>
    public bool IncludeCritical { get; set; }

    /// <summary>
    /// 表格標題，會放在留言文字的第一行
    /// </summary>
    public string? Title { get; set; }
}

/// <summary>
/// 結果表的一列
/// </summary>
/// <param name="From">對應的第一個點數</param>
/// <param name="To">對應的最後一個點數</param>
/// <param name="Label">結果</param>
/// <param name="Probability">出現的機率</param>
/// <param name="IsCritical">是否為大成功／大失敗那一面</param>
public record OutcomeRow(int From, int To, string Label, double Probability, bool IsCritical);

/// <summary>
/// 產生的結果表
/// </summary>
public class OutcomeTableResult
{
    /// <summary>
    /// 選結果用的骰子面數
    /// </summary>
    public int Sides { get; init; }

    /// <summary>
    /// 表格的每一列，依點數排列
    /// </summary>
    public IReadOnlyList<OutcomeRow> Rows { get; init; } = [];

    /// <summary>
    /// 可以貼到留言、由網站擲骰的文字
    /// </summary>
    public string CommentText { get; init; } = string.Empty;

    /// <summary>
    /// 提醒事項，例如權重被調整、留言擲骰不支援的面數
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
