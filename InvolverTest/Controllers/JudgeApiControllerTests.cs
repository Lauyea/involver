using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using System.Text.Json;

using Involver.Controllers;
using Involver.Services.Judge;

using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

using NUnit.Framework;

namespace InvolverTest.Controllers;

/// <summary>
/// 判定助手 API 的請求限制：算式欄位的長度上限，以及請求內容的大小上限。
/// 計算結果的測試在 <see cref="InvolverTest.Services.JudgeCalculatorTests"/>。
/// </summary>
[TestFixture]
public class JudgeApiControllerTests
{
    [TestCase(DiceExpression.MaxInputLength, true)]
    [TestCase(DiceExpression.MaxInputLength + 1, false)]
    public void ProbabilityRequest_ExpressionLength_IsLimitedToMaxInputLength(int length, bool isValid)
    {
        var request = new ProbabilityRequest { Expression = new string('1', length) };

        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request), null, validateAllProperties: true), Is.EqualTo(isValid));
    }

    [TestCase(DiceExpression.MaxInputLength, true)]
    [TestCase(DiceExpression.MaxInputLength + 1, false)]
    public void ProbabilityRequest_OpponentExpressionLength_IsLimitedToMaxInputLength(int length, bool isValid)
    {
        var request = new ProbabilityRequest { Expression = "2D6", OpponentExpression = new string('1', length) };

        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request), null, validateAllProperties: true), Is.EqualTo(isValid));
    }

    [TestCase(nameof(JudgeApiController.CreateProbability), JudgeApiController.MaxProbabilityRequestBytes)]
    [TestCase(nameof(JudgeApiController.CreateTable), JudgeApiController.MaxTableRequestBytes)]
    public void RequestSizeLimit_OnEveryAction_UsesItsOwnLimit(string actionName, long expected)
    {
        var action = typeof(JudgeApiController).GetMethod(actionName);
        var limit = action?.GetCustomAttribute<RequestSizeLimitAttribute>() as IRequestSizeLimitMetadata;

        Assert.That(limit?.MaxRequestBodySize, Is.EqualTo(expected));
    }

    [Test]
    public void MaxTableRequestBytes_WithLongestAllowedRequest_IsLargeEnough()
    {
        // 選項與標題都寫滿，System.Text.Json 預設把每個字寫成 \uXXXX（6 個位元組）
        var request = new OutcomeTableRequest
        {
            Sides = JudgeCalculator.MaxTableSides,
            Options = Enumerable.Range(0, JudgeCalculator.MaxOptions)
                .Select(_ => new OutcomeOption { Label = new string('字', JudgeCalculator.MaxLabelLength), Weight = JudgeCalculator.MaxWeight })
                .ToList(),
            IncludeCritical = true,
            Title = new string('字', JudgeCalculator.MaxLabelLength),
        };

        var body = JsonSerializer.SerializeToUtf8Bytes(request);

        Assert.Multiple(() =>
        {
            Assert.That(() => JudgeCalculator.BuildOutcomeTable(request), Throws.Nothing, "是可以產生結果表的請求");
            Assert.That(body, Has.Length.LessThanOrEqualTo(JudgeApiController.MaxTableRequestBytes));
        });
    }

    [Test]
    public void MaxProbabilityRequestBytes_WithLongestAllowedRequest_IsLargeEnough()
    {
        // 兩個算式都是長度上限的全形字，System.Text.Json 預設把每個字寫成 \uXXXX（6 個位元組），是同樣內容最長的寫法
        var request = new ProbabilityRequest
        {
            Expression = new string('１', DiceExpression.MaxInputLength),
            Target = int.MinValue,
            Comparison = JudgeComparison.AtMost,
            OpponentExpression = new string('１', DiceExpression.MaxInputLength)
        };

        var body = JsonSerializer.SerializeToUtf8Bytes(request);

        Assert.Multiple(() =>
        {
            Assert.That(body, Has.Length.GreaterThan(DiceExpression.MaxInputLength * 6 * 2), "預期每個字都寫成跳脫寫法");
            Assert.That(body, Has.Length.LessThanOrEqualTo(JudgeApiController.MaxProbabilityRequestBytes));
        });
    }
}
