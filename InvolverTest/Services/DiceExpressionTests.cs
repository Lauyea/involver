using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Involver.Services.Judge;

using NUnit.Framework;

namespace InvolverTest.Services;

/// <summary>
/// 骰子算式的格式檢查：哪些寫法合法、哪些不合法，以及長度上限與更長的輸入要多久有結果。
/// 機率與留言格式的測試在 <see cref="JudgeCalculatorTests"/>。
/// </summary>
[TestFixture]
public class DiceExpressionTests
{
    /// <summary>
    /// 解析一個算式的時間上限。實際只要幾微秒，這個值只用來分辨「立刻有結果」和「一直算不完」。
    /// </summary>
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(2);

    [TestCase("D6", "1D6")]
    [TestCase("+D6", "1D6")]
    [TestCase("-D6", "-1D6")]
    [TestCase("+5", "5")]
    [TestCase("-5+2D6", "-5+2D6")]
    [TestCase("007", "7")]
    [TestCase("12D6", "12D6")]
    [TestCase("2D6-D4+10", "2D6-1D4+10")]
    [TestCase("100D2", "100D2")]
    [TestCase("100000", "100000")]
    [TestCase("1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2", "1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2+1D2")]
    public void TryParse_WithWellFormedTerms_ReturnsNormalizedText(string input, string expected)
    {
        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True, error);
            Assert.That(expression?.Text, Is.EqualTo(expected));
        });
    }

    // 骰子可以直接接在前一項後面，不寫正負號時當成相加
    [TestCase("2D6D8", "2D6+1D8")]
    [TestCase("D6D6", "1D6+1D6")]
    [TestCase("3D4D6D8", "3D4+1D6+1D8")]
    public void TryParse_WhenDiceFollowPreviousTermWithoutSign_AddsThem(string input, string expected)
    {
        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True, error);
            Assert.That(expression?.Text, Is.EqualTo(expected));
        });
    }

    [TestCase("+")]
    [TestCase("-")]
    [TestCase("D")]
    [TestCase("2D+3")]
    [TestCase("DD6")]
    [TestCase("2DD6")]
    [TestCase("++1")]
    [TestCase("+-1")]
    [TestCase("1+")]
    [TestCase("2D6+")]
    [TestCase("2D6+a")]
    [TestCase("a2D6")]
    [TestCase("2D6!")]
    [TestCase("1.5")]
    [TestCase("2D6+(3)")]
    public void TryParse_WithMalformedTerms_ReturnsFalse(string input)
    {
        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.False);
            Assert.That(expression, Is.Null);
            Assert.That(error, Is.Not.Empty);
        });
    }

    // 數字只接受 0 到 9；全形數字會先轉成半形（見 JudgeCalculatorTests），其他文字的數字不接受
    [TestCase("\u0663")]
    [TestCase("2D\u0666")]
    [TestCase("\u0662D6+3")]
    public void TryParse_WithDigitsFromOtherScripts_ReturnsFalse(string input)
    {
        var parsed = DiceExpression.TryParse(input, out _, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.False);
            Assert.That(error, Is.Not.Empty);
        });
    }

    [TestCaseSource(nameof(MaxLengthInputs))]
    public void TryParse_WithMaxLengthInput_ReturnsWithinTimeLimit(string input, bool expected)
    {
        Assert.That(input, Has.Length.EqualTo(DiceExpression.MaxLength));

        var parsed = !expected;
        // 在背景執行緒解析：檢查變慢時這個測試會失敗，而不是讓整個測試流程停住
        var thread = new Thread(() => parsed = DiceExpression.TryParse(input, out _, out _))
        {
            IsBackground = true
        };
        thread.Start();

        Assert.Multiple(() =>
        {
            Assert.That(thread.Join(TimeLimit), Is.True, $"解析超過 {TimeLimit.TotalSeconds} 秒：格式檢查的時間必須和長度成正比");
            Assert.That(parsed, Is.EqualTo(expected));
        });
    }

    // 原始輸入在長度上限以內時，空白與全形字元照常整理；數學用的粗體數字一個字佔兩個長度
    [TestCase("２Ｄ６　＋　３", "2D6+3")]
    [TestCase("\U0001D7D0D\U0001D7D4+\U0001D7D1", "2D6+3")]
    [TestCase(" 2 D 6 + 3 ", "2D6+3")]
    public void TryParse_WithSpacesAndWideCharacters_ReturnsNormalizedText(string input, string expected)
    {
        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True, error);
            Assert.That(expression?.Text, Is.EqualTo(expected));
        });
    }

    [TestCaseSource(nameof(MaxInputLengthInputs))]
    public void TryParse_WithInputAtMaxInputLength_ReturnsNormalizedText(string input, string expected)
    {
        Assert.That(input, Has.Length.EqualTo(DiceExpression.MaxInputLength));

        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.True, error);
            Assert.That(expression?.Text, Is.EqualTo(expected));
        });
    }

    [TestCaseSource(nameof(OverMaxInputLengthInputs))]
    public void TryParse_WithInputOverMaxInputLength_ReturnsFalse(string input)
    {
        Assert.That(input, Has.Length.GreaterThan(DiceExpression.MaxInputLength));

        var parsed = DiceExpression.TryParse(input, out var expression, out var error);

        Assert.Multiple(() =>
        {
            Assert.That(parsed, Is.False);
            Assert.That(expression, Is.Null);
            Assert.That(error, Does.Contain($"最長 {DiceExpression.MaxLength} 個字"));
        });
    }

    [TestCaseSource(nameof(VeryLongInputs))]
    public void TryParse_WithVeryLongInput_ReturnsFalseWithinTimeLimit(string input)
    {
        var parsed = true;
        // 在背景執行緒解析：檢查變慢時這個測試會失敗，而不是讓整個測試流程停住
        var thread = new Thread(() => parsed = DiceExpression.TryParse(input, out _, out _))
        {
            IsBackground = true
        };
        thread.Start();

        Assert.Multiple(() =>
        {
            Assert.That(thread.Join(TimeLimit), Is.True, $"解析超過 {TimeLimit.TotalSeconds} 秒：超過長度上限的輸入要立刻有結果");
            Assert.That(parsed, Is.False);
        });
    }

    /// <summary>
    /// 原始長度剛好是上限、整理後合法的算式
    /// </summary>
    private static IEnumerable<TestCaseData> MaxInputLengthInputs()
    {
        var max = DiceExpression.MaxInputLength;
        yield return new TestCaseData("2D6+3".PadRight(max), "2D6+3").SetArgDisplayNames("後面補空白");
        yield return new TestCaseData("2D6+3".PadLeft(max, '　'), "2D6+3").SetArgDisplayNames("前面補全形空白");
        yield return new TestCaseData(string.Join("   ", Repeat("+00001", DiceExpression.MaxLength).ToCharArray()) + "   ", "1+1+1+1+1+1+1+1+1+1")
            .SetArgDisplayNames("最長的算式，每個字後面三個空白");
    }

    /// <summary>
    /// 原始長度超過上限的輸入：不論整理後是什麼，都當成太長
    /// </summary>
    private static IEnumerable<TestCaseData> OverMaxInputLengthInputs()
    {
        var max = DiceExpression.MaxInputLength;
        yield return new TestCaseData("2D6+3".PadRight(max + 1)).SetArgDisplayNames("後面補空白，多一個字");
        yield return new TestCaseData(new string('1', max + 1)).SetArgDisplayNames("全部是數字，多一個字");
        yield return new TestCaseData(Repeat("2D6+", max * 2)).SetArgDisplayNames("重複的項目，兩倍長");
    }

    /// <summary>
    /// 遠超過長度上限的輸入，各種字元都有
    /// </summary>
    private static IEnumerable<TestCaseData> VeryLongInputs()
    {
        const int length = 200_000;
        yield return new TestCaseData(Repeat("2D6+", length)).SetArgDisplayNames("半形的算式");
        yield return new TestCaseData(Repeat("２Ｄ６＋", length)).SetArgDisplayNames("全形的算式");
        yield return new TestCaseData(new string(' ', length) + "2D6").SetArgDisplayNames("空白");
        yield return new TestCaseData("2D6" + new string('\u0301', length / 2) + new string('\u0316', length / 2)).SetArgDisplayNames("附加符號");
    }

    /// <summary>
    /// 長度剛好是上限的算式：合法的、最後一個字才不合法的，以及各種項目排法
    /// </summary>
    private static IEnumerable<TestCaseData> MaxLengthInputs()
    {
        var max = DiceExpression.MaxLength;
        yield return new TestCaseData(Repeat("+00001", max), true).SetArgDisplayNames("十個常數");
        yield return new TestCaseData(new string('1', max), false).SetArgDisplayNames("全部是數字");
        yield return new TestCaseData(new string('1', max - 1) + "!", false).SetArgDisplayNames("數字，最後一個字不合法");
        yield return new TestCaseData("D" + new string('1', max - 2) + "!", false).SetArgDisplayNames("一顆骰子，最後一個字不合法");
        yield return new TestCaseData(Repeat("+1", max - 1) + "!", false).SetArgDisplayNames("很多個常數，最後一個字不合法");
        yield return new TestCaseData(Repeat("D1", max - 1) + "!", false).SetArgDisplayNames("很多顆骰子，最後一個字不合法");
        yield return new TestCaseData(Repeat("-1D1", max - 1) + "!", false).SetArgDisplayNames("很多個減項，最後一個字不合法");
    }

    /// <summary>
    /// 重複 <paramref name="unit"/> 並截到指定長度
    /// </summary>
    private static string Repeat(string unit, int length)
    {
        return string.Concat(Enumerable.Repeat(unit, (length / unit.Length) + 1))[..length];
    }
}
