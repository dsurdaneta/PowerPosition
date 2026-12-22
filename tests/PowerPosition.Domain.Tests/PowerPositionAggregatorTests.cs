using Microsoft.Extensions.Logging;
using NSubstitute;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Domain.Tests;

public class PowerPositionAggregatorTests
{
    private readonly ILogger<PowerPositionAggregator> _logger =
        Substitute.For<ILogger<PowerPositionAggregator>>();
    private readonly IPowerPositionAggregator _sut;

    public PowerPositionAggregatorTests()
    {
        _sut = new PowerPositionAggregator(_logger);
    }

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
    public void Aggregate_TradeWithMissingPeriod_LeavesMissingPositionEmpty()
    {
        var periods = CreateCompletePeriods(period => 1)
            .Where(period => period.Period != 12)
            .ToArray();

        var result = _sut.Aggregate(new[] { CreateTrade(periods) });

        result[11].Volume.ShouldBe(0);
        result[10].Volume.ShouldBe(1);
        result[12].Volume.ShouldBe(1);
        ShouldContainErrorLog(_logger, "Trade at index 0 is missing period 12.");
    }

    [Fact]
    public void Aggregate_TradesWithComplementaryMissingPeriods_CombinesAvailablePositions()
    {
        var firstTradePeriods = CreateCompletePeriods(_ => 1)
            .Where(period => period.Period != 1)
            .ToArray();
        var secondTradePeriods = CreateCompletePeriods(_ => 1)
            .Where(period => period.Period != 2)
            .ToArray();

        var result = _sut.Aggregate(
        [
            CreateTrade(firstTradePeriods),
            CreateTrade(secondTradePeriods)
        ]);

        result[0].Volume.ShouldBe(1);
        result[1].Volume.ShouldBe(1);
        result.Skip(2).Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(2d, 22));
    }

    [Fact]
    public void Aggregate_TradeWithDuplicatePeriod_SkipsDuplicateAndKeepsOtherPositions()
    {
        var periods = CreateCompletePeriods(period => 1)
            .Append(new PowerPeriodSnapshot(1, 1))
            .ToArray();

        var result = _sut.Aggregate(new[] { CreateTrade(periods) });

        result[0].Volume.ShouldBe(1);
        result[1].Volume.ShouldBe(1);
        ShouldContainErrorLog(_logger, "Skipping duplicate period 1 in trade at index 0.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void Aggregate_TradeWithUnsupportedPeriod_SkipsUnsupportedPeriod(int unsupportedPeriod)
    {
        var periods = CreateCompletePeriods(_ => 1)
            .Append(new PowerPeriodSnapshot(unsupportedPeriod, 1))
            .ToArray();

        var result = _sut.Aggregate(new[] { CreateTrade(periods) });

        result.Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(1d, 24));
        ShouldContainErrorLog(
            _logger,
            $"Skipping unsupported period {unsupportedPeriod} in trade at index 0; expected 1 through 24.");
    }

    [Fact]
    public void Aggregate_NullTrades_ThrowsArgumentNullException()
    {
        var exception = Should.Throw<ArgumentNullException>(() => _sut.Aggregate(null!));

        exception.ParamName.ShouldBe("trades");
    }

    [Fact]
    public void Aggregate_EmptyTrades_ThrowsArgumentException()
    {
        var exception = Should.Throw<ArgumentException>(
            () => _sut.Aggregate(Array.Empty<PowerTradeSnapshot>()));

        exception.ParamName.ShouldBe("trades");
    }

    [Fact]
    public void Aggregate_NullTrade_SkipsNullTradeAndProcessesRemainingTrades()
    {
        var result = _sut.Aggregate(
        [
            null!,
            CreateTrade(CreateCompletePeriods(_ => 2))
        ]);

        result.Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(2d, 24));
        ShouldContainErrorLog(_logger, "Skipping null trade at index 0.");
    }

    [Fact]
    public void Aggregate_NullPeriods_SkipsTradeAndProcessesRemainingTrades()
    {
        var trade = new PowerTradeSnapshot(new DateTime(2025, 1, 15), null!);

        var result = _sut.Aggregate(
        [
            trade,
            CreateTrade(CreateCompletePeriods(_ => 2))
        ]);

        result.Select(position => position.Volume)
            .ShouldBe(Enumerable.Repeat(2d, 24));
        ShouldContainErrorLog(
            _logger,
            "Skipping trade at index 0 because its period collection is null.");
    }

    [Fact]
    public void Aggregate_NullPeriod_SkipsNullPeriodAndProcessesRemainingPeriods()
    {
        var periods = CreateCompletePeriods(_ => 1).ToArray();
        periods[0] = null!;

        var result = _sut.Aggregate(new[] { CreateTrade(periods) });

        result[0].Volume.ShouldBe(0);
        result[1].Volume.ShouldBe(1);
        ShouldContainErrorLog(_logger, "Skipping null period in trade at index 0.");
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

    private static void ShouldContainErrorLog(
        ILogger<PowerPositionAggregator> logger,
        string expectedMessage)
    {
        logger.ReceivedCalls()
            .Any(call =>
            {
                if (call.GetMethodInfo().Name != nameof(ILogger.Log))
                    return false;

                var arguments = call.GetArguments();
                return arguments[0] is LogLevel.Error &&
                       string.Equals(arguments[2]?.ToString(), expectedMessage, StringComparison.Ordinal);
            })
            .ShouldBeTrue();
    }
}