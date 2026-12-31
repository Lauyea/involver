#nullable enable

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Involver.Services.Judge;

/// <summary>
/// 骰子算式，例如 <c>2D6+3</c>、<c>190+10D10</c>、<c>11D10*2</c>、<c>(340+10D10)×150%</c> 的簡化寫法 <c>340+10D10×150%</c>。
/// 由加減的項目（<c>NDS</c> 或整數）組成，最後可以接一個倍率，倍率套用在總和上並無條件捨去。
/// </summary>
public sealed partial class DiceExpression
{
    /// <summary>
    /// 一個算式最多幾顆骰子
    /// </summary>
    public const int MaxDiceCount = 100;

    /// <summary>
    /// 骰子最多幾面
    /// </summary>
    public const int MaxSides = 1000;

    /// <summary>
    /// 算式最多幾個項目
    /// </summary>
    public const int MaxTerms = 10;

    /// <summary>
    /// 常數的絕對值上限
    /// </summary>
    public const int MaxConstant = 100_000;

    /// <summary>
    /// 倍率上限
    /// </summary>
    public const decimal MaxMultiplier = 10m;

    /// <summary>
    /// 算式字串的長度上限
    /// </summary>
    public const int MaxLength = 60;

    /// <summary>
    /// 原始輸入的長度上限（<see cref="string.Length"/>，也就是 UTF-16 的單位數），超過就不整理、直接回報太長。
    /// 整理後最多 <see cref="MaxLength"/> 個字，其中每個字在原始輸入最多佔 2 個單位（例如數學用的粗體數字），
    /// 所以不算空白最多是 2 倍；另外留同樣的長度給空白，合計 4 倍。
    /// 前端 wwwroot/js/tools/judge-engine.js 的 MAX_INPUT_LENGTH 用同一個值，要一起修改。
    /// </summary>
    public const int MaxInputLength = MaxLength * 4;

    /// <summary>
    /// 網站留言的文字擲骰指令（DiceNNDSS）能表示的最大次數與面數
    /// </summary>
    public const int MaxCommentDiceValue = 99;

    /// <summary>
    /// 建立算式
    /// </summary>
    private DiceExpression(string text, IReadOnlyList<DiceTerm> terms, decimal multiplier)
    {
        Text = text;
        Terms = terms;
        Multiplier = multiplier;
    }

    /// <summary>
    /// 整理過的算式文字，例如 <c>190+10D10</c>
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// 加減的項目
    /// </summary>
    public IReadOnlyList<DiceTerm> Terms { get; }

    /// <summary>
    /// 套用在總和上的倍率，1 表示沒有倍率
    /// </summary>
    public decimal Multiplier { get; }

    /// <summary>
    /// 算式裡骰子的總數
    /// </summary>
    public int DiceCount => Terms.Sum(t => t.Count);

    /// <summary>
    /// 解析算式；格式錯誤或超過上限時丟出 <see cref="JudgeValidationException"/>
    /// </summary>
    /// <param name="input">算式，例如 <c>2D6+3</c>；接受全形的加減乘號與 d／D，原始長度最多 <see cref="MaxInputLength"/></param>
    /// <param name="fieldName">錯誤訊息裡的欄位名稱，例如「Rider 的戰鬥」</param>
    /// <returns>解析後的算式</returns>
    public static DiceExpression Parse(string? input, string fieldName = "算式")
    {
        if (!TryParse(input, out var expression, out var error))
        {
            throw new JudgeValidationException($"{fieldName}：{error}");
        }

        return expression!;
    }

