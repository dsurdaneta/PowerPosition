using System.Globalization;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using PowerPosition.Application.Observability;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.Csv;
using PowerPosition.Infrastructure.Observability;
using Xunit;

namespace PowerPosition.Infrastructure.Tests;

[Collection("PowerPositionObservability")]
public class CsvPositionWriterTests : IDisposable
{
    private readonly string _outputFolder = Path.Combine(Path.GetTempPath(), $"PowerPosition-{Guid.NewGuid():N}");

    [Fact]
    public async Task WritesInvariantCsvInPeriodOrderAndCreatesOutputFolderAsync()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            var extract = CreateExtract(CreatePositions(reverse: true));
            var path = await new CsvPositionWriter().WriteAsync(extract, _outputFolder, CancellationToken.None);

            var expectedPath = Path.Combine(_outputFolder, "PowerPosition_20141220_1837.csv");
            Assert.Equal(expectedPath, path);
            Assert.True(Directory.Exists(_outputFolder));
            Assert.Equal(CreateExpectedLines(), await File.ReadAllLinesAsync(path));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public async Task ReplacesExistingFileWithCompleteCsvAsync()
    {
        Directory.CreateDirectory(_outputFolder);
        var path = Path.Combine(_outputFolder, "PowerPosition_20141220_1837.csv");
        await File.WriteAllTextAsync(path, "previous valid content");

        await new CsvPositionWriter().WriteAsync(CreateExtract(CreatePositions()), _outputFolder, CancellationToken.None);

        Assert.Equal(CreateExpectedLines(), await File.ReadAllLinesAsync(path));
    }

    [Fact]
    public async Task WriteAsync_RecordsOutputActivityRowsAndDuration()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);

        await new CsvPositionWriter().WriteAsync(
            CreateExtract(CreatePositions()),
            _outputFolder,
            CancellationToken.None);

        var writeActivity = Assert.Single(activities, activity =>
            activity.OperationName == InfrastructureTelemetryConstants.CsvWriteActivityName);
        Assert.Equal(24, writeActivity.GetTagItem(InfrastructureTelemetryConstants.PositionCountTag));
        Assert.Equal(ActivityStatusCode.Unset, writeActivity.Status);
        Assert.Contains(measurements, measurement =>
            measurement.Name == "power_position.csv.rows" && measurement.Value == 24);
        Assert.Contains(measurements, measurement =>
            measurement.Name == "power_position.csv.write.duration");
    }

    [Fact]
    public async Task WriteAsync_InvalidPositionCountMarksActivityAsError()
    {
        var activities = new List<Activity>();
        using var activityListener = CreateActivityListener(activities);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new CsvPositionWriter().WriteAsync(
                CreateExtract(CreatePositions().Take(23).ToArray()),
                _outputFolder,
                CancellationToken.None));

        var writeActivity = Assert.Single(activities, activity =>
            activity.OperationName == InfrastructureTelemetryConstants.CsvWriteActivityName);
        Assert.Equal(ActivityStatusCode.Error, writeActivity.Status);
        Assert.Equal(
            "ArgumentException",
            writeActivity.GetTagItem(TelemetryCommon.ExceptionTypeTag));
    }

    [Fact]
    public async Task RejectsNonPositiveConfiguredBufferSizeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CsvPositionWriter:BufferSize"] = "0"
            })
            .Build();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            new CsvPositionWriter(configuration).WriteAsync(
                CreateExtract(CreatePositions()),
                _outputFolder,
                CancellationToken.None));
    }

    [Fact]
    public async Task FailedWriteDoesNotReplaceExistingFileAsync()
    {
        Directory.CreateDirectory(_outputFolder);
        var path = Path.Combine(_outputFolder, "PowerPosition_20141220_1837.csv");
        const string existingContent = "previous valid content";
        await File.WriteAllTextAsync(path, existingContent);
        var incompleteExtract = CreateExtract(CreatePositions().Take(23).ToArray());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new CsvPositionWriter().WriteAsync(incompleteExtract, _outputFolder, CancellationToken.None));

        Assert.Equal(existingContent, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task EscapesCsvFieldsAsync()
    {
        var positions = CreatePositions().ToArray();
        positions[0] = positions[0] with { LocalTime = "23:00, \"special\"" };

        var path = await new CsvPositionWriter().WriteAsync(
            CreateExtract(positions),
            _outputFolder,
            CancellationToken.None);

        var lines = await File.ReadAllLinesAsync(path);
        Assert.Equal("\"23:00, \"\"special\"\"\",0.5", lines[1]);
    }

    [Fact]
    public async Task HonorsCancellationBeforeCreatingOutputFolderAsync()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new CsvPositionWriter().WriteAsync(
                CreateExtract(CreatePositions()),
                _outputFolder,
                cancellationSource.Token));

        Assert.False(Directory.Exists(_outputFolder));
        var writeActivity = Assert.Single(activities, activity =>
            activity.OperationName == InfrastructureTelemetryConstants.CsvWriteActivityName);
        Assert.Equal(ActivityStatusCode.Unset, writeActivity.Status);
        Assert.Equal(
            TelemetryCommon.CancelledFailureKind,
            writeActivity.GetTagItem(TelemetryCommon.FailureKindTag));
        Assert.DoesNotContain(measurements, measurement => measurement.Name == "power_position.csv.rows");
    }

    public void Dispose()
    {
        if (Directory.Exists(_outputFolder))
        {
            Directory.Delete(_outputFolder, recursive: true);
        }
    }

    private static PowerPositionExtract CreateExtract(IReadOnlyList<HourlyPosition> positions) =>
        new(new DateTimeOffset(2014, 12, 20, 18, 37, 0, TimeSpan.Zero), positions);

    private static IReadOnlyList<HourlyPosition> CreatePositions(bool reverse = false)
    {
        var periods = Enumerable.Range(1, 24);
        if (reverse)
        {
            periods = periods.Reverse();
        }

        return periods
            .Select(period => new HourlyPosition(period, GetLocalTime(period), period - 0.5))
            .ToArray();
    }

    private static string[] CreateExpectedLines() =>
        new[] { "Local Time,Volume" }
            .Concat(Enumerable.Range(1, 24).Select(period =>
                $"{GetLocalTime(period)},{(period - 0.5).ToString("R", CultureInfo.InvariantCulture)}"))
            .ToArray();

    private static string GetLocalTime(int period) =>
        period == 1 ? "23:00" : $"{period - 2:00}:00";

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

    private static MeterListener CreateMeterListener(List<(string Name, double Value)> measurements)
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
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
            measurements.Add((instrument.Name, value)));
        listener.Start();
        return listener;
    }
}