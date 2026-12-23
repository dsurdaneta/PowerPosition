using BenchmarkDotNet.Running;
using PowerPosition.PerformanceTests.Benchmarks;

BenchmarkSwitcher.FromAssembly(typeof(PowerPositionAggregationBenchmarks).Assembly).Run(args);
