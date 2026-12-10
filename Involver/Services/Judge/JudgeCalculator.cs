#nullable enable

using System.Globalization;
using System.Text;

namespace Involver.Services.Judge;

/// <summary>
/// 判定機率與結果表：全部是精確計算，不擲骰
/// </summary>
public static class JudgeCalculator
{
    /// <summary>
    /// 分布圖最多幾根長條，數值更多時合併成區間
    /// </summary>
    public const int MaxBars = 60;

    /// <summary>
    /// 結果表最多幾個選項
    /// </summary>
    public const int MaxOptions = 20;

    /// <summary>
    /// 結果表的骰子最多幾面
    /// </summary>
    public const int MaxTableSides = 100;

    /// <summary>
    /// 權重上限
    /// </summary>
    public const int MaxWeight = 100;

    /// <summary>
    /// 選項與標題的長度上限
    /// </summary>
    public const int MaxLabelLength = 60;

    /// <summary>
    /// 計算判定的機率分布、成功率與對抗勝率
    /// </summary>
    /// <param name="request">算式、門檻與對手</param>
    /// <returns>計算結果</returns>
    public static ProbabilityResult CalculateProbability(ProbabilityRequest request)
    {
        var expression = DiceExpression.Parse(request.Expression, "算式");
        var distribution = expression.GetDistribution();
        var warnings = new List<string>();

        double? success = null;
        double? plusOne = null;
        if (request.Target is int target)
        {
            success = SuccessProbability(distribution, request.Comparison, target, 0);
            plusOne = SuccessProbability(distribution, request.Comparison, target, 1);
        }

        OpposedResult? opposed = null;
        if (!string.IsNullOrWhiteSpace(request.OpponentExpression))
        {
            var opponent = DiceExpression.Parse(request.OpponentExpression, "對手的算式");
            opposed = CalculateOpposed(distribution, opponent.GetDistribution(), opponent.Text);
        }

        AddDistributionWarnings(expression, warnings);
        if (!expression.TryToCommentText(out var commentText))
        {
            warnings.Add("網站留言的文字擲骰最多 99D99。超過的骰子請用留言下方的介面擲骰，並在內文寫 DiceTotal 顯示總和。");
        }

        return new ProbabilityResult
        {
            Expression = expression.Text,
            Min = distribution.Min,
            Max = distribution.Max,
            Mean = distribution.Mean,
            StandardDeviation = distribution.StandardDeviation,
            Bars = BuildBars(distribution),
            SuccessProbability = success,
            PlusOneSuccessProbability = plusOne,
            Opposed = opposed,
            CommentText = commentText,
            Warnings = warnings
        };
    }

    /// <summary>
    /// 對抗判定：雙方各擲一次比大小
    /// </summary>
    /// <param name="mine">我方的分布</param>
    /// <param name="opponent">對手的分布</param>
    /// <param name="opponentText">對手的算式文字</param>
    /// <returns>勝、平、負的機率，以及我方 +1 時的勝率</returns>
    public static OpposedResult CalculateOpposed(DiceDistribution mine, DiceDistribution opponent, string opponentText)
    {
        var win = 0d;
        var tie = 0d;
        var plusOneWin = 0d;
        for (var i = 0; i < mine.Values.Count; i++)
        {
            var value = mine.Values[i];
            var p = mine.Probabilities[i];
            var below = opponent.ProbabilityAtMost(value - 1);
            var atMost = opponent.ProbabilityAtMost(value);
            win += p * below;
            tie += p * (atMost - below);
            plusOneWin += p * atMost;
        }

        return new OpposedResult(opponentText, win, tie, Math.Max(0d, 1d - win - tie), plusOneWin);
    }

