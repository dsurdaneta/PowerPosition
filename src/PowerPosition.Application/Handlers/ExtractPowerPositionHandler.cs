using Microsoft.Extensions.Logging;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;

namespace PowerPosition.Application.Handlers;

public sealed class ExtractPowerPositionHandler
{
    private static readonly TimeZoneInfo LondonTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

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

    public async Task<ExtractPowerPositionResult> ExecuteAsync(
        string outputFolder,
        CancellationToken cancellationToken)
    {
        var extractId = Guid.NewGuid();
        using var scope = _logger.BeginScope(new Dictionary<string, object?> { ["ExtractId"] = extractId });
        var failureKind = ExtractFailureKind.Unexpected;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var tradeDate = _londonClock.GetLondonDate();
            _logger.LogInformation("ExtractStarted {ExtractId} {TradeDate}", extractId, tradeDate);

            failureKind = ExtractFailureKind.Provider;
            var trades = await _powerTradeGateway
                .GetTradesAsync(tradeDate, cancellationToken)
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            failureKind = ExtractFailureKind.Data;
            var positions = _powerPositionAggregator.Aggregate(trades);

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

            _logger.LogInformation(
                "ExtractSucceeded {ExtractId} {TradeDate} {OutputPath} {PositionCount}",
                extractId,
                tradeDate,
                outputPath,
                positions.Count);

            return new ExtractPowerPositionResult.Succeeded(extractId, outputPath);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var actualFailureKind = failureKind == ExtractFailureKind.Provider && exception is InvalidDataException
                ? ExtractFailureKind.Data
                : failureKind;
            _logger.LogError(exception, "ExtractFailed {ExtractId} {FailureKind}", extractId, actualFailureKind);
            return new ExtractPowerPositionResult.Failed(extractId, actualFailureKind, exception);
        }
    }
}

public abstract record ExtractPowerPositionResult(Guid ExtractId)
{
    public sealed record Succeeded(Guid ExtractId, string OutputPath) : ExtractPowerPositionResult(ExtractId);

    public sealed record Failed(Guid ExtractId, ExtractFailureKind FailureKind, Exception Exception)
        : ExtractPowerPositionResult(ExtractId);
}

public enum ExtractFailureKind
{
    Provider,
    Data,
    Io,
    Unexpected
}