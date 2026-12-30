using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WhaleWatch.Abstractions.SmartMoney;
using WhaleWatch.Models.SmartMoney;
using WhaleWatch.Services.SmartMoney;
using Xunit;

namespace WhaleWatch.Tests.SmartMoney;

public sealed class WhaleCopyShadowRecorderTests : IDisposable
{
    private const double Atr = 10.0;
    private static readonly DateTimeOffset PollTime = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"whale_copy_test_{Guid.NewGuid():N}.db");
    private readonly SqliteSmartMoneyRepository _repository;

    public WhaleCopyShadowRecorderTests() => _repository = new SqliteSmartMoneyRepository($"Data Source={_dbPath}");

    [Fact]
    public async Task FreshOpen_IsRecordedAtTheMarketPriceOfThePoll()
    {
        // The whale paid 3000 five minutes ago; at the poll the market is at 3020.
        Assert.Equal(1, await RecordAsync([Fill()], Held(marketPrice: 3020m)));

        var row = Assert.Single(await _repository.GetShadowOutcomesAsync());
        Assert.Equal("whale-copy", row.Source);
        Assert.Equal("WhaleCopyDcaExcluded", row.StrategyName);
        Assert.Equal("ETHUSDT", row.Symbol);
        Assert.Equal("Long", row.EngineDirection);
        Assert.Equal(PollTime, row.DecisionAtUtc);
        Assert.Equal(3020.0, row.EntryPrice!.Value, 6);
        Assert.Equal(2995.0, row.StopLossPrice!.Value, 6);
        Assert.Equal(3072.5, row.TakeProfitPrice!.Value, 6);
        Assert.Equal(Atr, row.Atr!.Value, 6);
        Assert.Equal("Hours1", row.Timeframe);
        Assert.Null(row.OutcomeNetR);
    }

    [Fact]
    public async Task Short_PutsTheStopAboveAndTheTargetBelow()
    {
        await RecordAsync([Fill("Short")], Held("Short"));

        var row = Assert.Single(await _repository.GetShadowOutcomesAsync());
        Assert.Equal(3025.0, row.StopLossPrice!.Value, 6);
        Assert.Equal(2947.5, row.TakeProfitPrice!.Value, 6);
    }

    [Fact]
    public async Task ThousandUnitCoin_ScalesTheEntryAndTheAtrToOneUnit()
    {
        var fill = new SmartMoneyPositionEvent("k1", "0xw1", "PEPEUSDT", "kPEPE", "Long", "Open", 1_000_000m, 3m, 0m, PollTime.AddMinutes(-5), "userFills");
        await RecordAsync([fill], [new WalletPositionSnapshot("0xw1", "kPEPE", "Long", 1000m, 3000m, 3_000_000m, 0m, 1m)]);

        var row = Assert.Single(await _repository.GetShadowOutcomesAsync());
        Assert.Equal(3.0, row.EntryPrice!.Value, 9);
        Assert.Equal(0.01, row.Atr!.Value, 9);
    }

    [Fact]
    public async Task PositionAlreadyClosedAtThePoll_IsNotRecorded() =>
        Assert.Equal(0, await RecordAsync([Fill()], []));

    [Fact]
    public async Task AddingIntoALosingPosition_IsNotRecorded() =>
        Assert.Equal(0, await RecordAsync([Fill()], Held(), [new WalletPositionSnapshot("0xw1", "ETH", "Long", 5m, 3000m, 14900m, -100m, 1m)]));

    [Theory]
    [InlineData("Long", 2960)]
    [InlineData("Short", 3040)]
    public async Task FillsMovingMoreThanOnePercentAgainstTheWhale_AreNotRecorded(string direction, int lastPrice) =>
        Assert.Equal(0, await RecordAsync([Fill(direction, minutesAgo: 9), Fill(direction, lastPrice, minutesAgo: 4)], Held(direction)));

    [Fact]
    public async Task SmallFillsClosesAndSnapshotEvents_AreIgnored() =>
        Assert.Equal(0, await RecordAsync([Fill(size: 5m), Fill(action: "Close"), Fill(kind: "clearinghouseState")], Held()));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 2)]
    public async Task AddingToTheSamePosition_CountsOnceInsideTheFourHourWindow(int hoursLater, int expectedRows)
    {
        await RecordAsync([Fill()], Held());
        await RecordAsync([Fill()], Held(), at: PollTime.AddHours(hoursLater));

        Assert.Equal(expectedRows, (await _repository.GetShadowOutcomesAsync()).Count);
    }

    [Fact]
    public async Task TooFewCandles_IsNotRecorded() =>
        Assert.Equal(0, await RecordAsync([Fill()], Held(), bars: 10));

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task DisabledSettings_RecordNothing(bool shadowMode, bool copyEnabled) =>
        Assert.Equal(0, await RecordAsync([Fill()], Held(), settings: new SmartMoneySettings { ShadowModeEnabled = shadowMode, WhaleCopyShadowEnabled = copyEnabled }));

    [Fact]
    public async Task Tracker_RecordsTheShadowRowDuringAPoll()
    {
        var source = new OneWalletSource();
        var settings = new SmartMoneySettings { Enabled = true, MinClosedTrades = 0 };
        var tracker = new SmartMoneyTracker(source, _repository, new WalletQualityFilter(), settings,
            whaleCopyRecorder: new WhaleCopyShadowRecorder(new FlatCandles(60), _repository, settings));

        var result = await tracker.PollOnceAsync();

        Assert.Empty(result.Warnings);
        Assert.Equal(3000.0, Assert.Single(await _repository.GetShadowOutcomesAsync()).EntryPrice!.Value, 6);
    }

    private Task<int> RecordAsync(
        SmartMoneyPositionEvent[] fills,
        WalletPositionSnapshot[] current,
        WalletPositionSnapshot[]? previous = null,
        DateTimeOffset? at = null,
        int bars = 60,
        SmartMoneySettings? settings = null) =>
        new WhaleCopyShadowRecorder(new FlatCandles(bars), _repository, settings ?? new SmartMoneySettings())
            .RecordCopyCandidatesAsync(fills, previous ?? [], current, at ?? PollTime);

    private static WalletPositionSnapshot[] Held(string direction = "Long", decimal marketPrice = 3000m) =>
        [new WalletPositionSnapshot("0xw1", "ETH", direction, 10m, 3000m, 10m * marketPrice, 0m, 1m)];

    private static SmartMoneyPositionEvent Fill(
        string direction = "Long", int price = 3000, decimal size = 11m, int minutesAgo = 5, string action = "Open", string kind = "userFills") =>
        new($"{direction}:{price}:{minutesAgo}", "0xw1", "ETHUSDT", "ETH", direction, action, size, price, 0m, PollTime.AddMinutes(-minutesAgo), kind);

    public void Dispose()
    {
        _repository.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    // Every closed bar has a true range of 10; the forming one is wild and must not count.
    private sealed class FlatCandles(int bars) : ICandleSource
    {
        public Task<IReadOnlyList<HourlyCandle>> GetHourlyCandlesAsync(
            string coin, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default)
        {
            var list = Enumerable.Range(1, bars)
                .Select(i => new HourlyCandle(toUtc.AddHours(i - bars - 1), 3005, 2995, 3000))
                .Append(new HourlyCandle(toUtc.AddMinutes(-1), 9000, 1, 3000))
                .ToList();
            return Task.FromResult<IReadOnlyList<HourlyCandle>>(list);
        }
    }

    private sealed class OneWalletSource : ISmartMoneySource
    {
        public Task<IReadOnlyList<TrackedWallet>> GetLeaderboardAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TrackedWallet>>([new TrackedWallet("0xw1", 100000m, 10000m, 0.2m, 50000m, 500000m, DateTimeOffset.UtcNow)]);

        public Task<IReadOnlyList<WalletPositionSnapshot>> GetOpenPositionsAsync(string walletAddress, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WalletPositionSnapshot>>(Held());

        // Two parts of one order, each below the 30,000 USD floor on its own.
        public Task<IReadOnlyList<WalletFillEvent>> GetRecentFillsAsync(string walletAddress, CancellationToken cancellationToken = default)
        {
            long at = DateTimeOffset.UtcNow.AddMinutes(-3).ToUnixTimeMilliseconds();
            return Task.FromResult<IReadOnlyList<WalletFillEvent>>(
            [
                new WalletFillEvent("0xw1", "ETH", "Open Long", 6m, 3000m, at, 0m, 0m, "h1"),
                new WalletFillEvent("0xw1", "ETH", "Open Long", 6m, 3000m, at, 6m, 0m, "h1")
            ]);
        }

        public Task<IReadOnlyList<WalletProtectiveOrder>> GetOpenProtectiveOrdersAsync(string walletAddress, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WalletProtectiveOrder>>([]);
    }
}
