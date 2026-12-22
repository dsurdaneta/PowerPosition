using Microsoft.Extensions.Logging;
using NSubstitute;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Domain.Tests;

public class DstPeriodMappingTests
{
    private readonly IPowerPositionAggregator _sut = new PowerPositionAggregator(
        Substitute.For<ILogger<PowerPositionAggregator>>());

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

        var result = _sut.Aggregate([trade]);

        result.Select(position => position.LocalTime).ShouldBe(PowerPositionTimeLabels.LocalTimeLabels);
        result.Select(position => position.Period).ShouldBe(Enumerable.Range(1, 24));
    }
}