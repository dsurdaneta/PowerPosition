using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PowerPosition.Domain.Models;

namespace PowerPosition.Domain.Aggregation;

public class PowerPositionAggregator(ILogger<PowerPositionAggregator> logger) : IPowerPositionAggregator
{
    private const int FirstPeriodNumber = 1;

    public IReadOnlyList<HourlyPosition> Aggregate(
        IReadOnlyCollection<PowerTradeSnapshot> trades)
    {
        ArgumentNullException.ThrowIfNull(trades);

        if (trades.Count == 0)
            throw new ArgumentOutOfRangeException(nameof(trades), "At least one trade is required.");

        var localTimeLabels = PowerPositionTimeLabels.LocalTimeLabels;
        var volumesByPeriod = new double[localTimeLabels.Count];
        var periodsSeenByTrade = new bool[trades.Count][];

        var tradePeriods = trades.SelectMany((trade, tradeIndex) =>
        {
            if (trade is null)
            {
                logger.LogError("Skipping null trade at index {TradeIndex}.", tradeIndex);
                return Enumerable.Empty<(int TradeIndex, PowerPeriodSnapshot? Period)>();
            }

            if (trade.Periods is null)
            {
                logger.LogError(
                    "Skipping trade at index {TradeIndex} because its period collection is null.",
                    tradeIndex);
                return Enumerable.Empty<(int TradeIndex, PowerPeriodSnapshot? Period)>();
            }

            periodsSeenByTrade[tradeIndex] = new bool[localTimeLabels.Count];

            return trade.Periods.Select(period =>
                (TradeIndex: tradeIndex, Period: (PowerPeriodSnapshot?)period));
        });

        foreach (var (tradeIndex, period) in tradePeriods)
        {
            if (period is null)
            {
                logger.LogError("Skipping null period in trade at index {TradeIndex}.", tradeIndex);
                continue;
            }

            if (period.Period < FirstPeriodNumber ||
                period.Period > localTimeLabels.Count)
            {
                logger.LogError(
                    "Skipping unsupported period {Period} in trade at index {TradeIndex}; expected 1 through {PeriodCount}.",
                    period.Period,
                    tradeIndex,
                    localTimeLabels.Count);
                continue;
            }

            var periodIndex = period.Period - FirstPeriodNumber;
            if (periodsSeenByTrade[tradeIndex][periodIndex])
            {
                logger.LogError(
                    "Skipping duplicate period {Period} in trade at index {TradeIndex}.",
                    period.Period,
                    tradeIndex);
                continue;
            }

            periodsSeenByTrade[tradeIndex][periodIndex] = true;
            volumesByPeriod[periodIndex] += period.Volume;
        }

        var missingPeriods = periodsSeenByTrade.SelectMany((periodsSeen, tradeIndex) =>
            periodsSeen is null
                ? Enumerable.Empty<(int TradeIndex, int Period)>()
                : Enumerable.Range(0, periodsSeen.Length)
                    .Where(periodIndex => !periodsSeen[periodIndex])
                    .Select(periodIndex =>
                        (TradeIndex: tradeIndex, Period: periodIndex + FirstPeriodNumber)));

        foreach (var missingPeriod in missingPeriods)
        {
            logger.LogError(
                "Trade at index {TradeIndex} is missing period {Period}.",
                missingPeriod.TradeIndex,
                missingPeriod.Period);
        }

        var positions = new HourlyPosition[localTimeLabels.Count];
        for (var periodIndex = 0; periodIndex < positions.Length; periodIndex++)
        {
            positions[periodIndex] = new HourlyPosition(
                periodIndex + FirstPeriodNumber,
                localTimeLabels[periodIndex],
                volumesByPeriod[periodIndex]);
        }

        return Array.AsReadOnly(positions);
    }
}