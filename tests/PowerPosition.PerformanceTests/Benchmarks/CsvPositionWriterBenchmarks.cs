using System.Globalization;
using BenchmarkDotNet.Attributes;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.Csv;

namespace PowerPosition.PerformanceTests.Benchmarks;

[MemoryDiagnoser]
[MedianColumn]
[StdDevColumn]
public class CsvPositionWriterBenchmarks
{
    private CsvPositionWriter _writer = null!;
    private PowerPositionExtract _extract = null!;
    private string _outputFolder = null!;

    [GlobalSetup]
    public void Setup()
    {
        _outputFolder = Path.Combine(
            "BenchmarkDotNet.Artifacts",
            "CsvWriterOutput",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_outputFolder);

        var firstPeriodStart = new DateTime(2024, 1, 1, 23, 0, 0);
        var positions = Enumerable.Range(1, 24)
            .Select(period => new HourlyPosition(
                period,
                firstPeriodStart.AddHours(period - 1).ToString("HH:mm", CultureInfo.InvariantCulture),
                period * 10))
            .ToArray();

        _extract = new PowerPositionExtract(
            new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            positions);
        _writer = new CsvPositionWriter();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_outputFolder))
        {
            Directory.Delete(_outputFolder, recursive: true);
        }
    }

    [Benchmark]
    public Task<string> Write24RowCsv() =>
        _writer.WriteAsync(_extract, _outputFolder, CancellationToken.None);
}