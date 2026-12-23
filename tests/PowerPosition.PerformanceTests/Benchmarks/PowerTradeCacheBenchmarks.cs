using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.PowerService;

namespace PowerPosition.PerformanceTests.Benchmarks;

[MemoryDiagnoser]
[MedianColumn]
[StdDevColumn]
public class PowerTradeCacheBenchmarks
{
    private const int CacheMissOperationsPerIteration = 131_072;
    private static readonly DateTime CacheHitTradeDate = new(2020, 1, 1);
    private static readonly DateTime[] CacheMissTradeDates = Enumerable.Range(0, CacheMissOperationsPerIteration)
        .Select(day => new DateTime(2020, 2, 1).AddDays(day))
        .ToArray();
    private static readonly IReadOnlyCollection<PowerTradeSnapshot> Trades =
    [
        new PowerTradeSnapshot(
            new DateTime(2020, 1, 1),
            Enumerable.Range(1, 24)
                .Select(period => new PowerPeriodSnapshot(period, period * 10))
                .ToArray())
    ];

    private MemoryCache _memoryCache = null!;
    private CachedPowerTradeGateway _cachedGateway = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        _memoryCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = CacheMissOperationsPerIteration });
        _cachedGateway = new CachedPowerTradeGateway(
            new StaticPowerTradeGateway(Trades),
            _memoryCache,
            new FixedTimeProvider(new DateTimeOffset(9999, 12, 1, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<CachedPowerTradeGateway>.Instance);

        await _cachedGateway.GetTradesAsync(CacheHitTradeDate, CancellationToken.None);
    }

    [GlobalCleanup]
    public void Cleanup() => _memoryCache.Dispose();

    [IterationSetup(Target = nameof(CacheMiss))]
    public void PrepareCacheMiss() => _memoryCache.Compact(1);

    [Benchmark]
    public Task<IReadOnlyCollection<PowerTradeSnapshot>> CacheHit() =>
        _cachedGateway.GetTradesAsync(CacheHitTradeDate, CancellationToken.None);

    [Benchmark(OperationsPerInvoke = CacheMissOperationsPerIteration)]
    public async Task CacheMiss()
    {
        foreach (var tradeDate in CacheMissTradeDates)
        {
            await _cachedGateway.GetTradesAsync(tradeDate, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private sealed class StaticPowerTradeGateway(
        IReadOnlyCollection<PowerTradeSnapshot> trades) : IPowerTradeGateway
    {
        public Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesAsync(
            DateTime tradeDate,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(trades);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}