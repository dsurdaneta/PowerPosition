using PowerPosition.Domain.Models;

namespace PowerPosition.Domain.Aggregation;

public sealed class PowerPositionAggregator : IPowerPositionAggregator
{
    private static readonly string[] LocalTimeLabels =
    [
        "23:00", "00:00", "01:00", "02:00", "03:00", "04:00",
        "05:00", "06:00", "07:00", "08:00", "09:00", "10:00",
        "11:00", "12:00", "13:00", "14:00", "15:00", "16:00",
        "17:00", "18:00", "19:00", "20:00", "21:00", "22:00"
    ];

    public IReadOnlyList<HourlyPosition> Aggregate(
        IReadOnlyCollection<PowerTradeSnapshot> trades)
    {
        if (trades is null)
        {
            throw new PowerPositionDataException("Trade data cannot be null.");
        }

        if (trades.Count == 0)
        {
            throw new PowerPositionDataException("At least one trade is required.");
        }

        var volumesByPeriod = new double[LocalTimeLabels.Length];
        var tradeIndex = 0;

        foreach (var trade in trades)
        {
            if (trade is null)
            {
                throw new PowerPositionDataException($"Trade at index {tradeIndex} cannot be null.");
            }

            if (trade.Periods is null)
            {
                throw new PowerPositionDataException($"Trade at index {tradeIndex} has no period data.");
            }

            var periodsSeen = new bool[LocalTimeLabels.Length];

            foreach (var period in trade.Periods)
            {
                if (period is null)
                {
                    throw new PowerPositionDataException($"Trade at index {tradeIndex} contains a null period.");
                }

                if (period.Period < 1 || period.Period > LocalTimeLabels.Length)
                {
                    throw new PowerPositionDataException(
                        $"Trade at index {tradeIndex} contains unsupported period {period.Period}; expected 1 through {LocalTimeLabels.Length}.");
                }

                var periodIndex = period.Period - 1;
                if (periodsSeen[periodIndex])
                {
                    throw new PowerPositionDataException(
                        $"Trade at index {tradeIndex} contains duplicate period {period.Period}.");
                }

                periodsSeen[periodIndex] = true;
                volumesByPeriod[periodIndex] += period.Volume;
            }

            var missingPeriod = Array.FindIndex(periodsSeen, seen => !seen);
            if (missingPeriod >= 0)
            {
                throw new PowerPositionDataException(
                    $"Trade at index {tradeIndex} is missing period {missingPeriod + 1}.");
            }

            tradeIndex++;
        }

        var positions = new HourlyPosition[LocalTimeLabels.Length];
        for (var periodIndex = 0; periodIndex < positions.Length; periodIndex++)
        {
            positions[periodIndex] = new HourlyPosition(
                periodIndex + 1,
                LocalTimeLabels[periodIndex],
                volumesByPeriod[periodIndex]);
        }

        return Array.AsReadOnly(positions);
    }
}