using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Domain.Tests;

public sealed class PowerPositionAggregatorTests
{
    private readonly IPowerPositionAggregator _sut = new PowerPositionAggregator();

    [Fact]
    public void Aggregate_ReadmeExample_ReturnsExpectedVolumes()
    {
        var tradeOne = CreateCompletePeriods(_ => 100);
        var tradeTwo = CreateCompletePeriods(period => period <= 11 ? 50 : -20);
        var trades = new[]
        {
            CreateTrade(tradeOne),
            CreateTrade(tradeTwo)
        };

        var result = _sut.Aggregate(trades);

        result.Take(11).Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(150d, 11));
        result.Skip(11).Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(80d, 13));
    }

    [Fact]
    public void Aggregate_ShuffledPeriods_SumsByPeriodNumber()
    {
        var periods = CreateCompletePeriods(period => period)
            .Reverse()
            .ToArray();

        var result = _sut.Aggregate(new[] { CreateTrade(periods) });

        result.Select(position => position.Volume)
            .ShouldBe(Enumerable.Range(1, 24).Select(period => (double)period));
    }

    [Fact]
    public void Aggregate_ValidTrade_Returns24OrderedPositions()
    {
        var result = _sut.Aggregate(new[] { CreateTrade(CreateCompletePeriods(_ => 2.5)) });

        result.Count.ShouldBe(24);
        result.Select(position => position.Period).ShouldBe(Enumerable.Range(1, 24));
        result[0].LocalTime.ShouldBe("23:00");
        result[^1].LocalTime.ShouldBe("22:00");
        result.Select(position => position.Volume).ShouldBe(Enumerable.Repeat(2.5, 24));
    }

    [Fact]
    public void Aggregate_TradeWithMissingPeriod_ThrowsDataException()
    {
        var periods = CreateCompletePeriods(period => 1)
            .Where(period => period.Period != 12)
            .ToArray();

        var exception = Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(new[] { CreateTrade(periods) }));

        exception.Message.ShouldContain("missing period 12");
    }

    [Fact]
    public void Aggregate_TradesWithComplementaryMissingPeriods_ThrowsDataException()
    {
        var firstTradePeriods = CreateCompletePeriods(_ => 1)
            .Where(period => period.Period != 1)
            .ToArray();
        var secondTradePeriods = CreateCompletePeriods(_ => 1)
            .Where(period => period.Period != 2)
            .ToArray();

        Should.Throw<PowerPositionDataException>(() => _sut.Aggregate(
        [
            CreateTrade(firstTradePeriods),
            CreateTrade(secondTradePeriods)
        ]));
    }

    [Fact]
    public void Aggregate_TradeWithDuplicatePeriod_ThrowsDataException()
    {
        var periods = CreateCompletePeriods(period => 1)
            .Append(new PowerPeriodSnapshot(1, 1))
            .ToArray();

        var exception = Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(new[] { CreateTrade(periods) }));

        exception.Message.ShouldContain("duplicate period 1");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void Aggregate_TradeWithUnsupportedPeriod_ThrowsDataException(int unsupportedPeriod)
    {
        var periods = CreateCompletePeriods(_ => 1)
            .Append(new PowerPeriodSnapshot(unsupportedPeriod, 1))
            .ToArray();

        Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(new[] { CreateTrade(periods) }));
    }

    [Fact]
    public void Aggregate_NullTrades_ThrowsDataException()
    {
        Should.Throw<PowerPositionDataException>(() => _sut.Aggregate(null!));
    }

    [Fact]
    public void Aggregate_EmptyTrades_ThrowsDataException()
    {
        Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(Array.Empty<PowerTradeSnapshot>()));
    }

    [Fact]
    public void Aggregate_NullTrade_ThrowsDataException()
    {
        Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(new PowerTradeSnapshot[] { null! }));
    }

    [Fact]
    public void Aggregate_NullPeriods_ThrowsDataException()
    {
        var trade = new PowerTradeSnapshot(new DateTime(2025, 1, 15), null!);

        Should.Throw<PowerPositionDataException>(() => _sut.Aggregate(new[] { trade }));
    }

    [Fact]
    public void Aggregate_NullPeriod_ThrowsDataException()
    {
        var periods = CreateCompletePeriods(_ => 1).ToArray();
        periods[0] = null!;

        Should.Throw<PowerPositionDataException>(
            () => _sut.Aggregate(new[] { CreateTrade(periods) }));
    }

    [Fact]
    public void Aggregate_NegativeAndFractionalVolumes_PreservesNetValues()
    {
        var negativeTrade = CreateTrade(CreateCompletePeriods(_ => -2.75));
        var positiveTrade = CreateTrade(CreateCompletePeriods(_ => 1.25));

        var result = _sut.Aggregate(new[] { negativeTrade, positiveTrade });

        result.Select(position => position.Volume).ShouldBe(Enumerable.Repeat(-1.5, 24));
    }

    private static PowerTradeSnapshot CreateTrade(IReadOnlyList<PowerPeriodSnapshot> periods) =>
        new(new DateTime(2025, 1, 15), periods);

    private static PowerPeriodSnapshot[] CreateCompletePeriods(Func<int, double> volume) =>
        Enumerable.Range(1, 24)
            .Select(period => new PowerPeriodSnapshot(period, volume(period)))
            .ToArray();
}