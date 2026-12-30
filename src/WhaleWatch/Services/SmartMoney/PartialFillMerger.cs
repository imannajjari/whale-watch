using System.Collections.Generic;
using System.Linq;
using WhaleWatch.Models.SmartMoney;

namespace WhaleWatch.Services.SmartMoney;

/// <summary>
/// Hyperliquid reports one order that sweeps several resting orders as several fills with the same hash and time.
/// They are one trade, and the event key identifies the order, so storing them separately would keep only the first.
/// </summary>
public static class PartialFillMerger
{
    public static IReadOnlyList<WalletFillEvent> Merge(IReadOnlyList<WalletFillEvent> fills) =>
        fills
            .GroupBy(f => (f.Coin, f.Direction, f.TimestampMs, f.Hash))
            .Select(g => Combine(g.ToList()))
            .ToList();

    private static WalletFillEvent Combine(IReadOnlyList<WalletFillEvent> parts)
    {
        decimal size = parts.Sum(p => p.Size);
        if (parts.Count == 1 || size <= 0m)
            return parts[0];

        return parts[0] with
        {
            Size = size,
            Price = parts.Sum(p => p.Size * p.Price) / size,
            ClosedPnlUsd = parts.Sum(p => p.ClosedPnlUsd)
        };
    }
}
