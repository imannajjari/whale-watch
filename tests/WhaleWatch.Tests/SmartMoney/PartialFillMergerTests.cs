using System.Linq;
using WhaleWatch.Models.SmartMoney;
using WhaleWatch.Services.SmartMoney;
using Xunit;

namespace WhaleWatch.Tests.SmartMoney;

public sealed class PartialFillMergerTests
{
    [Fact]
    public void Merge_OneOrderFilledInParts_BecomesOneFillWithTheFullSizeAndAveragePrice()
    {
        var merged = PartialFillMerger.Merge([Fill(1m, 3000m), Fill(3m, 3004m), Fill(4m, 3010m)]);

        var fill = Assert.Single(merged);
        Assert.Equal(8m, fill.Size);
        Assert.Equal(3006.5m, fill.Price);
    }

    [Fact]
    public void Merge_ClosingParts_SumsTheRealisedPnl()
    {
        var fill = Assert.Single(PartialFillMerger.Merge(
            [Fill(1m, 3000m, "Close Long", pnl: 10m), Fill(1m, 3000m, "Close Long", pnl: -4m)]));

        Assert.Equal(6m, fill.ClosedPnlUsd);
    }

    [Fact]
    public void Merge_DifferentOrderTimeCoinOrDirection_StaysSeparate()
    {
        WalletFillEvent[] fills =
        [
            Fill(1m, 3000m), Fill(1m, 3000m, hash: "h2"), Fill(1m, 3000m, time: 2000),
            Fill(1m, 3000m, "Close Long"), Fill(1m, 3000m, coin: "BTC")
        ];

        Assert.Equal(fills, PartialFillMerger.Merge(fills));
    }

    [Fact]
    public void Merge_ZeroSizeParts_DoesNotDivideByZero()
    {
        Assert.Equal(0m, Assert.Single(PartialFillMerger.Merge([Fill(0m, 3000m), Fill(0m, 3000m)])).Size);
    }

    private static WalletFillEvent Fill(
        decimal size, decimal price, string direction = "Open Long", string hash = "h1", long time = 1000, string coin = "ETH", decimal pnl = 0m) =>
        new("0xw1", coin, direction, size, price, time, 0m, pnl, hash);
}
