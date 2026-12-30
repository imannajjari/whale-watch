namespace WhaleWatch.Models.SmartMoney;

/// <summary>
/// Per-source aggregate of the shadow_outcomes table, so the forward results of the shadow strategies
/// (engine, whale-counterfactual, whale-copy) can be compared side by side.
/// </summary>
public sealed record ShadowOutcomeSummary(
    string Source,
    int Total,
    int Resolved,
    int Wins,
    double? AvgNetR);
