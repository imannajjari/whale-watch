using System;

namespace WhaleWatch.Models.SmartMoney;

/// <summary>
/// Domain model for an offline shadow evaluation record.
/// </summary>
public record ShadowOutcomeRecord(
    long Id,
    string Symbol,
    string EngineDirection,
    string SmartMoneyStance,
    DateTimeOffset DecisionAtUtc,
    decimal? OutcomeNetR,
    string? ScoreWeightedStance = null,
    string Source = "engine",
    double? EntryPrice = null,
    double? StopLossPrice = null,
    double? TakeProfitPrice = null,
    double? Atr = null,
    string? Timeframe = null,
    string? StrategyName = null);
