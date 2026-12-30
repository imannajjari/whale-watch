using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WhaleWatch.Abstractions.SmartMoney;
using WhaleWatch.Models.SmartMoney;

namespace WhaleWatch.Services.SmartMoney;

/// <summary>
/// Shadow-records the "copy the whale fills, minus DCA-in-loss" candidate strategy. The decision is made with what
/// the poll knows: the entry is the market price at the poll, not the whale's own earlier fill price, and a position
/// the wallet has already closed is not copied. The plan is stop 2.5x and target 5.25x the 1h ATR. Nothing is ever
/// opened and no alert or live decision changes.
/// </summary>
public sealed class WhaleCopyShadowRecorder(
    ICandleSource candles,
    ISmartMoneyRepository repository,
    SmartMoneySettings settings)
{
    public const string SourceName = "whale-copy";
    public const string StrategyName = "WhaleCopyDcaExcluded";
    public const double StopAtrMultiple = 2.5;
    public const double TargetAtrMultiple = 5.25;

    private const string TimeframeName = "Hours1";
    private const int AtrLookbackHours = 100;
    private const decimal DcaAdverseRatio = 0.01m;
    private const int RecentRowsToCheck = 200;

    // Adds to a position within this window are the same trade; counting each would inflate the sample.
    private static readonly TimeSpan SameTradeWindow = TimeSpan.FromHours(4);

    public async Task<int> RecordCopyCandidatesAsync(
        IReadOnlyList<SmartMoneyPositionEvent> newlyInsertedEvents,
        IReadOnlyList<WalletPositionSnapshot> previousPositions,
        IReadOnlyList<WalletPositionSnapshot> currentPositions,
        DateTimeOffset decisionAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (!settings.ShadowModeEnabled || !settings.WhaleCopyShadowEnabled) return 0;

        var clusters = newlyInsertedEvents
            .Where(e => e.SourceKind == "userFills" && e.Action == "Open")
            .Where(e => e.Size * e.Price >= settings.WhaleCopyMinFillUsd)
            .GroupBy(e => (e.WalletAddress, e.Coin, e.Direction))
            .ToList();
        if (clusters.Count == 0) return 0;

        var priorLoss = previousPositions
            .Where(p => p.UnrealizedPnlUsd < 0m)
            .Select(p => (p.WalletAddress, p.Coin, p.Direction))
            .ToHashSet();

        var recorded = 0;
        foreach (var cluster in clusters)
        {
            if (priorLoss.Contains(cluster.Key)) continue;

            var fills = cluster.OrderBy(e => e.OpenedAtUtc).ToList();
            if (IsDcaInLoss(fills)) continue;

            var held = currentPositions.FirstOrDefault(p => (p.WalletAddress, p.Coin, p.Direction) == cluster.Key);
            if (held is null || held.Size <= 0m || held.PositionValueUsd <= 0m) continue;

            string symbol = fills[0].Symbol;
            if (await IsAlreadyRecordedAsync(symbol, cluster.Key.Direction, decisionAtUtc, cancellationToken)) continue;

            decimal unitScale = HyperliquidSmartMoneySymbolMapper.Map(held.Coin)?.UnitScaleFactor ?? 1m;
            double atr = await ReadAtrAsync(held.Coin, decisionAtUtc, cancellationToken) / (double)unitScale;
            if (atr <= 0) continue;

            double entry = (double)(held.PositionValueUsd / held.Size / unitScale);
            double side = cluster.Key.Direction.Equals("Long", StringComparison.OrdinalIgnoreCase) ? 1.0 : -1.0;
            await repository.RecordShadowOutcomeAsync(new ShadowOutcomeRecord(
                0,
                symbol,
                cluster.Key.Direction,
                "n/a",
                decisionAtUtc,
                null,
                Source: SourceName,
                EntryPrice: entry,
                StopLossPrice: entry - side * StopAtrMultiple * atr,
                TakeProfitPrice: entry + side * TargetAtrMultiple * atr,
                Atr: atr,
                Timeframe: TimeframeName,
                StrategyName: StrategyName), cancellationToken);
            recorded++;
        }

        return recorded;
    }

    private async Task<bool> IsAlreadyRecordedAsync(
        string symbol, string direction, DateTimeOffset decisionAtUtc, CancellationToken cancellationToken)
    {
        var recent = await repository.GetShadowOutcomesAsync(symbol, RecentRowsToCheck, cancellationToken);
        return recent.Any(r => r.Source == SourceName
            && r.EngineDirection == direction
            && decisionAtUtc - r.DecisionAtUtc < SameTradeWindow);
    }

    // All these fills are already known at the poll, so comparing the last with the first is not look-ahead here.
    private static bool IsDcaInLoss(IReadOnlyList<SmartMoneyPositionEvent> fills)
    {
        decimal first = fills[0].Price;
        decimal last = fills[^1].Price;
        if (fills.Count < 2 || first <= 0m) return false;

        decimal adverse = fills[0].Direction.Equals("Long", StringComparison.OrdinalIgnoreCase)
            ? (first - last) / first
            : (last - first) / first;
        return adverse > DcaAdverseRatio;
    }

    private async Task<double> ReadAtrAsync(string coin, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        var bars = await candles.GetHourlyCandlesAsync(coin, nowUtc.AddHours(-AtrLookbackHours), nowUtc, cancellationToken);
        var closed = bars.Where(b => b.OpenTimeUtc.AddHours(1) <= nowUtc).ToList();
        return WilderAtr.Calculate(closed);
    }
}
