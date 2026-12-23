using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PowerPosition.Application.Handlers;
using PowerPosition.ConsoleApp.Configuration;

namespace PowerPosition.ConsoleApp.Scheduling;

public class PowerPositionWorker : BackgroundService
{
    private readonly ExtractPowerPositionHandler _extractPowerPositionHandler;
    private readonly PowerPositionOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PowerPositionWorker> _logger;

    public PowerPositionWorker(
        ExtractPowerPositionHandler extractPowerPositionHandler,
        IOptions<PowerPositionOptions> options,
        TimeProvider timeProvider,
        ILogger<PowerPositionWorker> logger)
    {
        ArgumentNullException.ThrowIfNull(extractPowerPositionHandler);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _extractPowerPositionHandler = extractPowerPositionHandler;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await ExecuteExtractAsync(stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(
                TimeSpan.FromMinutes(_options.IntervalMinutes),
                _timeProvider);

            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteExtractAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ExecuteExtractAsync(CancellationToken cancellationToken)
    {
        var startedAt = _timeProvider.GetTimestamp();
        _logger.LogInformation("Power position extraction attempt started.");

        try
        {
            var result = await _extractPowerPositionHandler
                .ExecuteAsync(_options.OutputFolder, cancellationToken)
                .ConfigureAwait(false);
            var duration = _timeProvider.GetElapsedTime(startedAt);

            if (result.IsSuccess)
            {
                _logger.LogInformation(
                    "Power position extraction completed in {DurationMilliseconds} ms at {OutputPath}.",
                    duration.TotalMilliseconds,
                    result.Value?.OutputPath);
                return;
            }

            var failure = result.Error;
            _logger.LogError(
                failure?.Exception,
                "Power position extraction failed in {DurationMilliseconds} ms with {FailureKind}.",
                duration.TotalMilliseconds,
                failure?.FailureKind);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var duration = _timeProvider.GetElapsedTime(startedAt);
            _logger.LogError(
                exception,
                "Power position extraction failed unexpectedly in {DurationMilliseconds} ms.",
                duration.TotalMilliseconds);
        }
    }
}