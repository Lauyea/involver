using System;
using System.Linq;
using System.Threading;

using Involver.Services.Judge;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>
/// 判定助手的算式、機率與結果表
/// </summary>
[TestFixture]
public class JudgeCalculatorTests
{
    private const double Tolerance = 1e-9;

    [TestCase("2d6+3", "2D6+3")]
    [TestCase(" １０Ｄ１０ ＋ １９０ ", "10D10+190")]
    [TestCase("D20", "1D20")]
    [TestCase("340+10D10×150%", "340+10D10×1.5")]
    [TestCase("11D10*2", "11D10×2")]
    [TestCase("1D6-1", "1D6-1")]
    public void Parse_WithValidInput_ReturnsNormalizedText(string input, string expected)
    {
        var expression = DiceExpression.Parse(input);

        Assert.That(expression.Text, Is.EqualTo(expected));
    }

    [TestCase("")]
    [TestCase("2D")]
    [TestCase("abc")]
    [TestCase("101D6")]
    [TestCase("1D1001")]
    [TestCase("1D1")]
    [TestCase("2D6*0")]
    [TestCase("2D6*11")]
    [TestCase("60D10+60D10")]
    public void Parse_WithInvalidInput_ThrowsJudgeValidationException(string input)
    {
        Assert.Throws<JudgeValidationException>(() => DiceExpression.Parse(input));
    }

    [Test]
    public void GetDistribution_WhenTwoD6_MatchesKnownProbabilities()
    {
        var distribution = DiceExpression.Parse("2D6").GetDistribution();

        Assert.Multiple(() =>
        {
            Assert.That(distribution.Min, Is.EqualTo(2));
            Assert.That(distribution.Max, Is.EqualTo(12));
            Assert.That(distribution.Mean, Is.EqualTo(7).Within(Tolerance));
            Assert.That(distribution.ProbabilityAtLeast(7), Is.EqualTo(21d / 36).Within(Tolerance));
            Assert.That(distribution.Probabilities.Sum(), Is.EqualTo(1).Within(Tolerance));
        });
    }

    [Test]
    public void GetDistribution_WhenSubtractingDice_ShiftsRange()
    {
        var distribution = DiceExpression.Parse("1D6-1D6").GetDistribution();

        Assert.Multiple(() =>
        {
            Assert.That(distribution.Min, Is.EqualTo(-5));
            Assert.That(distribution.Max, Is.EqualTo(5));
            Assert.That(distribution.ProbabilityAtMost(0) - distribution.ProbabilityAtMost(-1), Is.EqualTo(6d / 36).Within(Tolerance));
        });
    }

    [Test]
    public void GetDistribution_WithMultiplier_FloorsEachValue()
    {
        var distribution = DiceExpression.Parse("1D3×150%").GetDistribution();

        // 1→1、2→3、3→4
        Assert.That(distribution.Values, Is.EqualTo(new[] { 1, 3, 4 }));
    }

    [TestCase("2D6-1D4+1D8+3", 1d)]
    [TestCase("1D8+2D6-1D4", 0.5d)]
    public void GetDistribution_WithMixedDice_MatchesEnumeratingEveryRoll(string expression, double multiplier)
    {
        // 逐一列出 2D6、1D4、1D8 的每一種擲法，和卷積的結果比對
        var constant = expression.EndsWith("+3", StringComparison.Ordinal) ? 3 : 0;
        var expected = (from a in Enumerable.Range(1, 6)
                        from b in Enumerable.Range(1, 6)
                        from c in Enumerable.Range(1, 4)
                        from d in Enumerable.Range(1, 8)
                        select (int)Math.Floor((a + b - c + d + constant) * multiplier))
            .GroupBy(v => v)
            .OrderBy(g => g.Key)
            .Select(g => (Value: g.Key, Probability: g.Count() / (6d * 6 * 4 * 8)))
            .ToList();

        var distribution = DiceExpression.Parse(multiplier == 1d ? expression : $"{expression}×{multiplier}").GetDistribution();

        Assert.Multiple(() =>
        {
            Assert.That(distribution.Values, Is.EqualTo(expected.Select(e => e.Value)));
            Assert.That(distribution.Probabilities, Is.EqualTo(expected.Select(e => e.Probability)).Within(Tolerance));
        });
    }

