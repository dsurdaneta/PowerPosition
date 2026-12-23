using System.Globalization;
using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;

namespace PowerPosition.Infrastructure.PowerService;

public class CachedPowerTradeGateway : IPowerTradeGateway
{
    private static readonly TimeZoneInfo LondonTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById(PowerTradeGatewayDefaults.LondonTimeZoneId);

    private readonly IPowerTradeGateway _innerGateway;
    private readonly IMemoryCache _memoryCache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CachedPowerTradeGateway> _logger;

    public CachedPowerTradeGateway(
        IPowerTradeGateway innerGateway,
        IMemoryCache memoryCache,
        TimeProvider timeProvider,
        ILogger<CachedPowerTradeGateway> logger)
    {
        ArgumentNullException.ThrowIfNull(innerGateway);
        ArgumentNullException.ThrowIfNull(memoryCache);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _innerGateway = innerGateway;
        _memoryCache = memoryCache;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesAsync(
        DateTime tradeDate,
        CancellationToken cancellationToken)
    {
        using var activity = PowerPositionTelemetry.ActivitySource.StartActivity(
            PowerPositionTelemetry.CacheLookupActivityName,
            ActivityKind.Internal);
        activity?.SetTag(PowerPositionTelemetry.TradeDateTag, tradeDate.Date);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var currentUtcTime = _timeProvider.GetUtcNow();
            var londonDate = GetLondonDate(currentUtcTime);
            if (tradeDate.Date >= londonDate)
            {
                activity?.SetTag(PowerPositionTelemetry.CacheResultTag, PowerPositionTelemetry.CacheBypassValue);
                _logger.LogInformation("CacheBypass {TradeDate}", tradeDate.Date);
                return await _innerGateway.GetTradesAsync(tradeDate, cancellationToken).ConfigureAwait(false);
            }

            var cacheKey = CreateCacheKey(tradeDate);
            if (_memoryCache.TryGetValue(cacheKey, out IReadOnlyCollection<PowerTradeSnapshot>? cachedTrades) &&
                cachedTrades is not null)
            {
                activity?.SetTag(PowerPositionTelemetry.CacheResultTag, PowerPositionTelemetry.CacheHitValue);
                PowerPositionTelemetry.CacheHits.Add(1);
                _logger.LogInformation("CacheLookup {TradeDate} {Hit}", tradeDate.Date, true);
                return cachedTrades;
            }

            activity?.SetTag(PowerPositionTelemetry.CacheResultTag, PowerPositionTelemetry.CacheMissValue);
            PowerPositionTelemetry.CacheMisses.Add(1);
            _logger.LogInformation("CacheLookup {TradeDate} {Hit}", tradeDate.Date, false);
            var trades = await _innerGateway.GetTradesAsync(tradeDate, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (trades is null)
            {
                throw new InvalidDataException(
                    $"Power-trade gateway returned null data for {tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat, CultureInfo.InvariantCulture)}.");
            }

            var completedUtcTime = _timeProvider.GetUtcNow();
            var completedLondonDate = GetLondonDate(completedUtcTime);
            if (tradeDate.Date >= completedLondonDate)
            {
                return trades;
            }

            var absoluteExpiration = GetNextLondonMidnight(completedUtcTime);
            if (absoluteExpiration <= completedUtcTime)
            {
                return trades;
            }

            cancellationToken.ThrowIfCancellationRequested();
            _memoryCache.Set(
                cacheKey,
                trades,
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpiration = absoluteExpiration,
                    Size = PowerTradeGatewayDefaults.CacheEntrySize
                });

            return trades;
        }
        catch (OperationCanceledException)
        {
            activity?.SetTag(PowerPositionTelemetry.FailureKindTag, PowerPositionTelemetry.CancelledFailureKind);
            throw;
        }
        catch (Exception exception)
        {
            PowerPositionTelemetry.RecordOperationFailure(activity, exception);
            throw;
        }
    }

    private static DateTime GetLondonDate(DateTimeOffset utcTime) =>
        TimeZoneInfo.ConvertTime(utcTime, LondonTimeZone).Date;

    private static DateTimeOffset GetNextLondonMidnight(DateTimeOffset utcTime)
    {
        var nextLondonMidnight = DateTime.SpecifyKind(
            GetLondonDate(utcTime).AddDays(PowerTradeGatewayDefaults.LondonMidnightDayOffset),
            DateTimeKind.Unspecified);
        var utcMidnight = TimeZoneInfo.ConvertTimeToUtc(nextLondonMidnight, LondonTimeZone);
        return new DateTimeOffset(utcMidnight);
    }

    private static string CreateCacheKey(DateTime tradeDate) =>
        $"{PowerTradeGatewayDefaults.CacheKeyPrefix}{tradeDate.ToString(PowerTradeGatewayDefaults.TradeDateFormat, CultureInfo.InvariantCulture)}";
}