using System.Reflection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Handlers;
using PowerPosition.ConsoleApp.Configuration;

namespace PowerPosition.ConsoleApp.Scheduling;

public class PowerPositionWorker : BackgroundService
{
    private const string LondonTimeZoneId = "Europe/London";
    private const string ProviderImplementationName = "Axpo.PowerService";
    private const string UnknownApplicationVersion = "unknown";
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
            var applicationVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
                                     ?? UnknownApplicationVersion;
            var londonTimeZone = TimeZoneInfo.FindSystemTimeZoneById(LondonTimeZoneId);
            _logger.LogInformation(
                "ApplicationStarted {ApplicationVersion} {TimeZoneId} {IntervalMinutes} {OutputFolder} {ProviderImplementation}",
                applicationVersion,
                londonTimeZone.Id,
                _options.IntervalMinutes,
                _options.OutputFolder,
                ProviderImplementationName);

            await ExecuteExtractAsync(stoppingToken, ApplicationTelemetryConstants.StartupTrigger).ConfigureAwait(false);

            using var timer = new PeriodicTimer(
                TimeSpan.FromMinutes(_options.IntervalMinutes),
                _timeProvider);

            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await ExecuteExtractAsync(stoppingToken, ApplicationTelemetryConstants.TimerTrigger).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ExecuteExtractAsync(CancellationToken cancellationToken, string trigger)
    {
        var startedAt = _timeProvider.GetTimestamp();

        try
        {
            await _extractPowerPositionHandler
                .ExecuteAsync(_options.OutputFolder, cancellationToken, trigger)
                .ConfigureAwait(false);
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
                "ExtractWorkerFailed {Trigger} {DurationMs}",
                trigger,
                duration.TotalMilliseconds);
        }
    }
}