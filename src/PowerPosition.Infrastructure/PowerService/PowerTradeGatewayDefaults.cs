namespace PowerPosition.Infrastructure.PowerService;

internal static class PowerTradeGatewayDefaults
{
    public const string ResiliencePipelineName = "power-trade-gateway";
    public const string CacheKeyPrefix = "power-trades:";
    public const string TradeDateFormat = "yyyy-MM-dd";
    public const string LondonTimeZoneId = "Europe/London";
    public const int LondonMidnightDayOffset = 1;
    public const int MaximumCacheEntries = 365;
    public const int CacheEntrySize = 1;
    public const int MaximumRetryAttempts = 2;
    public const int RetryBaseDelayMilliseconds = 100;
    public const int ProviderTimeoutSeconds = 10;
}