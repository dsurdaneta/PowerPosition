using System.Diagnostics.Metrics;
using PowerPosition.Application.Observability;
using PowerPosition.Infrastructure.Csv;
using PowerPosition.Infrastructure.PowerService;

namespace PowerPosition.Infrastructure.Observability;

[Obsolete("Use InfrastructureTelemetryConstants and TelemetryCommon instead.")]
public static class PowerPositionInfrastructureTelemetry
{
    public const string InstrumentationName = TelemetryCommon.InstrumentationName;
    public const string ProviderActivityName = InfrastructureTelemetryConstants.ProviderActivityName;
    public const string CsvWriteActivityName = InfrastructureTelemetryConstants.CsvWriteActivityName;
    public const string CacheLookupActivityName = InfrastructureTelemetryConstants.CacheLookupActivityName;
    public const string TradeDateTag = TelemetryCommon.TradeDateTag;
    public const string FailureKindTag = TelemetryCommon.FailureKindTag;
    public const string ExceptionTypeTag = TelemetryCommon.ExceptionTypeTag;
    public const string CacheResultTag = InfrastructureTelemetryConstants.CacheResultTag;
    public const string CacheHitValue = InfrastructureTelemetryConstants.CacheHitValue;
    public const string CacheMissValue = InfrastructureTelemetryConstants.CacheMissValue;
    public const string CacheBypassValue = InfrastructureTelemetryConstants.CacheBypassValue;
    public const string ProviderFailureKind = TelemetryCommon.ProviderFailureKind;
    public const string DataFailureKind = TelemetryCommon.DataFailureKind;
    public const string CancelledFailureKind = TelemetryCommon.CancelledFailureKind;
    public const string TradeCountTag = InfrastructureTelemetryConstants.TradeCountTag;
    public const string PositionCountTag = InfrastructureTelemetryConstants.PositionCountTag;

    public static readonly System.Diagnostics.ActivitySource ActivitySource = TelemetryCommon.ActivitySource;
    public static readonly Counter<long> CsvRows = CsvPositionWriter.CsvRows;
    public static readonly Histogram<double> CsvWriteDuration = CsvPositionWriter.CsvWriteDuration;
    public static readonly Histogram<double> ProviderDuration = AxpoPowerTradeGateway.ProviderDuration;
    public static readonly Counter<long> ProviderCalls = AxpoPowerTradeGateway.ProviderCalls;
    public static readonly Counter<long> CacheHits = CachedPowerTradeGateway.CacheHits;
    public static readonly Counter<long> CacheMisses = CachedPowerTradeGateway.CacheMisses;

    public static void RecordOperationFailure(System.Diagnostics.Activity? activity, Exception exception)
        => TelemetryCommon.RecordOperationFailure(activity, exception);
}