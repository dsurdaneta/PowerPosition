using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;

namespace PowerPosition.Application.Handlers;

public class ExtractPowerPositionHandler
{
    private const string LondonTimeZoneId = "Europe/London";
    private static readonly TimeZoneInfo LondonTimeZone = TimeZoneInfo.FindSystemTimeZoneById(LondonTimeZoneId);
    internal static readonly Counter<long> ExtractsCompleted =
        TelemetryCommon.Meter.CreateCounter<long>(ApplicationTelemetryConstants.ExtractsCompletedInstrumentName);
    internal static readonly Counter<long> ExtractsFailed =
        TelemetryCommon.Meter.CreateCounter<long>(ApplicationTelemetryConstants.ExtractsFailedInstrumentName);
    internal static readonly Histogram<double> ExtractDuration =
        TelemetryCommon.Meter.CreateHistogram<double>(ApplicationTelemetryConstants.ExtractDurationInstrumentName);

    private readonly ILondonClock _londonClock;
    private readonly IPowerTradeGateway _powerTradeGateway;
    private readonly IPowerPositionAggregator _powerPositionAggregator;
    private readonly ICsvPositionWriter _csvPositionWriter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExtractPowerPositionHandler> _logger;

    public ExtractPowerPositionHandler(
        ILondonClock londonClock,
        IPowerTradeGateway powerTradeGateway,
        IPowerPositionAggregator powerPositionAggregator,
        ICsvPositionWriter csvPositionWriter,
        TimeProvider timeProvider,
        ILogger<ExtractPowerPositionHandler> logger)
    {
        _londonClock = londonClock ?? throw new ArgumentNullException(nameof(londonClock));
        _powerTradeGateway = powerTradeGateway ?? throw new ArgumentNullException(nameof(powerTradeGateway));
        _powerPositionAggregator = powerPositionAggregator ?? throw new ArgumentNullException(nameof(powerPositionAggregator));
        _csvPositionWriter = csvPositionWriter ?? throw new ArgumentNullException(nameof(csvPositionWriter));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<Result<ExtractPowerPositionSuccess, ExtractPowerPositionFailure>> ExecuteAsync(
        string outputFolder,
        CancellationToken cancellationToken,
        string trigger = ApplicationTelemetryConstants.StartupTrigger)
    {
        var correlationId = Guid.NewGuid();
        var startedAt = _timeProvider.GetTimestamp();
        using var activity = TelemetryCommon.ActivitySource.StartActivity(
            ApplicationTelemetryConstants.ExtractActivityName,
            ActivityKind.Internal);
        activity?.SetTag(ApplicationTelemetryConstants.ExtractIdTag, correlationId);
        activity?.SetTag(ApplicationTelemetryConstants.TriggerTag, trigger);
        using var scope = _logger.BeginScope(
            new Dictionary<string, object?> { [ApplicationTelemetryConstants.ExtractIdTag] = correlationId });
        var failureKind = ExtractFailureKind.Unexpected;
        DateTime? tradeDate = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var currentTradeDate = _londonClock.GetLondonDate();
            tradeDate = currentTradeDate;
            activity?.SetTag(TelemetryCommon.TradeDateTag, currentTradeDate);
            _logger.LogInformation("ExtractStarted {ExtractId} {TradeDate} {Trigger}", correlationId, tradeDate, trigger);

            failureKind = ExtractFailureKind.Provider;
            var trades = await _powerTradeGateway
                .GetTradesAsync(currentTradeDate, cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            failureKind = ExtractFailureKind.Data;
            IReadOnlyList<HourlyPosition> positions;
            using (var aggregationActivity = TelemetryCommon.ActivitySource.StartActivity(
                       ApplicationTelemetryConstants.AggregateActivityName,
                       ActivityKind.Internal))
            {
                try
                {
                    positions = _powerPositionAggregator.Aggregate(trades);
                }
                catch (Exception exception)
                {
                    TelemetryCommon.RecordOperationFailure(aggregationActivity, exception);
                    throw;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            failureKind = ExtractFailureKind.Unexpected;
            var extractTime = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), LondonTimeZone);
            var extract = new PowerPositionExtract(extractTime, positions);

            failureKind = ExtractFailureKind.Io;
            var outputPath = await _csvPositionWriter
                .WriteAsync(extract, outputFolder, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new InvalidOperationException("CSV position writer returned no output path.");
            }

            var durationMilliseconds = _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;
            RecordExtractCompleted(trigger, durationMilliseconds);
            _logger.LogInformation(
                "ExtractSucceeded {ExtractId} {TradeDate} {Trigger} {DurationMs} {OutputPath} {PositionCount}",
                correlationId,
                tradeDate,
                trigger,
                durationMilliseconds,
                outputPath,
                positions.Count);

            return Result<ExtractPowerPositionSuccess, ExtractPowerPositionFailure>.Success(
                new ExtractPowerPositionSuccess(correlationId, outputPath));
        }
        catch (OperationCanceledException)
        {
            var durationMilliseconds = _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;
            RecordExtractFailed(
                trigger,
                GetFailureKindTag(ExtractFailureKind.Cancelled),
                durationMilliseconds);
            activity?.SetTag(TelemetryCommon.FailureKindTag, GetFailureKindTag(ExtractFailureKind.Cancelled));
            _logger.LogInformation(
                "ExtractCancelled {ExtractId} {TradeDate} {Trigger} {DurationMs}",
                correlationId,
                tradeDate,
                trigger,
                durationMilliseconds);
            throw;
        }
        catch (Exception exception)
        {
            var actualFailureKind = failureKind == ExtractFailureKind.Provider && exception is InvalidDataException
                ? ExtractFailureKind.Data
                : failureKind;
            var durationMilliseconds = _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;
            RecordExtractFailed(
                trigger,
                GetFailureKindTag(actualFailureKind),
                durationMilliseconds);
            activity?.SetTag(TelemetryCommon.FailureKindTag, GetFailureKindTag(actualFailureKind));
            TelemetryCommon.RecordOperationFailure(activity, exception);
            _logger.LogError(
                exception,
                "ExtractFailed {ExtractId} {TradeDate} {Trigger} {DurationMs} {FailureKind}",
                correlationId,
                tradeDate,
                trigger,
                durationMilliseconds,
                actualFailureKind);
            return Result<ExtractPowerPositionSuccess, ExtractPowerPositionFailure>.Failure(
                new ExtractPowerPositionFailure(correlationId, actualFailureKind, exception));
        }
    }

    private static string GetFailureKindTag(ExtractFailureKind failureKind) =>
        failureKind switch
        {
            ExtractFailureKind.Provider => TelemetryCommon.ProviderFailureKind,
            ExtractFailureKind.Data => TelemetryCommon.DataFailureKind,
            ExtractFailureKind.Io => ApplicationTelemetryConstants.IoFailureKind,
            ExtractFailureKind.Cancelled => TelemetryCommon.CancelledFailureKind,
            _ => ApplicationTelemetryConstants.UnexpectedFailureKind
        };

    internal static void RecordExtractCompleted(string trigger, double durationMilliseconds)
    {
        ExtractsCompleted.Add(1,
            new KeyValuePair<string, object?>(ApplicationTelemetryConstants.TriggerDimensionName, trigger));
        ExtractDuration.Record(durationMilliseconds,
            new KeyValuePair<string, object?>(ApplicationTelemetryConstants.TriggerDimensionName, trigger));
    }

    internal static void RecordExtractFailed(string trigger, string failureKind, double durationMilliseconds)
    {
        ExtractsFailed.Add(1,
            new KeyValuePair<string, object?>(ApplicationTelemetryConstants.TriggerDimensionName, trigger),
            new KeyValuePair<string, object?>(TelemetryCommon.FailureKindTag, failureKind));
        ExtractDuration.Record(durationMilliseconds,
            new KeyValuePair<string, object?>(ApplicationTelemetryConstants.TriggerDimensionName, trigger),
            new KeyValuePair<string, object?>(TelemetryCommon.FailureKindTag, failureKind));
    }
}