    /// <summary>
    /// 嘗試解析算式
    /// </summary>
    /// <param name="input">算式</param>
    /// <param name="expression">解析成功時的算式</param>
    /// <param name="error">解析失敗時的原因</param>
    /// <returns>是否解析成功</returns>
    public static bool TryParse(string? input, out DiceExpression? expression, out string? error)
    {
        expression = null;
        error = null;

        // 先看原始輸入的長度，太長的不整理：要處理的文字長度因此有上限
        if (input is { Length: > MaxInputLength })
        {
            error = $"算式最長 {MaxLength} 個字。";
            return false;
        }

        var normalized = Normalize(input);
        if (normalized.Length == 0)
        {
            error = "請輸入算式，例如 2D6+3。";
            return false;
        }

        if (normalized.Length > MaxLength)
        {
            error = $"算式最長 {MaxLength} 個字。";
            return false;
        }

        var multiplier = 1m;
        var body = normalized;
        var multiplierIndex = normalized.IndexOf('*');
        if (multiplierIndex >= 0)
        {
            body = normalized[..multiplierIndex];
            var multiplierText = normalized[(multiplierIndex + 1)..];
            var isPercent = multiplierText.EndsWith('%');
            if (isPercent)
            {
                multiplierText = multiplierText[..^1];
            }

            if (!decimal.TryParse(multiplierText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out multiplier))
            {
                error = "倍率要寫在最後，例如 ×2、×1.5 或 ×150%。";
                return false;
            }

            if (isPercent)
            {
                multiplier /= 100m;
            }

            if (multiplier <= 0 || multiplier > MaxMultiplier)
            {
                error = $"倍率要大於 0、最多 {MaxMultiplier} 倍。";
                return false;
            }
        }

        if (body.Length == 0 || !TermsRegex().IsMatch(body))
        {
            error = "看不懂這個算式。可以用骰子（2D6）、整數（+3）和加減號，最後可以接倍率（×2）。";
            return false;
        }

        var terms = new List<DiceTerm>();
        foreach (Match match in TermRegex().Matches(body))
        {
            var sign = match.Groups["sign"].Value == "-" ? -1 : 1;
            if (match.Groups["sides"].Success)
            {
                var count = match.Groups["count"].Success ? ParseBounded(match.Groups["count"].Value) : 1;
                var sides = ParseBounded(match.Groups["sides"].Value);
                if (count < 1 || count > MaxDiceCount)
                {
                    error = $"骰子的數量要在 1 到 {MaxDiceCount} 之間。";
                    return false;
                }

                if (sides < 2 || sides > MaxSides)
                {
                    error = $"骰子的面數要在 2 到 {MaxSides} 之間。";
                    return false;
                }

                terms.Add(new DiceTerm(sign, count, sides));
            }
            else
            {
                var value = ParseBounded(match.Groups["number"].Value);
                if (value > MaxConstant)
                {
                    error = $"數字最大 {MaxConstant}。";
                    return false;
                }

                terms.Add(new DiceTerm(sign, value, 0));
            }
        }

        if (terms.Count > MaxTerms)
        {
            error = $"算式最多 {MaxTerms} 個項目。";
            return false;
        }

        if (terms.Sum(t => t.Count * (t.IsDice ? 1 : 0)) > MaxDiceCount)
        {
            error = $"一個算式最多 {MaxDiceCount} 顆骰子。";
            return false;
        }

        expression = new DiceExpression(Format(terms, multiplier), terms, multiplier);
        return true;
    }

