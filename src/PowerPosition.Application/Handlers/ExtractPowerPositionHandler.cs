using System.Diagnostics;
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
        string trigger = PowerPositionTelemetry.StartupTrigger)
    {
        var correlationId = Guid.NewGuid();
        var startedAt = _timeProvider.GetTimestamp();
        using var activity = PowerPositionTelemetry.ActivitySource.StartActivity(
            PowerPositionTelemetry.ExtractActivityName,
            ActivityKind.Internal);
        activity?.SetTag(PowerPositionTelemetry.ExtractIdTag, correlationId);
        activity?.SetTag(PowerPositionTelemetry.TriggerTag, trigger);
        using var scope = _logger.BeginScope(
            new Dictionary<string, object?> { [PowerPositionTelemetry.ExtractIdTag] = correlationId });
        var failureKind = ExtractFailureKind.Unexpected;
        DateTime? tradeDate = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var currentTradeDate = _londonClock.GetLondonDate();
            tradeDate = currentTradeDate;
            activity?.SetTag(PowerPositionTelemetry.TradeDateTag, currentTradeDate);
            _logger.LogInformation("ExtractStarted {ExtractId} {TradeDate} {Trigger}", correlationId, tradeDate, trigger);

            failureKind = ExtractFailureKind.Provider;
            var trades = await _powerTradeGateway
                .GetTradesAsync(currentTradeDate, cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            failureKind = ExtractFailureKind.Data;
            IReadOnlyList<HourlyPosition> positions;
            using (var aggregationActivity = PowerPositionTelemetry.ActivitySource.StartActivity(
                       PowerPositionTelemetry.AggregateActivityName,
                       ActivityKind.Internal))
            {
                try
                {
                    positions = _powerPositionAggregator.Aggregate(trades);
                }
                catch (Exception exception)
                {
                    PowerPositionTelemetry.RecordOperationFailure(aggregationActivity, exception);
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
            PowerPositionTelemetry.RecordExtractCompleted(trigger, durationMilliseconds);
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
            PowerPositionTelemetry.RecordExtractFailed(
                trigger,
                GetFailureKindTag(ExtractFailureKind.Cancelled),
                durationMilliseconds);
            activity?.SetTag(PowerPositionTelemetry.FailureKindTag, GetFailureKindTag(ExtractFailureKind.Cancelled));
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
            PowerPositionTelemetry.RecordExtractFailed(
                trigger,
                GetFailureKindTag(actualFailureKind),
                durationMilliseconds);
            activity?.SetTag(PowerPositionTelemetry.FailureKindTag, GetFailureKindTag(actualFailureKind));
            PowerPositionTelemetry.RecordOperationFailure(activity, exception);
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
            ExtractFailureKind.Provider => PowerPositionTelemetry.ProviderFailureKind,
            ExtractFailureKind.Data => PowerPositionTelemetry.DataFailureKind,
            ExtractFailureKind.Io => PowerPositionTelemetry.IoFailureKind,
            ExtractFailureKind.Cancelled => PowerPositionTelemetry.CancelledFailureKind,
            _ => PowerPositionTelemetry.UnexpectedFailureKind
        };
}