namespace PowerPosition.Domain.Models;

public sealed record PowerTradeSnapshot(
    DateTime TradeDate,
    IReadOnlyList<PowerPeriodSnapshot> Periods);