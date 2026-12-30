using WhaleWatch.Models.SmartMoney;

namespace WhaleWatch.Services.SmartMoney;

/// <summary>Average True Range with Wilder's smoothing, the same definition CryptoQuantStudio uses.</summary>
public static class WilderAtr
{
    public const int Period = 14;
    private const int MinimumCandles = 20;

    /// <summary>ATR of the last bar, or 0 when there are too few bars.</summary>
    public static double Calculate(IReadOnlyList<HourlyCandle> candles)
    {
        if (candles.Count < MinimumCandles)
            return 0.0;

        double atr = Enumerable.Range(1, Period).Average(i => TrueRange(candles[i], candles[i - 1]));
        for (int i = Period + 1; i < candles.Count; i++)
            atr = (atr * (Period - 1) + TrueRange(candles[i], candles[i - 1])) / Period;

        return atr;
    }

    private static double TrueRange(HourlyCandle current, HourlyCandle previous) =>
        Math.Max(current.High - current.Low,
            Math.Max(Math.Abs(current.High - previous.Close), Math.Abs(current.Low - previous.Close)));
}
