namespace PowerPosition.Domain.Models;

public record PowerTradeSnapshot(
    DateTime TradeDate,
    IReadOnlyList<PowerPeriodSnapshot> Periods);