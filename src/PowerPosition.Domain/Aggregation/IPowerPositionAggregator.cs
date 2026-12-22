using PowerPosition.Domain.Models;

namespace PowerPosition.Domain.Aggregation;

public interface IPowerPositionAggregator
{
    IReadOnlyList<HourlyPosition> Aggregate(
        IReadOnlyCollection<PowerTradeSnapshot> trades);
}