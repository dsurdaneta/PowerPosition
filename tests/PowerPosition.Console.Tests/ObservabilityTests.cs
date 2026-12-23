using System.Diagnostics;
using System.Diagnostics.Metrics;
using Axpo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using NSubstitute;
using PowerPosition.Application.Handlers;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.ConsoleApp;
using PowerPosition.ConsoleApp.Configuration;
using PowerPosition.ConsoleApp.Scheduling;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure;
using PowerPosition.Infrastructure.Observability;
using Xunit;

namespace PowerPosition.Console.Tests;

[Collection("PowerPositionObservability")]
public class ObservabilityTests
{
    private const double SensitiveTradeVolume = 987654.321;
    private const string OutputPath = "output/position.csv";
    private static readonly DateTime TradeDate = new(2025, 1, 15);
    private static readonly IReadOnlyCollection<PowerTradeSnapshot> Trades =
    [
        new(TradeDate, [new PowerPeriodSnapshot(1, SensitiveTradeVolume)])
    ];

    [Fact]
    public async Task ExecuteAsync_ValidExtractCorrelatesLogsAndTraceAndRecordsCompletion()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value, Dictionary<string, object?> Tags)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        var logger = Substitute.For<ILogger<ExtractPowerPositionHandler>>();
        var gateway = Substitute.For<IPowerTradeGateway>();
        gateway.GetTradesAsync(TradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Trades));
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        var positions = new[] { new HourlyPosition(1, "23:00", SensitiveTradeVolume) };
        aggregator.Aggregate(Trades).Returns(positions);
        var writer = Substitute.For<ICsvPositionWriter>();
        writer.WriteAsync(Arg.Any<PowerPositionExtract>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OutputPath));
        var handler = CreateHandler(gateway, aggregator, writer, logger);

        var result = await handler.ExecuteAsync("output", CancellationToken.None, ApplicationTelemetryConstants.TimerTrigger);

        Assert.True(result.IsSuccess);
        var extractId = result.Value!.ExtractId;
        var extractActivity = Assert.Single(activities, item => item.OperationName == ApplicationTelemetryConstants.ExtractActivityName);
        var aggregationActivity = Assert.Single(activities, item => item.OperationName == ApplicationTelemetryConstants.AggregateActivityName);
        Assert.Equal(extractActivity.SpanId, aggregationActivity.ParentSpanId);
        Assert.Equal(extractId, extractActivity.GetTagItem(ApplicationTelemetryConstants.ExtractIdTag));
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, extractActivity.GetTagItem(ApplicationTelemetryConstants.TriggerTag));
        Assert.Equal(TradeDate, extractActivity.GetTagItem(TelemetryCommon.TradeDateTag));

        var startFields = GetLogEventFields(logger, "ExtractStarted");
        var successFields = GetLogEventFields(logger, "ExtractSucceeded");
        Assert.Equal(extractId, startFields[ApplicationTelemetryConstants.ExtractIdTag]);
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, startFields[ApplicationTelemetryConstants.TriggerTag]);
        Assert.Equal(extractId, successFields[ApplicationTelemetryConstants.ExtractIdTag]);
        Assert.Equal(TradeDate, successFields[TelemetryCommon.TradeDateTag]);
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, successFields[ApplicationTelemetryConstants.TriggerTag]);
        Assert.Equal(OutputPath, successFields["OutputPath"]);
        Assert.Equal(positions.Length, successFields["PositionCount"]);
        logger.Received(1).BeginScope(
            Arg.Is<Dictionary<string, object?>>(scope =>
                Equals(scope[ApplicationTelemetryConstants.ExtractIdTag], extractId)));

        var completedMeasurement = Assert.Single(measurements, item =>
            item.Name == "power_position.extracts.completed");
        Assert.Equal(1, completedMeasurement.Value);
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, completedMeasurement.Tags["trigger"]);
        Assert.DoesNotContain(completedMeasurement.Tags.Keys, key => key is "ExtractId" or "OutputPath");
        Assert.DoesNotContain(
            logger.ReceivedCalls()
                .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
                .Select(call => call.GetArguments()[2]?.ToString() ?? string.Empty),
            message => message.Contains(SensitiveTradeVolume.ToString("R", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteAsync_ProductionPipelineNestsInfrastructureSpansUnderOneExtract()
    {
        Assert.Equal(TelemetryCommon.InstrumentationName, TelemetryCommon.ActivitySource.Name);
        Assert.Equal(TelemetryCommon.InstrumentationName, TelemetryCommon.Meter.Name);
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value, Dictionary<string, object?> Tags)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        var trade = PowerTrade.Create(TradeDate, 24);
        foreach (var period in trade.Periods)
        {
            period.SetVolume(SensitiveTradeVolume);
        }

        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(TradeDate).Returns(Task.FromResult<IEnumerable<PowerTrade>>([trade]));
        var londonClock = Substitute.For<ILondonClock>();
        londonClock.GetLondonDate().Returns(TradeDate);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddPowerPositionInfrastructure();
        services.AddSingleton<IPowerService>(powerService);
        services.AddSingleton<ILondonClock>(londonClock);
        services.AddSingleton<IPowerPositionAggregator, PowerPositionAggregator>();
        services.AddTransient<ExtractPowerPositionHandler>();
        using var serviceProvider = services.BuildServiceProvider();
        var handler = serviceProvider.GetRequiredService<ExtractPowerPositionHandler>();
        var outputFolder = Path.Combine(Path.GetTempPath(), $"PowerPosition-{Guid.NewGuid():N}");

        try
        {
            var result = await handler.ExecuteAsync(outputFolder, CancellationToken.None);

            Assert.True(result.IsSuccess);
            var extractActivity = Assert.Single(activities, item =>
                item.OperationName == ApplicationTelemetryConstants.ExtractActivityName);
            var cacheActivity = Assert.Single(activities, item =>
                item.OperationName == InfrastructureTelemetryConstants.CacheLookupActivityName);
            var providerActivity = Assert.Single(activities, item =>
                item.OperationName == InfrastructureTelemetryConstants.ProviderActivityName);
            var aggregationActivity = Assert.Single(activities, item =>
                item.OperationName == ApplicationTelemetryConstants.AggregateActivityName);
            var csvActivity = Assert.Single(activities, item =>
                item.OperationName == InfrastructureTelemetryConstants.CsvWriteActivityName);
            Assert.Equal(extractActivity.SpanId, cacheActivity.ParentSpanId);
            Assert.Equal(cacheActivity.SpanId, providerActivity.ParentSpanId);
            Assert.Equal(extractActivity.SpanId, aggregationActivity.ParentSpanId);
            Assert.Equal(extractActivity.SpanId, csvActivity.ParentSpanId);
            Assert.All(activities, item => Assert.Equal(extractActivity.TraceId, item.TraceId));
            Assert.All(activities, item =>
                Assert.DoesNotContain(item.Tags, tag => Equals(tag.Value, SensitiveTradeVolume)));
            Assert.Contains(measurements, item =>
                item.Name == "power_position.provider.calls" && item.Value == 1);
            Assert.Contains(measurements, item =>
                item.Name == "power_position.cache.misses" && item.Value == 1);
            var extractDurationMeasurement = Assert.Single(measurements, item =>
                item.Name == "power_position.extract.duration");
            Assert.Equal(ApplicationTelemetryConstants.StartupTrigger, extractDurationMeasurement.Tags["trigger"]);
            Assert.DoesNotContain(
                extractDurationMeasurement.Tags.Keys,
                key => key is "ExtractId" or "OutputPath");
            Assert.Single(measurements, item =>
                item.Name == "power_position.csv.rows" && item.Value == 24);
        }
        finally
        {
            if (Directory.Exists(outputFolder))
            {
                Directory.Delete(outputFolder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ExecuteAsync_ProviderFailureSetsErrorTraceAndLowCardinalityFailureMetric()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value, Dictionary<string, object?> Tags)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        var logger = Substitute.For<ILogger<ExtractPowerPositionHandler>>();
        var gateway = Substitute.For<IPowerTradeGateway>();
        var providerException = new InvalidOperationException("provider unavailable");
        gateway.GetTradesAsync(TradeDate, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(providerException));
        var handler = CreateHandler(
            gateway,
            Substitute.For<IPowerPositionAggregator>(),
            Substitute.For<ICsvPositionWriter>(),
            logger);

        var result = await handler.ExecuteAsync("output", CancellationToken.None, ApplicationTelemetryConstants.TimerTrigger);

        Assert.True(result.IsFailure);
        var extractActivity = Assert.Single(activities, item => item.OperationName == ApplicationTelemetryConstants.ExtractActivityName);
        Assert.Equal(ActivityStatusCode.Error, extractActivity.Status);
        Assert.Equal("InvalidOperationException", extractActivity.GetTagItem(TelemetryCommon.ExceptionTypeTag));
        Assert.Equal(TelemetryCommon.ProviderFailureKind, extractActivity.GetTagItem(TelemetryCommon.FailureKindTag));
        var failedMeasurement = Assert.Single(measurements, item =>
            item.Name == "power_position.extracts.failed");
        Assert.Equal(1, failedMeasurement.Value);
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, failedMeasurement.Tags["trigger"]);
        Assert.Equal(TelemetryCommon.ProviderFailureKind, failedMeasurement.Tags[TelemetryCommon.FailureKindTag]);
        var failedFields = GetLogEventFields(logger, "ExtractFailed");
        Assert.Equal(result.Error!.ExtractId, failedFields[ApplicationTelemetryConstants.ExtractIdTag]);
        Assert.Equal(ApplicationTelemetryConstants.TimerTrigger, failedFields[ApplicationTelemetryConstants.TriggerTag]);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationIsInformationalAndDoesNotSetTraceError()
    {
        var activities = new List<Activity>();
        var measurements = new List<(string Name, double Value, Dictionary<string, object?> Tags)>();
        using var activityListener = CreateActivityListener(activities);
        using var meterListener = CreateMeterListener(measurements);
        var logger = Substitute.For<ILogger<ExtractPowerPositionHandler>>();
        var handler = CreateHandler(
            Substitute.For<IPowerTradeGateway>(),
            Substitute.For<IPowerPositionAggregator>(),
            Substitute.For<ICsvPositionWriter>(),
            logger);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.ExecuteAsync("output", cancellationSource.Token));

        var extractActivity = Assert.Single(activities, item => item.OperationName == ApplicationTelemetryConstants.ExtractActivityName);
        Assert.Equal(ActivityStatusCode.Unset, extractActivity.Status);
        Assert.Equal(TelemetryCommon.CancelledFailureKind, extractActivity.GetTagItem(TelemetryCommon.FailureKindTag));
        Assert.Contains(measurements, item =>
            item.Name == "power_position.extracts.failed" &&
            Equals(item.Tags[TelemetryCommon.FailureKindTag], TelemetryCommon.CancelledFailureKind));
        var cancelledFields = GetLogEventFields(logger, "ExtractCancelled");
        Assert.Equal(ApplicationTelemetryConstants.StartupTrigger, cancelledFields[ApplicationTelemetryConstants.TriggerTag]);
        Assert.DoesNotContain(
            logger.ReceivedCalls()
                .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
                .Select(call => call.GetArguments()[2]?.ToString() ?? string.Empty),
            message => message.Contains("ExtractFailed", StringComparison.Ordinal));
    }

    [Fact]
    public void CreateHost_WhenOtlpEndpointIsAbsent_RegistersConsoleTelemetryProviders()
    {
        using var host = PowerPositionHost.CreateHost(["--OTEL_EXPORTER_OTLP_ENDPOINT="]);

        Assert.NotNull(host.Services.GetRequiredService<TracerProvider>());
        Assert.NotNull(host.Services.GetRequiredService<MeterProvider>());
        Assert.Contains(host.Services.GetServices<ILoggerProvider>(), provider => provider is OpenTelemetryLoggerProvider);
    }

    [Fact]
    public async Task ExecuteAsync_LogsStartupMetadataBeforeRunningImmediateExtract()
    {
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2025, 1, 15, 12, 0, 0, TimeSpan.Zero));
        var gateway = Substitute.For<IPowerTradeGateway>();
        gateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Trades));
        var aggregator = Substitute.For<IPowerPositionAggregator>();
        aggregator.Aggregate(Trades).Returns([new HourlyPosition(1, "23:00", SensitiveTradeVolume)]);
        var writer = Substitute.For<ICsvPositionWriter>();
        writer.WriteAsync(Arg.Any<PowerPositionExtract>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OutputPath));
        var extractLogger = Substitute.For<ILogger<ExtractPowerPositionHandler>>();
        var handler = CreateHandler(gateway, aggregator, writer, extractLogger, timeProvider);
        var logger = Substitute.For<ILogger<PowerPositionWorker>>();
        using var worker = new PowerPositionWorker(
            handler,
            Options.Create(new PowerPositionOptions { OutputFolder = "output", IntervalMinutes = 1 }),
            timeProvider,
            logger);

        await worker.StartAsync(CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StopAsync(timeout.Token);

        var startupFields = GetLogEventFields(logger, "ApplicationStarted");
        Assert.Equal("Europe/London", startupFields["TimeZoneId"]);
        Assert.Equal(1, startupFields["IntervalMinutes"]);
        Assert.Equal("output", startupFields["OutputFolder"]);
        Assert.Equal("Axpo.PowerService", startupFields["ProviderImplementation"]);
        Assert.False(string.IsNullOrWhiteSpace(startupFields["ApplicationVersion"]?.ToString()));
        Assert.Equal(
            ApplicationTelemetryConstants.StartupTrigger,
            GetLogEventFields(extractLogger, "ExtractStarted")[ApplicationTelemetryConstants.TriggerTag]);
    }

    private static ExtractPowerPositionHandler CreateHandler(
        IPowerTradeGateway gateway,
        IPowerPositionAggregator aggregator,
        ICsvPositionWriter writer,
        ILogger<ExtractPowerPositionHandler> logger,
        TimeProvider? timeProvider = null)
    {
        var londonClock = Substitute.For<ILondonClock>();
        londonClock.GetLondonDate().Returns(TradeDate);
        return new ExtractPowerPositionHandler(
            londonClock,
            gateway,
            aggregator,
            writer,
            timeProvider ?? TimeProvider.System,
            logger);
    }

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

    private static MeterListener CreateMeterListener(
        List<(string Name, double Value, Dictionary<string, object?> Tags)> measurements)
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
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            measurements.Add((instrument.Name, value, tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value))));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            measurements.Add((instrument.Name, value, tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value))));
        listener.Start();
        return listener;
    }

    private static Dictionary<string, object?> GetLogEventFields(ILogger logger, string eventName) =>
        logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call => call.GetArguments()[2])
            .OfType<IReadOnlyList<KeyValuePair<string, object?>>>()
            .Where(state => state.Any(property =>
                property.Key == "{OriginalFormat}" &&
                property.Value is string format &&
                format.StartsWith(eventName, StringComparison.Ordinal)))
            .Select(state => state.ToDictionary(property => property.Key, property => property.Value))
            .Single();
}