    /// <summary>
    /// 依權重產生結果表：每個選項至少一面，其餘依最大餘數法分配
    /// </summary>
    /// <param name="request">面數、選項與權重</param>
    /// <returns>結果表與可以貼到留言的文字</returns>
    public static OutcomeTableResult BuildOutcomeTable(OutcomeTableRequest request)
    {
        if (request.Sides < 2 || request.Sides > MaxTableSides)
        {
            throw new JudgeValidationException($"骰子的面數要在 2 到 {MaxTableSides} 之間。");
        }

        var options = (request.Options ?? [])
            .Where(o => o is not null && !string.IsNullOrWhiteSpace(o.Label))
            .Select(o => new OutcomeOption { Label = o.Label.Trim(), Weight = o.Weight })
            .ToList();

        if (options.Count == 0)
        {
            throw new JudgeValidationException("至少要有一個結果。");
        }

        if (options.Count > MaxOptions)
        {
            throw new JudgeValidationException($"結果最多 {MaxOptions} 個。");
        }

        if (options.Any(o => o.Label.Length > MaxLabelLength))
        {
            throw new JudgeValidationException($"每個結果最長 {MaxLabelLength} 個字。");
        }

        if (options.Any(o => o.Weight < 1 || o.Weight > MaxWeight))
        {
            throw new JudgeValidationException($"權重要在 1 到 {MaxWeight} 之間。");
        }

        var faces = request.Sides - (request.IncludeCritical ? 1 : 0);
        if (options.Count > faces)
        {
            throw new JudgeValidationException($"{options.Count} 個結果放不進 {faces} 面，請改用面數更多的骰子。");
        }

        var allocation = Allocate(options.Select(o => o.Weight).ToList(), faces);
        var warnings = new List<string>();
        var totalWeight = options.Sum(o => o.Weight);
        for (var i = 0; i < options.Count; i++)
        {
            var wanted = (double)options[i].Weight / totalWeight;
            var actual = (double)allocation[i] / request.Sides;
            if (Math.Abs(wanted * faces / request.Sides - actual) >= 0.05)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture,
                    $"「{options[i].Label}」想要約 {wanted * faces / request.Sides:P0}，{request.Sides} 面只能做到 {actual:P0}；要更精準可以改用 1D20 或 1D100。"));
            }
        }

        var rows = new List<OutcomeRow>();
        var face = 1;
        for (var i = 0; i < options.Count; i++)
        {
            rows.Add(new OutcomeRow(face, face + allocation[i] - 1, options[i].Label, (double)allocation[i] / request.Sides, false));
            face += allocation[i];
        }

        if (request.IncludeCritical)
        {
            rows.Add(new OutcomeRow(request.Sides, request.Sides, "大成功／大失敗（再擲 1D2）", 1d / request.Sides, true));
        }

        var title = request.Title?.Trim();
        if (title is { Length: > MaxLabelLength })
        {
            throw new JudgeValidationException($"標題最長 {MaxLabelLength} 個字。");
        }

        var commentText = BuildTableCommentText(title, request.Sides, rows, warnings);
        return new OutcomeTableResult { Sides = request.Sides, Rows = rows, CommentText = commentText, Warnings = warnings };
    }

    /// <summary>
    /// 產生結果表的留言文字：第一行是選結果的擲骰，接著每一列一行
    /// </summary>
    /// <param name="title">標題，可以是空白</param>
    /// <param name="sides">選結果的骰子面數</param>
    /// <param name="rows">表格的每一列</param>
    /// <param name="warnings">留言擲骰不支援時加入提醒</param>
    /// <returns>留言文字</returns>
    public static string BuildTableCommentText(string? title, int sides, IReadOnlyList<OutcomeRow> rows, List<string>? warnings = null)
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrEmpty(title))
        {
            builder.Append(title).Append('：');
        }

        if (sides <= DiceExpression.MaxCommentDiceValue)
        {
            builder.Append(CultureInfo.InvariantCulture, $"【Dice01D{sides:D2}】");
        }
        else
        {
            builder.Append("【DiceTotal】");
            warnings?.Add($"網站留言的文字擲骰最多 99 面。請用留言下方的介面擲骰（1 次、{sides} 面），【DiceTotal】會換成擲出的點數。");
        }

        builder.AppendLine();
        foreach (var row in rows)
        {
            builder.Append(row.From == row.To
                ? row.From.ToString(CultureInfo.InvariantCulture)
                : string.Create(CultureInfo.InvariantCulture, $"{row.From}–{row.To}"));
            builder.Append(". ");
            builder.AppendLine(row.IsCritical ? "【Dice01D02】（1. 大成功　2. 大失敗）" : row.Label);
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 依權重把面數分給每個選項：每個至少一面，其餘依最大餘數法
    /// </summary>
    /// <param name="weights">權重</param>
    /// <param name="faces">可以分配的面數</param>
    /// <returns>每個選項分到的面數</returns>
    public static int[] Allocate(IReadOnlyList<int> weights, int faces)
    {
        var allocation = Enumerable.Repeat(1, weights.Count).ToArray();
        var remaining = faces - weights.Count;
        if (remaining <= 0)
        {
            return allocation;
        }

        var total = (double)weights.Sum();

        // 先算每個選項「理想上」該有幾面，扣掉保底的一面後分配剩下的
        var ideal = weights.Select(w => w / total * faces).ToArray();
        var extra = ideal.Select(x => Math.Max(0d, x - 1d)).ToArray();
        var extraTotal = extra.Sum();
        var shares = extra.Select(x => extraTotal > 0 ? x / extraTotal * remaining : (double)remaining / weights.Count).ToArray();

        var given = 0;
        for (var i = 0; i < shares.Length; i++)
        {
            var whole = (int)Math.Floor(shares[i]);
            allocation[i] += whole;
            given += whole;
        }

        var order = shares
            .Select((share, index) => (Remainder: share - Math.Floor(share), Weight: weights[index], Index: index))
            .OrderByDescending(x => x.Remainder)
            .ThenByDescending(x => x.Weight)
            .ThenBy(x => x.Index)
            .ToList();

        for (var i = 0; given < remaining; i = (i + 1) % order.Count)
        {
            allocation[order[i].Index]++;
            given++;
        }

        return allocation;
    }

    /// <summary>
    /// 成功機率；offset 是擲出的數值額外加上的值（用來算 +1 的影響）
    /// </summary>
    private static double SuccessProbability(DiceDistribution distribution, JudgeComparison comparison, int target, int offset)
    {
        return comparison == JudgeComparison.AtLeast
            ? distribution.ProbabilityAtLeast(target - offset)
            : distribution.ProbabilityAtMost(target - offset);
    }

    /// <summary>
    /// 產生分布圖的長條；數值超過 <see cref="MaxBars"/> 個時，合併成寬度相同的區間
    /// </summary>
    private static List<DistributionBar> BuildBars(DiceDistribution distribution)
    {
        var bars = new List<DistributionBar>();
        var range = distribution.Max - distribution.Min + 1;
        var width = (int)Math.Ceiling(range / (double)MaxBars);
        if (width <= 1 && distribution.Values.Count <= MaxBars)
        {
            for (var i = 0; i < distribution.Values.Count; i++)
            {
                bars.Add(new DistributionBar(distribution.Values[i], distribution.Values[i], distribution.Probabilities[i]));
            }

            return bars;
        }

        width = Math.Max(width, 1);
        for (var from = distribution.Min; from <= distribution.Max; from += width)
        {
            var to = Math.Min(distribution.Max, from + width - 1);
            var probability = distribution.ProbabilityAtMost(to) - distribution.ProbabilityAtMost(from - 1);
            bars.Add(new DistributionBar(from, to, Math.Max(0d, probability)));
        }

        return bars;
    }

    /// <summary>
    /// 多顆骰子相加時，提醒作者分布不平均
    /// </summary>
    private static void AddDistributionWarnings(DiceExpression expression, List<string> warnings)
    {
        var dice = expression.Terms.Where(t => t.IsDice).ToList();
        if (dice.Sum(t => t.Count) <= 1)
        {
            return;
        }

        var sidesTotal = dice.Sum(t => t.Count * t.Sides);
        var hint = sidesTotal is >= 90 and <= 110 && dice.Count == 1
            ? string.Create(CultureInfo.InvariantCulture, $"想要 1 到 {sidesTotal} 每個數字機率相同，請改用 1D{sidesTotal}（文字指令最多 99 面，100 面請用留言下方的介面擲骰）。")
            : "想要每個數字機率相同，請只用一顆骰子。";
        warnings.Add($"多顆骰子相加時，中間的數值比兩端常見，門檻設在兩端附近的機率會比直覺低很多。{hint}");
    }
}
