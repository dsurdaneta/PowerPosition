using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.Observability;
using PowerPosition.Infrastructure.PowerService;
using Xunit;

namespace PowerPosition.Infrastructure.Tests;

[Collection("PowerPositionObservability")]
public class CachedPowerTradeGatewayTests
{
    private static readonly IReadOnlyCollection<PowerTradeSnapshot> NoTrades =
        Array.Empty<PowerTradeSnapshot>();

    [Fact]
    public async Task GetTradesAsync_HistoricalDateHitUsesDateKeyAndSkipsInnerGateway()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        var firstResult = await gateway.GetTradesAsync(tradeDate, CancellationToken.None);
        var secondResult = await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Same(NoTrades, firstResult);
        Assert.Same(firstResult, secondResult);
        Assert.Equal("power-trades:2025-01-14", Assert.Single(memoryCache.StoredEntries).Key);
        _ = innerGateway.Received(1).GetTradesAsync(tradeDate, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetTradesAsync_HistoricalLookupRecordsCacheActivitiesAndMeasurements()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(NoTrades));
        var logger = Substitute.For<ILogger<CachedPowerTradeGateway>>();
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider, logger);
        var activities = new List<Activity>();
        var measurements = new List<(string Name, long Value)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        var tradeDate = new DateTime(2025, 1, 14);

        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, activities.Count(activity =>
            activity.OperationName == InfrastructureTelemetryConstants.CacheLookupActivityName));
        Assert.Equal(InfrastructureTelemetryConstants.CacheMissValue,
            activities[0].GetTagItem(InfrastructureTelemetryConstants.CacheResultTag));
        Assert.Equal(InfrastructureTelemetryConstants.CacheHitValue,
            activities[1].GetTagItem(InfrastructureTelemetryConstants.CacheResultTag));
        Assert.Contains(measurements, measurement =>
            measurement.Name == "power_position.cache.misses" && measurement.Value == 1);
        Assert.Contains(measurements, measurement =>
            measurement.Name == "power_position.cache.hits" && measurement.Value == 1);
        var cacheEvents = logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call => call.GetArguments()[2])
            .OfType<IReadOnlyList<KeyValuePair<string, object?>>>()
            .Where(state => state.Any(property =>
                property.Key == "{OriginalFormat}" &&
                Equals(property.Value, "CacheLookup {TradeDate} {Hit}")))
            .Select(state => state.ToDictionary(property => property.Key, property => property.Value))
            .ToArray();
        Assert.Equal(2, cacheEvents.Length);
        Assert.Equal(tradeDate, cacheEvents[0]["TradeDate"]);
        Assert.Equal(false, cacheEvents[0]["Hit"]);
        Assert.Equal(true, cacheEvents[1]["Hit"]);
    }

    [Fact]
    public async Task GetTradesAsync_InnerFailureMarksCacheActivityAsError()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(
                new InvalidOperationException("provider unavailable")));
        var gateway = CreateGateway(innerGateway, new TrackingMemoryCache(timeProvider), timeProvider);
        var activities = new List<Activity>();
        using var activityListener = CreateActivityListener(activities);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None));

        var cacheActivity = Assert.Single(activities, activity =>
            activity.OperationName == InfrastructureTelemetryConstants.CacheLookupActivityName);
        Assert.Equal(ActivityStatusCode.Error, cacheActivity.Status);
        Assert.Equal(
            "InvalidOperationException",
            cacheActivity.GetTagItem(TelemetryCommon.ExceptionTypeTag));
    }

    [Fact]
    public async Task GetTradesAsync_CurrentAndFutureDatesAlwaysReachInnerGateway()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var currentDate = new DateTime(2025, 1, 15);
        var futureDate = new DateTime(2025, 1, 16);

        await gateway.GetTradesAsync(currentDate, CancellationToken.None);
        await gateway.GetTradesAsync(currentDate, CancellationToken.None);
        await gateway.GetTradesAsync(futureDate, CancellationToken.None);
        await gateway.GetTradesAsync(futureDate, CancellationToken.None);

        _ = innerGateway.Received(2).GetTradesAsync(currentDate, Arg.Any<CancellationToken>());
        _ = innerGateway.Received(2).GetTradesAsync(futureDate, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetTradesAsync_FailureIsNotCached()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var callCount = 0;
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref callCount) == 1
                ? Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(
                    new InvalidOperationException("Provider unavailable."))
                : Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_CancellationIsNotCached()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        using var cancellationSource = new CancellationTokenSource();
        var callCount = 0;
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (Interlocked.Increment(ref callCount) == 1)
                {
                    cancellationSource.Cancel();
                    return Task.FromCanceled<IReadOnlyCollection<PowerTradeSnapshot>>(cancellationSource.Token);
                }

                return Task.FromResult(NoTrades);
            });
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gateway.GetTradesAsync(tradeDate, cancellationSource.Token));
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_InvalidDataIsNotCached()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var callCount = 0;
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref callCount) == 1
                ? Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(
                    new InvalidDataException("Invalid provider data."))
                : Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_NullResultIsNotCached()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var callCount = 0;
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ => Interlocked.Increment(ref callCount) == 1
                ? Task.FromResult<IReadOnlyCollection<PowerTradeSnapshot>>(null!)
                : Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_ExpiresAtNextLondonMidnight()
    {
        var timeProvider = CreateTimeProvider(2025, 1, 15, 12);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var callCount = 0;
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromResult(NoTrades);
            });
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(2025, 1, 14);

        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        var storedEntry = Assert.Single(memoryCache.StoredEntries);
        Assert.Equal(new DateTimeOffset(2025, 1, 16, 0, 0, 0, TimeSpan.Zero), storedEntry.Expiration);
        Assert.Equal(1L, storedEntry.Size);

        timeProvider.Advance(TimeSpan.FromHours(12));
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(2, callCount);
    }

    [Theory]
    [InlineData(2025, 3, 29, 12, 2025, 3, 28, 2025, 3, 30, 0)]
    [InlineData(2025, 10, 25, 12, 2025, 10, 24, 2025, 10, 25, 23)]
    public async Task GetTradesAsync_UsesNextLondonMidnightAcrossDst(
        int utcYear,
        int utcMonth,
        int utcDay,
        int utcHour,
        int tradeYear,
        int tradeMonth,
        int tradeDay,
        int expectedUtcYear,
        int expectedUtcMonth,
        int expectedUtcDay,
        int expectedUtcHour)
    {
        var timeProvider = CreateTimeProvider(utcYear, utcMonth, utcDay, utcHour);
        var memoryCache = new TrackingMemoryCache(timeProvider);
        var innerGateway = Substitute.For<IPowerTradeGateway>();
        innerGateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(NoTrades));
        var gateway = CreateGateway(innerGateway, memoryCache, timeProvider);
        var tradeDate = new DateTime(tradeYear, tradeMonth, tradeDay);

        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal(
            new DateTimeOffset(expectedUtcYear, expectedUtcMonth, expectedUtcDay, expectedUtcHour, 0, 0, TimeSpan.Zero),
            Assert.Single(memoryCache.StoredEntries).Expiration);
    }

    private static CachedPowerTradeGateway CreateGateway(
        IPowerTradeGateway innerGateway,
        IMemoryCache memoryCache,
        TimeProvider timeProvider,
        ILogger<CachedPowerTradeGateway>? logger = null) =>
        new(
            innerGateway,
            memoryCache,
            timeProvider,
            logger ?? NullLogger<CachedPowerTradeGateway>.Instance);

    private static ActivityListener CreateActivityListener(List<Activity> activities)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TelemetryCommon.InstrumentationName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static MeterListener CreateMeterListener(List<(string Name, long Value)> measurements)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, currentListener) =>
            {
                if (instrument.Meter.Name == TelemetryCommon.InstrumentationName)
                {
                    currentListener.EnableMeasurementEvents(instrument);
                }
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, _, _) =>
            measurements.Add((instrument.Name, value)));
        listener.Start();
        return listener;
    }

    private static FakeTimeProvider CreateTimeProvider(int year, int month, int day, int hour) =>
        new(new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero));

}