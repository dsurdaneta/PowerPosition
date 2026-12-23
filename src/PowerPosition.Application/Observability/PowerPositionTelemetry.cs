using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PowerPosition.Application.Observability;

public static class PowerPositionTelemetry
{
    public const string InstrumentationName = "PowerPosition";
    public const string ExtractActivityName = "power-position.extract";
    public const string ProviderActivityName = "power-position.provider.get-trades";
    public const string AggregateActivityName = "power-position.aggregate";
    public const string CsvWriteActivityName = "power-position.csv.write";
    public const string CacheLookupActivityName = "power-position.cache.lookup";
    public const string StartupTrigger = "startup";
    public const string TimerTrigger = "timer";
    public const string ExtractIdTag = "ExtractId";
    public const string TradeDateTag = "TradeDate";
    public const string TriggerTag = "Trigger";
    public const string FailureKindTag = "failure_kind";
    public const string ExceptionTypeTag = "error.type";
    public const string CacheResultTag = "cache_result";
    public const string CacheHitValue = "hit";
    public const string CacheMissValue = "miss";
    public const string CacheBypassValue = "bypass";
    public const string ProviderFailureKind = "provider";
    public const string DataFailureKind = "data";
    public const string IoFailureKind = "io";
    public const string CancelledFailureKind = "cancelled";
    public const string UnexpectedFailureKind = "unexpected";
    public const string TradeCountTag = "trade.count";
    public const string PositionCountTag = "position.count";

    private const string ExtractsCompletedInstrumentName = "power_position.extracts.completed";
    private const string ExtractsFailedInstrumentName = "power_position.extracts.failed";
    private const string ExtractDurationInstrumentName = "power_position.extract.duration";
    private const string CsvRowsInstrumentName = "power_position.csv.rows";
    private const string CsvWriteDurationInstrumentName = "power_position.csv.write.duration";
    private const string ProviderDurationInstrumentName = "power_position.provider.duration";
    private const string ProviderCallsInstrumentName = "power_position.provider.calls";
    private const string CacheHitsInstrumentName = "power_position.cache.hits";
    private const string CacheMissesInstrumentName = "power_position.cache.misses";
    private const string TriggerDimensionName = "trigger";

    private static readonly Meter Meter = new(InstrumentationName);

    public static readonly ActivitySource ActivitySource = new(InstrumentationName);
    public static readonly Counter<long> ExtractsCompleted = Meter.CreateCounter<long>(ExtractsCompletedInstrumentName);
    public static readonly Counter<long> ExtractsFailed = Meter.CreateCounter<long>(ExtractsFailedInstrumentName);
    public static readonly Histogram<double> ExtractDuration = Meter.CreateHistogram<double>(ExtractDurationInstrumentName);
    public static readonly Counter<long> CsvRows = Meter.CreateCounter<long>(CsvRowsInstrumentName);
    public static readonly Histogram<double> CsvWriteDuration = Meter.CreateHistogram<double>(CsvWriteDurationInstrumentName);
    public static readonly Histogram<double> ProviderDuration = Meter.CreateHistogram<double>(ProviderDurationInstrumentName);
    public static readonly Counter<long> ProviderCalls = Meter.CreateCounter<long>(ProviderCallsInstrumentName);
    public static readonly Counter<long> CacheHits = Meter.CreateCounter<long>(CacheHitsInstrumentName);
    public static readonly Counter<long> CacheMisses = Meter.CreateCounter<long>(CacheMissesInstrumentName);

    public static void RecordExtractCompleted(string trigger, double durationMilliseconds)
    {
        ExtractsCompleted.Add(1, new KeyValuePair<string, object?>(TriggerDimensionName, trigger));
        ExtractDuration.Record(durationMilliseconds, new KeyValuePair<string, object?>(TriggerDimensionName, trigger));
    }

    public static void RecordExtractFailed(string trigger, string failureKind, double durationMilliseconds)
    {
        ExtractsFailed.Add(1,
            new KeyValuePair<string, object?>(TriggerDimensionName, trigger),
            new KeyValuePair<string, object?>(FailureKindTag, failureKind));
        ExtractDuration.Record(durationMilliseconds,
            new KeyValuePair<string, object?>(TriggerDimensionName, trigger),
            new KeyValuePair<string, object?>(FailureKindTag, failureKind));
    }

    public static void RecordOperationFailure(Activity? activity, Exception exception)
    {
        var exceptionType = exception.GetType().Name;
        activity?.SetTag(ExceptionTypeTag, exceptionType);
        activity?.SetStatus(ActivityStatusCode.Error, exceptionType);
    }
}