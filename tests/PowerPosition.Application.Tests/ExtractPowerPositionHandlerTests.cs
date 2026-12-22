using Microsoft.Extensions.Logging;
using NSubstitute;
using PowerPosition.Application.Handlers;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Shouldly;
using Xunit;

namespace PowerPosition.Application.Tests;

public sealed class ExtractPowerPositionHandlerTests
{
    [Fact]
    public async Task ExecuteAsync_ValidTrades_OrdersStepsAndReturnsLondonTimestampAndCorrelationId()
    {
        var calls = new List<string>();
        var tradeDate = new DateTime(2025, 1, 15, 0, 0, 0, DateTimeKind.Unspecified);
        var trades = new PowerTradeSnapshot[]
        {
            new(tradeDate, [new PowerPeriodSnapshot(1, 125)])
        };
        var positions = new[] { new HourlyPosition(1, "23:00", 125) };
        const string outputFolder = "./output";
        const string outputPath = "./output/PowerPosition_20250715_0030.csv";
        using var cancellationSource = new CancellationTokenSource();
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var logger = Substitute.For<ILogger<ExtractPowerPositionHandler>>();

        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, cancellationSource.Token)
            .Returns(_ =>
            {
                calls.Add("gateway");
                return Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(trades);
            });
        aggregator.Aggregate(trades).Returns(_ =>
        {
            calls.Add("aggregator");
            return positions;
        });
        writer.WriteAsync(Arg.Any<PowerPositionExtract>(), outputFolder, cancellationSource.Token)
            .Returns(call =>
            {
                calls.Add("writer");
                return Task.FromResult(outputPath);
            });

        var handler = CreateHandler(
            londonClock,
            gateway,
            aggregator,
            writer,
            new FixedTimeProvider(new DateTimeOffset(2025, 7, 14, 23, 30, 0, TimeSpan.Zero)),
            logger);

        var result = await handler.ExecuteAsync(outputFolder, cancellationSource.Token);

