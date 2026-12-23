namespace PowerPosition.Infrastructure.Observability;

public static class InfrastructureTelemetryConstants
{
    public const string ProviderActivityName = "power-position.provider.get-trades";
    public const string CsvWriteActivityName = "power-position.csv.write";
    public const string CacheLookupActivityName = "power-position.cache.lookup";
    public const string CacheResultTag = "cache_result";
    public const string CacheHitValue = "hit";
    public const string CacheMissValue = "miss";
    public const string CacheBypassValue = "bypass";
    public const string TradeCountTag = "trade.count";
    public const string PositionCountTag = "position.count";
    public const string CsvRowsInstrumentName = "power_position.csv.rows";
    public const string CsvWriteDurationInstrumentName = "power_position.csv.write.duration";
    public const string ProviderDurationInstrumentName = "power_position.provider.duration";
    public const string ProviderCallsInstrumentName = "power_position.provider.calls";
    public const string CacheHitsInstrumentName = "power_position.cache.hits";
    public const string CacheMissesInstrumentName = "power_position.cache.misses";
}