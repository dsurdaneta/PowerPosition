using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.PowerService;
using Xunit;

namespace PowerPosition.Infrastructure.Tests;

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
        TimeProvider timeProvider) =>
        new(
            innerGateway,
            memoryCache,
            timeProvider,
            NullLogger<CachedPowerTradeGateway>.Instance);

    private static FakeTimeProvider CreateTimeProvider(int year, int month, int day, int hour) =>
        new(new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero));

}