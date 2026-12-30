using WhaleWatch.Models.SmartMoney;

namespace WhaleWatch.Abstractions.SmartMoney;

public interface ICandleSource
{
    /// <summary>1h bars in time order; the last one may still be forming.</summary>
    Task<IReadOnlyList<HourlyCandle>> GetHourlyCandlesAsync(
        string coin, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default);
}
