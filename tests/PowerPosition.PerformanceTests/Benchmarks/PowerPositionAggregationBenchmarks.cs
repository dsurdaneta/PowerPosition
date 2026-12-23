using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;

namespace PowerPosition.PerformanceTests.Benchmarks;

[MemoryDiagnoser]
[MedianColumn]
[StdDevColumn]
public class PowerPositionAggregationBenchmarks
{
    private PowerPositionAggregator _aggregator = null!;
    private PowerTradeSnapshot[] _trades = [];

    [Params(1, 14, 100)]
    public int TradeSnapshotCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _aggregator = new PowerPositionAggregator(NullLogger<PowerPositionAggregator>.Instance);
        _trades = Enumerable.Range(0, TradeSnapshotCount)
            .Select(tradeIndex => new PowerTradeSnapshot(
                new DateTime(2024, 1, 1),
                Enumerable.Range(1, 24)
                    .Select(period => new PowerPeriodSnapshot(period, tradeIndex + period * 0.25))
                    .ToArray()))
            .ToArray();
    }

    [Benchmark]
    public IReadOnlyList<HourlyPosition> Aggregate() => _aggregator.Aggregate(_trades);
}