    [TestCase("100D1000")]
    [TestCase("100D1000×1.5")]
    public void GetDistribution_WithLargestExpression_AllocatesInProportionToItsLength(string expression)
    {
        var parsed = DiceExpression.Parse(expression);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var distribution = parsed.GetDistribution();

        // 每個數值配置固定的量（緩衝區、結果與累積機率），不隨骰數的平方成長
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.LessThan(distribution.Values.Count * 100L));
    }

    [Test]
    public void CalculateProbability_WhenTwoD50AtLeastNinety_IsFarBelowOneD100()
    {
        // 作者在 FIS 用 2D50 代替 1D100：「90 以上」實際只有 66/2500
        var result = JudgeCalculator.CalculateProbability(new ProbabilityRequest { Expression = "2D50", Target = 90 });

        Assert.Multiple(() =>
        {
            Assert.That(result.SuccessProbability, Is.EqualTo(66d / 2500).Within(Tolerance));
            Assert.That(result.Warnings, Has.Some.Contains("1D100"));
        });
    }

    [Test]
    public void CalculateProbability_WhenAtMost_CountsLowRolls()
    {
        var result = JudgeCalculator.CalculateProbability(new ProbabilityRequest { Expression = "1D20", Target = 5, Comparison = JudgeComparison.AtMost });

        Assert.Multiple(() =>
        {
            Assert.That(result.SuccessProbability, Is.EqualTo(0.25).Within(Tolerance));
            Assert.That(result.PlusOneSuccessProbability, Is.EqualTo(0.2).Within(Tolerance));
        });
    }

    [Test]
    public void CalculateProbability_WhenOpposed_SumsToOne()
    {
        var result = JudgeCalculator.CalculateProbability(new ProbabilityRequest { Expression = "200+10D10", OpponentExpression = "190+10D10" });

        Assert.Multiple(() =>
        {
            Assert.That(result.Opposed, Is.Not.Null);
            Assert.That(result.Opposed!.WinProbability, Is.EqualTo(0.769).Within(0.001));
            Assert.That(result.Opposed.WinProbability + result.Opposed.TieProbability + result.Opposed.LoseProbability, Is.EqualTo(1).Within(Tolerance));
            Assert.That(result.Opposed.PlusOneWinProbability, Is.GreaterThan(result.Opposed.WinProbability));
        });
    }

    [Test]
    public void CalculateProbability_WhenManyValues_GroupsBars()
    {
        var result = JudgeCalculator.CalculateProbability(new ProbabilityRequest { Expression = "60D10" });

        Assert.Multiple(() =>
        {
            Assert.That(result.Bars.Count, Is.LessThanOrEqualTo(JudgeCalculator.MaxBars));
            Assert.That(result.Bars.Sum(b => b.Probability), Is.EqualTo(1).Within(1e-6));
            Assert.That(result.CommentText, Is.EqualTo("Dice60D10"));
        });
    }

    [Test]
    public void CalculateProbability_WhenSidesOverNinetyNine_WarnsAboutCommentDice()
    {
        var result = JudgeCalculator.CalculateProbability(new ProbabilityRequest { Expression = "1D100" });

        Assert.That(result.Warnings, Has.Some.Contains("99D99"));
    }

    [Test]
    public void TryToCommentText_WithConstantAndDice_UsesSiteDiceCommand()
    {
        var supported = DiceExpression.Parse("190+10D10").TryToCommentText(out var text);

        Assert.Multiple(() =>
        {
            Assert.That(supported, Is.True);
            Assert.That(text, Is.EqualTo("190 + (Dice10D10)"));
        });
    }

    [Test]
    public void TryToCommentText_WithMultiplier_WrapsTermsInParentheses()
    {
        var supported = DiceExpression.Parse("2D6+1×1.5").TryToCommentText(out var text);

        Assert.Multiple(() =>
        {
            Assert.That(supported, Is.True);
            Assert.That(text, Is.EqualTo("((Dice02D06) + 1) ×1.5"));
        });
    }

    [Test]
    public void Allocate_WithWeights_GivesEveryOptionAtLeastOneFace()
    {
        var allocation = JudgeCalculator.Allocate([6, 2, 1], 9);

        Assert.Multiple(() =>
        {
            Assert.That(allocation.Sum(), Is.EqualTo(9));
            Assert.That(allocation, Is.EqualTo(new[] { 6, 2, 1 }));
        });
    }

    [Test]
    public void Allocate_WhenWeightsDoNotDivideEvenly_UsesAllFaces()
    {
        var allocation = JudgeCalculator.Allocate([1, 1, 1], 10);

        Assert.Multiple(() =>
        {
            Assert.That(allocation.Sum(), Is.EqualTo(10));
            Assert.That(allocation.Min(), Is.EqualTo(3));
        });
    }

    [Test]
    public void BuildOutcomeTable_WithCritical_ReservesLastFace()
    {
        var result = JudgeCalculator.BuildOutcomeTable(new OutcomeTableRequest
        {
            Sides = 10,
            IncludeCritical = true,
            Title = "結果",
            Options =
            [
                new OutcomeOption { Label = "成功找到突破口", Weight = 5 },
                new OutcomeOption { Label = "少年們來幫忙", Weight = 2 },
                new OutcomeOption { Label = "村長發現了", Weight = 2 }
            ]
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.Rows[0], Is.EqualTo(new OutcomeRow(1, 5, "成功找到突破口", 0.5, false)));
            Assert.That(result.Rows[^1].IsCritical, Is.True);
            Assert.That(result.Rows[^1].From, Is.EqualTo(10));
            Assert.That(result.CommentText, Does.StartWith("結果：【Dice01D10】"));
            Assert.That(result.CommentText, Does.Contain("1–5. 成功找到突破口"));
            Assert.That(result.CommentText, Does.Contain("10. 【Dice01D02】"));
        });
    }

    [Test]
    public void BuildOutcomeTable_WhenTooManyOptions_ThrowsJudgeValidationException()
    {
        var request = new OutcomeTableRequest
        {
            Sides = 4,
            IncludeCritical = true,
            Options = [.. Enumerable.Range(1, 4).Select(i => new OutcomeOption { Label = $"結果{i}", Weight = 1 })]
        };

        Assert.Throws<JudgeValidationException>(() => JudgeCalculator.BuildOutcomeTable(request));
    }

    [Test]
    public void BuildOutcomeTable_WhenHundredSides_UsesDiceTotal()
    {
        var result = JudgeCalculator.BuildOutcomeTable(new OutcomeTableRequest
        {
            Sides = 100,
            Options = [new OutcomeOption { Label = "成功", Weight = 3 }, new OutcomeOption { Label = "失敗", Weight = 7 }]
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.CommentText, Does.StartWith("【DiceTotal】"));
            Assert.That(result.Rows[0].To, Is.EqualTo(30));
            Assert.That(result.Warnings, Has.Some.Contains("介面擲骰"));
        });
    }
}