    /// <summary>
    /// 計算精確的機率分布
    /// </summary>
    /// <returns>機率分布</returns>
    public DiceDistribution GetDistribution()
    {
        // 先算加減項目的總和分布（連續整數），每顆骰子用前綴和做一次卷積。
        // 每次卷積的工作量和目前的長度成正比，總工作量約是骰數的平方乘以面數；
        // 緩衝區依最後的長度只配置一次，配置的記憶體和最後的長度成正比，不會隨骰數的平方成長
        var offset = 0;
        var finalLength = 1 + Terms.Where(t => t.IsDice).Sum(t => t.Count * (t.Sides - 1));
        var probabilities = new double[finalLength];
        var next = new double[finalLength];
        var prefix = new double[finalLength + 1];
        var length = 1;
        probabilities[0] = 1d;

        foreach (var term in Terms)
        {
            if (!term.IsDice)
            {
                offset += term.Sign * term.Count;
                continue;
            }

            // 加一顆骰子是 1..S，減一顆骰子是 -S..-1；均勻分布左右對稱，卷積相同，只差最小值
            for (var i = 0; i < term.Count; i++)
            {
                var nextLength = length + term.Sides - 1;
                ConvolveUniform(probabilities.AsSpan(0, length), term.Sides, prefix, next.AsSpan(0, nextLength));
                (probabilities, next) = (next, probabilities);
                length = nextLength;
                offset += term.Sign > 0 ? 1 : -term.Sides;
            }
        }

        if (Multiplier == 1m)
        {
            return DiceDistribution.FromContiguous(offset, probabilities);
        }

        // 倍率大於 0，套用後的數值仍然由小到大，相同的數值一定相鄰，依序合併就好
        var values = new List<int>(finalLength);
        var scaled = new List<double>(finalLength);
        for (var i = 0; i < probabilities.Length; i++)
        {
            var value = ApplyMultiplier(offset + i, Multiplier);
            if (values.Count > 0 && values[^1] == value)
            {
                scaled[^1] += probabilities[i];
            }
            else
            {
                values.Add(value);
                scaled.Add(probabilities[i]);
            }
        }

        return DiceDistribution.FromSorted([.. values], [.. scaled]);
    }

    /// <summary>
    /// 把倍率套用在數值上，無條件捨去
    /// </summary>
    /// <param name="value">原本的數值</param>
    /// <param name="multiplier">倍率</param>
    /// <returns>套用倍率後的整數</returns>
    public static int ApplyMultiplier(int value, decimal multiplier)
    {
        return multiplier == 1m ? value : (int)Math.Floor(value * multiplier);
    }

    /// <summary>
    /// 轉成網站留言的擲骰指令，例如 <c>190+10D10</c> 轉成 <c>190 + (Dice10D10)</c>。
    /// 有兩個以上的項目時骰子加括號，擲完會變成 <c>190 + (10D10: 55)</c>，看得出哪個數字是擲出來的；
    /// 有倍率時整串加括號再乘。次數或面數超過 99 的骰子無法用文字指令表示，會回傳 false。
    /// 對戰模擬的留言範本（wwwroot/js/tools/judge-engine.js 的 toCommentRoll）用同樣的格式。
    /// </summary>
    /// <param name="text">可以貼到留言的文字</param>
    /// <returns>每顆骰子都能用文字指令表示時為 true</returns>
    public bool TryToCommentText(out string text)
    {
        var builder = new StringBuilder();
        var supported = true;
        var single = Terms.Count == 1;
        for (var i = 0; i < Terms.Count; i++)
        {
            var term = Terms[i];
            if (i > 0 || term.Sign < 0)
            {
                builder.Append(term.Sign < 0 ? (i > 0 ? " - " : "-") : " + ");
            }

            if (!term.IsDice)
            {
                builder.Append(term.Count.ToString(CultureInfo.InvariantCulture));
            }
            else if (term.Count <= MaxCommentDiceValue && term.Sides <= MaxCommentDiceValue)
            {
                var command = string.Create(CultureInfo.InvariantCulture, $"Dice{term.Count:D2}D{term.Sides:D2}");
                builder.Append(single ? command : $"({command})");
            }
            else
            {
                supported = false;
                builder.Append(CultureInfo.InvariantCulture, $"{term.Count}D{term.Sides}");
            }
        }

        text = Multiplier == 1m
            ? builder.ToString()
            : string.Create(CultureInfo.InvariantCulture, $"({builder}) ×{Multiplier:0.##}");
        return supported;
    }

