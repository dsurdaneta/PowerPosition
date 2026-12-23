# Performance Benchmarks

Run the BenchmarkDotNet suite from the `main` directory in Release configuration:

```text
dotnet run --configuration Release --project tests/PowerPosition.PerformanceTests -- --filter '*'
```

The suite measures power-position aggregation with 1, 14, and 100 trade snapshots, cached gateway hits and misses, and writing a 24-row CSV file. Inputs are synthetic and deterministic, and fixtures are prepared outside the measured operations. The cache-miss case resets the cache between iterations and measures a 131,072-request batch, reported per request. BenchmarkDotNet reports mean, median, standard deviation, and memory allocations; no timing threshold is used by correctness tests or CI.

Reports are written to `BenchmarkDotNet.Artifacts/`, which is ignored by Git. Benchmark selection and other BenchmarkDotNet options can be passed after the project path, for example:

```text
dotnet run --configuration Release --project tests/PowerPosition.PerformanceTests -- --filter '*PowerPositionAggregationBenchmarks*'
```