using PowerPosition.Domain.Models;

namespace PowerPosition.Domain.Aggregation;

public class PowerPositionAggregator : IPowerPositionAggregator
{
    public IReadOnlyList<HourlyPosition> Aggregate(
        IReadOnlyCollection<PowerTradeSnapshot> trades)
    {
        ArgumentNullException.ThrowIfNull(trades);

        if (trades.Count == 0)
            throw new ArgumentOutOfRangeException(nameof(trades), "At least one trade is required.");

        var localTimeLabels = PowerPositionTimeLabels.LocalTimeLabels;
        var volumesByPeriod = new double[localTimeLabels.Count];
        var tradeIndex = 0;

        foreach (var trade in trades)
        {
            ArgumentNullException.ThrowIfNull(trade);

            ArgumentNullException.ThrowIfNull(trade.Periods);

            var periodsSeen = new bool[localTimeLabels.Count];

            foreach (var period in trade.Periods)
            {
                ArgumentNullException.ThrowIfNull(period);

                if (period.Period < 1 || period.Period > localTimeLabels.Count)
                    throw new ArgumentOutOfRangeException(
                        nameof(period.Period),
                        period.Period,
                        $"Trade at index {tradeIndex} contains an unsupported period; expected 1 through {localTimeLabels.Count}.");

                var periodIndex = period.Period - 1;
                if (periodsSeen[periodIndex])
                    throw new ArgumentException(
                        $"Trade at index {tradeIndex} contains duplicate period {period.Period}.",
                        nameof(trades));

                periodsSeen[periodIndex] = true;
                volumesByPeriod[periodIndex] += period.Volume;
            }

            var missingPeriod = Array.FindIndex(periodsSeen, seen => !seen);
            if (missingPeriod >= 0)
                throw new ArgumentException(
                    $"Trade at index {tradeIndex} is missing period {missingPeriod + 1}.",
                    nameof(trades));

            tradeIndex++;
        }

        var positions = new HourlyPosition[localTimeLabels.Count];
        for (var periodIndex = 0; periodIndex < positions.Length; periodIndex++)
        {
            positions[periodIndex] = new HourlyPosition(
                periodIndex + 1,
                localTimeLabels[periodIndex],
                volumesByPeriod[periodIndex]);
        }

        return Array.AsReadOnly(positions);
    }
}