    /// <summary>
    /// 把全形符號換成半形、移除空白、統一大寫 D
    /// </summary>
    private static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length);
        foreach (var ch in input.Normalize(NormalizationForm.FormKC))
        {
            switch (ch)
            {
                case ' ' or '\t' or '　':
                    continue;
                case 'd':
                    builder.Append('D');
                    break;
                case '×' or 'x' or 'X':
                    builder.Append('*');
                    break;
                case '−' or '–' or '—':
                    builder.Append('-');
                    break;
                default:
                    builder.Append(ch);
                    break;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// 把數字字串轉成整數；太長時回傳 int.MaxValue，交給上限檢查
    /// </summary>
    private static int ParseBounded(string digits)
    {
        return digits.Length > 7 ? int.MaxValue : int.Parse(digits, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 和 1..sides 的均勻分布做卷積，用前綴和讓每一格只要 O(1)
    /// </summary>
    /// <param name="source">原本的機率</param>
    /// <param name="sides">骰子的面數</param>
    /// <param name="prefix">前綴和的緩衝區，長度至少是 <paramref name="source"/> 加 1</param>
    /// <param name="result">卷積的結果，長度是 <paramref name="source"/> 加 <paramref name="sides"/> 減 1</param>
    private static void ConvolveUniform(ReadOnlySpan<double> source, int sides, Span<double> prefix, Span<double> result)
    {
        prefix[0] = 0d;
        for (var i = 0; i < source.Length; i++)
        {
            prefix[i + 1] = prefix[i] + source[i];
        }

        for (var k = 0; k < result.Length; k++)
        {
            var from = Math.Max(0, k - sides + 1);
            var to = Math.Min(source.Length - 1, k);
            result[k] = (prefix[to + 1] - prefix[from]) / sides;
        }
    }

    /// <summary>
    /// 產生整理過的算式文字
    /// </summary>
    private static string Format(IReadOnlyList<DiceTerm> terms, decimal multiplier)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < terms.Count; i++)
        {
            var term = terms[i];
            if (term.Sign < 0)
            {
                builder.Append('-');
            }
            else if (i > 0)
            {
                builder.Append('+');
            }

            builder.Append(term.IsDice
                ? string.Create(CultureInfo.InvariantCulture, $"{term.Count}D{term.Sides}")
                : term.Count.ToString(CultureInfo.InvariantCulture));
        }

        if (multiplier != 1m)
        {
            builder.Append(CultureInfo.InvariantCulture, $"×{multiplier:0.##}");
        }

        return builder.ToString();
    }

    /// <summary>
    /// 整串算式的格式：一個以上的項目，每一項是骰子（<c>2D6</c>、<c>D6</c>）或整數，前面可以有正負號。
    /// 第一項之後的每一項一定以正負號或 D 開頭，所以一串數字只有一種切法，比對的時間和長度成正比。
    /// 數字只接受 0 到 9（<c>\d</c> 還包含其他文字的數字，<see cref="ParseBounded"/> 無法轉換）。
    /// 前端 wwwroot/js/tools/judge-engine.js 的 parseExpression 用同一個樣式，要一起修改。
    /// </summary>
    [GeneratedRegex(@"^[+-]?D?[0-9]+(?:(?:[+-]D?|D)[0-9]+)*$")]
    private static partial Regex TermsRegex();

    /// <summary>
    /// 單一項（骰子或常數）的格式
    /// </summary>
    [GeneratedRegex(@"(?<sign>[+-]?)(?:(?<count>\d+)?D(?<sides>\d+)|(?<number>\d+))")]
    private static partial Regex TermRegex();
}

/// <summary>
/// 算式的一個項目：骰子（<see cref="Sides"/> 大於 0）或常數
/// </summary>
/// <param name="Sign">正負號，1 或 -1</param>
/// <param name="Count">骰子的數量；常數時是常數的值</param>
/// <param name="Sides">骰子的面數；常數時為 0</param>
public readonly record struct DiceTerm(int Sign, int Count, int Sides)
{
    /// <summary>
    /// 是否為骰子
    /// </summary>
    public bool IsDice => Sides > 0;
}
