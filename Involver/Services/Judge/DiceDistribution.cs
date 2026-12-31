#nullable enable

namespace Involver.Services.Judge;

/// <summary>
/// 骰子算式的精確機率分布：每個可能的數值與它的機率，數值由小到大排列
/// </summary>
public sealed class DiceDistribution
{
    private readonly int[] _values;
    private readonly double[] _probabilities;
    private readonly double[] _cumulative;

    /// <summary>
    /// 建立分布（數值由小到大、機率加總為 1）
    /// </summary>
    private DiceDistribution(int[] values, double[] probabilities)
    {
        _values = values;
        _probabilities = probabilities;
        _cumulative = new double[probabilities.Length];

        var sum = 0d;
        for (var i = 0; i < probabilities.Length; i++)
        {
            sum += probabilities[i];
            _cumulative[i] = sum;
        }

        // 浮點誤差可能讓總和略小於 1，抽樣時最後一格要能被抽到
        _cumulative[^1] = 1d;
    }

    /// <summary>
    /// 可能的數值，由小到大
    /// </summary>
    public IReadOnlyList<int> Values => _values;

    /// <summary>
    /// 每個數值的機率，和 <see cref="Values"/> 對應
    /// </summary>
    public IReadOnlyList<double> Probabilities => _probabilities;

    /// <summary>
    /// 最小值
    /// </summary>
    public int Min => _values[0];

    /// <summary>
    /// 最大值
    /// </summary>
    public int Max => _values[^1];

    /// <summary>
    /// 平均值
    /// </summary>
    public double Mean
    {
        get
        {
            var mean = 0d;
            for (var i = 0; i < _values.Length; i++)
            {
                mean += _values[i] * _probabilities[i];
            }

            return mean;
        }
    }

    /// <summary>
    /// 標準差
    /// </summary>
    public double StandardDeviation
    {
        get
        {
            var mean = Mean;
            var variance = 0d;
            for (var i = 0; i < _values.Length; i++)
            {
                var diff = _values[i] - mean;
                variance += diff * diff * _probabilities[i];
            }

            return Math.Sqrt(variance);
        }
    }

    /// <summary>
    /// 由連續整數的分布建立
    /// </summary>
    /// <param name="min">第一格的數值</param>
    /// <param name="probabilities">從 min 開始每個整數的機率</param>
    /// <returns>機率分布</returns>
    public static DiceDistribution FromContiguous(int min, double[] probabilities)
    {
        var values = new int[probabilities.Length];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = min + i;
        }

        return new DiceDistribution(values, probabilities);
    }

    /// <summary>
    /// 由已經排序的數值與機率建立，用在套用倍率之後數值不連續的情況
    /// </summary>
    /// <param name="values">數值，由小到大、不重複</param>
    /// <param name="probabilities">每個數值的機率，和 <paramref name="values"/> 對應</param>
    /// <returns>機率分布</returns>
    public static DiceDistribution FromSorted(int[] values, double[] probabilities)
    {
        return new DiceDistribution(values, probabilities);
    }

    /// <summary>
    /// 擲出的數值大於等於 target 的機率
    /// </summary>
    /// <param name="target">門檻</param>
    /// <returns>機率</returns>
    public double ProbabilityAtLeast(int target)
    {
        return 1d - ProbabilityAtMost(target - 1);
    }

    /// <summary>
    /// 擲出的數值小於等於 target 的機率
    /// </summary>
    /// <param name="target">門檻</param>
    /// <returns>機率</returns>
    public double ProbabilityAtMost(int target)
    {
        var index = UpperIndex(target);
        return index < 0 ? 0d : Math.Min(1d, _cumulative[index]);
    }

    /// <summary>
    /// 用 0 到 1 之間的亂數抽一個數值（逆累積分布），每次只要一次二分搜尋
    /// </summary>
    /// <param name="random">亂數來源</param>
    /// <returns>擲出的數值</returns>
    public int Sample(Random random)
    {
        var u = random.NextDouble();
        var index = Array.BinarySearch(_cumulative, u);
        if (index < 0)
        {
            index = ~index;
        }
        else
        {
            // 剛好等於累積值時屬於下一格（區間是左閉右開）
            index = Math.Min(index + 1, _cumulative.Length - 1);
        }

        return _values[Math.Min(index, _values.Length - 1)];
    }

    /// <summary>
    /// 小於等於 target 的最後一個數值的索引；沒有時回傳 -1
    /// </summary>
    private int UpperIndex(int target)
    {
        var index = Array.BinarySearch(_values, target);
        return index >= 0 ? index : ~index - 1;
    }
}
