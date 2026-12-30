namespace WhaleWatch.Models.SmartMoney;

public sealed record HourlyCandle(DateTimeOffset OpenTimeUtc, double High, double Low, double Close);