        calls.ShouldBe(["gateway", "aggregator", "writer"]);
        result.IsSuccess.ShouldBeTrue();
        result.Error.ShouldBeNull();
        var success = result.Value!;
        success.ExtractId.ShouldNotBe(Guid.Empty);
        success.OutputPath.ShouldBe(outputPath);
        await gateway.Received(1).GetTradesAsync(tradeDate, cancellationSource.Token);
        aggregator.Received(1).Aggregate(trades);
        await writer.Received(1).WriteAsync(
            Arg.Is<PowerPositionExtract>(extract =>
                extract.ExtractTime == new DateTimeOffset(2025, 7, 15, 0, 30, 0, TimeSpan.FromHours(1)) &&
                extract.Positions.SequenceEqual(positions)),
            outputFolder,
            cancellationSource.Token);
        logger.Received(1).BeginScope(
            Arg.Is<Dictionary<string, object?>>(scope =>
                scope.ContainsKey("ExtractId") && Equals(scope["ExtractId"], success.ExtractId)));
    }

    [Fact]
    public async Task ExecuteAsync_GatewayFails_ReturnsProviderFailureWithoutOutput()
    {
        var providerException = new InvalidOperationException("provider failure");
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(providerException));

        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        var result = await handler.ExecuteAsync("./output", CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        result.Value.ShouldBeNull();
        var failure = result.Error!;
        failure.FailureKind.ShouldBe(ExtractFailureKind.Provider);
        failure.Exception.ShouldBeSameAs(providerException);
        failure.ExtractId.ShouldNotBe(Guid.Empty);
        aggregator.DidNotReceive().Aggregate(Arg.Any<IReadOnlyCollection<PowerTradeSnapshot>>());
        await writer.DidNotReceive().WriteAsync(
            Arg.Any<PowerPositionExtract>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_GatewayReturnsInvalidData_ReturnsDataFailure()
    {
        var dataException = new InvalidDataException("null trade data");
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(dataException));

        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        var result = await handler.ExecuteAsync("./output", CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        var failure = result.Error!;
        failure.FailureKind.ShouldBe(ExtractFailureKind.Data);
        failure.Exception.ShouldBeSameAs(dataException);
        aggregator.DidNotReceive().Aggregate(Arg.Any<IReadOnlyCollection<PowerTradeSnapshot>>());
    }

    [Fact]
    public async Task ExecuteAsync_AggregationFails_ReturnsDataFailureWithoutWriting()
    {
        var trades = Array.Empty<PowerTradeSnapshot>();
        var dataException = new InvalidDataException("invalid trade data");
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(trades));
        aggregator.Aggregate(trades).Returns(_ => throw dataException);

        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        var result = await handler.ExecuteAsync("./output", CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        var failure = result.Error!;
        failure.FailureKind.ShouldBe(ExtractFailureKind.Data);
        failure.Exception.ShouldBeSameAs(dataException);
        await writer.DidNotReceive().WriteAsync(
            Arg.Any<PowerPositionExtract>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_WriterFails_ReturnsIoFailureWithoutOutputPath()
    {
        var trades = Array.Empty<PowerTradeSnapshot>();
        var positions = new[] { new HourlyPosition(1, "23:00", 0) };
        var ioException = new IOException("disk unavailable");
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(trades));
        aggregator.Aggregate(trades).Returns(positions);
        writer.WriteAsync(Arg.Any<PowerPositionExtract>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(ioException));

        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        var result = await handler.ExecuteAsync("./output", CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        var failure = result.Error!;
        failure.FailureKind.ShouldBe(ExtractFailureKind.Io);
        failure.Exception.ShouldBeSameAs(ioException);
        await writer.Received(1).WriteAsync(
            Arg.Any<PowerPositionExtract>(),
            "./output",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_WriterReturnsNoPath_ReturnsFailureInsteadOfSuccess()
    {
        var trades = Array.Empty<PowerTradeSnapshot>();
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(trades));
        aggregator.Aggregate(trades).Returns([]);
        writer.WriteAsync(Arg.Any<PowerPositionExtract>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<string>(" "));

        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        var result = await handler.ExecuteAsync("./output", CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        var failure = result.Error!;
        failure.FailureKind.ShouldBe(ExtractFailureKind.Io);
        failure.Exception.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task ExecuteAsync_CancellationAfterGateway_DoesNotAggregateOrWrite()
    {
        using var cancellationSource = new CancellationTokenSource();
        var trades = Array.Empty<PowerTradeSnapshot>();
        var gateway = Substitute.For<IPowerTradeGateway>();
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var writer = Substitute.For<ICsvPositionWriter>();
        var londonClock = Substitute.For<ILondonClock>();
        var tradeDate = new DateTime(2025, 1, 15);
        londonClock.GetLondonDate().Returns(tradeDate);
        gateway.GetTradesAsync(tradeDate, cancellationSource.Token)
            .Returns(_ =>
            {
                cancellationSource.Cancel();
                return Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(trades);
            });
        var handler = CreateHandler(londonClock, gateway, aggregator, writer);

        await Should.ThrowAsync<OperationCanceledException>(
            () => handler.ExecuteAsync("./output", cancellationSource.Token));

        aggregator.DidNotReceive().Aggregate(Arg.Any<IReadOnlyCollection<PowerTradeSnapshot>>());
        await writer.DidNotReceive().WriteAsync(
            Arg.Any<PowerPositionExtract>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    private static ExtractPowerPositionHandler CreateHandler(
        ILondonClock londonClock,
        IPowerTradeGateway gateway,
        IPowerPositionAggregator aggregator,
        ICsvPositionWriter writer,
        TimeProvider? timeProvider = null,
        ILogger<ExtractPowerPositionHandler>? logger = null) =>
        new(
            londonClock,
            gateway,
            aggregator,
            writer,
            timeProvider ?? new FixedTimeProvider(new DateTimeOffset(2025, 1, 15, 12, 0, 0, TimeSpan.Zero)),
            logger ?? Substitute.For<ILogger<ExtractPowerPositionHandler>>());

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}