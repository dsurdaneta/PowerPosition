using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Domain.Tests;

public sealed class DstPeriodMappingTests
{
    private static readonly string[] ExpectedLocalTimes =
    [
        "23:00", "00:00", "01:00", "02:00", "03:00", "04:00",
        "05:00", "06:00", "07:00", "08:00", "09:00", "10:00",
        "11:00", "12:00", "13:00", "14:00", "15:00", "16:00",
        "17:00", "18:00", "19:00", "20:00", "21:00", "22:00"
    ];

    private readonly IPowerPositionAggregator _sut = new PowerPositionAggregator();

    [Theory]
    [InlineData(2025, 1, 15)]
    [InlineData(2025, 3, 30)]
    [InlineData(2025, 10, 26)]
    public void Aggregate_DstCalendarDates_UsesFixedPeriodLabels(int year, int month, int day)
    {
        var periods = Enumerable.Range(1, 24)
            .Select(period => new PowerPeriodSnapshot(period, 0))
            .ToArray();
        var trade = new PowerTradeSnapshot(new DateTime(year, month, day), periods);

        var result = _sut.Aggregate(new[] { trade });

        result.Select(position => position.LocalTime).ShouldBe(ExpectedLocalTimes);
        result.Select(position => position.Period).ShouldBe(Enumerable.Range(1, 24));
    }
}