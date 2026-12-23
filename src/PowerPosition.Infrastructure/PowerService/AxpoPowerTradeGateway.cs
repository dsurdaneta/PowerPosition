using Axpo;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Paramore.Fences;
using Paramore.Fences.Registry;
using Paramore.Fences.Timeout;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.Observability;

namespace PowerPosition.Infrastructure.PowerService;

public class AxpoPowerTradeGateway : IPowerTradeGateway
{
    internal static readonly Histogram<double> ProviderDuration =
        TelemetryCommon.Meter.CreateHistogram<double>(InfrastructureTelemetryConstants.ProviderDurationInstrumentName);
    internal static readonly Counter<long> ProviderCalls =
        TelemetryCommon.Meter.CreateCounter<long>(InfrastructureTelemetryConstants.ProviderCallsInstrumentName);
    private readonly IPowerService _powerService;
    private readonly ILogger<AxpoPowerTradeGateway> _logger;
    private readonly ResiliencePipeline _resiliencePipeline;
    private readonly TimeProvider _timeProvider;

    public AxpoPowerTradeGateway(
        IPowerService powerService,
        ILogger<AxpoPowerTradeGateway> logger,
        ResiliencePipelineProvider<string> resiliencePipelineProvider,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(powerService);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(resiliencePipelineProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _powerService = powerService;
        _logger = logger;
        _timeProvider = timeProvider;
        _resiliencePipeline = resiliencePipelineProvider.GetPipeline(PowerTradeGatewayDefaults.ResiliencePipelineName);
    }

    public async Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesAsync(
        DateTime tradeDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var startedAt = _timeProvider.GetTimestamp();
        using var activity = TelemetryCommon.ActivitySource.StartActivity(
            InfrastructureTelemetryConstants.ProviderActivityName,
            ActivityKind.Client);
        activity?.SetTag(TelemetryCommon.TradeDateTag, tradeDate);
        var attempt = 0;
        try
        {
            var trades = await _resiliencePipeline.ExecuteAsync(
                    async attemptCancellationToken =>
                    {
                        attempt++;
                        var attemptStartedAt = _timeProvider.GetTimestamp();
                        if (attempt > 1)
                        {
                            _logger.LogWarning(
                                "ProviderRetry {Attempt} {TradeDate} {DurationMs}",
                                attempt,
                                tradeDate,
                                _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds);
                        }

                        _logger.LogInformation(
                            "ProviderAttempt {Attempt} {TradeDate}",
                            attempt,
                            tradeDate);

                        ProviderCalls.Add(1);
                        try
                        {
                            return await GetTradesForAttemptAsync(tradeDate, attemptCancellationToken)
                                .ConfigureAwait(false);
                        }
                        finally
                        {
                            ProviderDuration.Record(
                                _timeProvider.GetElapsedTime(attemptStartedAt).TotalMilliseconds);
                        }
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var durationMilliseconds = _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds;
            activity?.SetTag(InfrastructureTelemetryConstants.TradeCountTag, trades.Count);
            activity?.SetStatus(ActivityStatusCode.Ok);
            _logger.LogInformation(
                "ProviderSucceeded {TradeDate} {TradeCount} {DurationMs}",
                tradeDate,
                trades.Count,
                durationMilliseconds);
            return trades;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            activity?.SetTag(
                TelemetryCommon.FailureKindTag,
                TelemetryCommon.CancelledFailureKind);
            throw;
        }
        catch (TimeoutRejectedException exception)
        {
            var timeoutException = new InvalidOperationException(
                $"Power service timed out retrieving trades for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat)}.",
                exception);
            LogProviderFailure(tradeDate, attempt, timeoutException);
            activity?.SetTag(
                TelemetryCommon.FailureKindTag,
                TelemetryCommon.ProviderFailureKind);
            TelemetryCommon.RecordOperationFailure(activity, timeoutException);
            throw timeoutException;
        }
        catch (Exception exception)
        {
            LogProviderFailure(tradeDate, attempt, exception);
            activity?.SetTag(
                TelemetryCommon.FailureKindTag,
                exception is InvalidDataException
                    ? TelemetryCommon.DataFailureKind
                    : TelemetryCommon.ProviderFailureKind);
            TelemetryCommon.RecordOperationFailure(activity, exception);
            throw;
        }
    }

    private async Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesForAttemptAsync(
        DateTime tradeDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IEnumerable<PowerTrade>? serviceTrades;
        try
        {
            serviceTrades = await _powerService
                .GetTradesAsync(tradeDate)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw CreateProviderException(tradeDate, exception);
        }

        if (serviceTrades is null)
        {
            throw CreateInvalidDataException(
                tradeDate,
                $"Power service returned a null trade collection for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat)}.");
        }

        PowerTrade[] trades;
        try
        {
            trades = serviceTrades.ToArray();
        }
        catch (Exception exception)
        {
            throw CreateProviderException(tradeDate, exception);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var snapshots = new List<PowerTradeSnapshot>(trades.Length);
        for (var tradeIndex = 0; tradeIndex < trades.Length; tradeIndex++)
        {
            var trade = trades[tradeIndex];
            if (trade is null)
            {
                throw CreateInvalidDataException(
                    tradeDate,
                    $"Power service returned a null trade at index {tradeIndex} " +
                    $"for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat)}.");
            }

            var periods = trade.Periods;
            if (periods is null)
            {
                throw CreateInvalidDataException(
                    tradeDate,
                    $"Power service returned a null period array for trade at index {tradeIndex} " +
                    $"for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat)}.");
            }

            var periodSnapshots = new PowerPeriodSnapshot[periods.Length];
            for (var periodIndex = 0; periodIndex < periods.Length; periodIndex++)
            {
                var period = periods[periodIndex];
                periodSnapshots[periodIndex] = new PowerPeriodSnapshot(period.Period, period.Volume);
            }

            snapshots.Add(new PowerTradeSnapshot(trade.Date, periodSnapshots));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return snapshots;
    }

    private static InvalidOperationException CreateProviderException(DateTime tradeDate, Exception exception) =>
        new($"Power service failed to retrieve trades for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat)}.", exception);

    private void LogProviderFailure(DateTime tradeDate, int attempt, Exception exception) =>
        _logger.LogError(
            exception,
            "Power service failed to retrieve trades for {TradeDate} after {AttemptCount} attempts.",
            tradeDate,
            attempt);

    private InvalidDataException CreateInvalidDataException(DateTime tradeDate, string message)
    {
        var exception = new InvalidDataException(message);
        _logger.LogError(exception, "Power service returned invalid trade data for {TradeDate}.", tradeDate);
        return exception;
    }
}