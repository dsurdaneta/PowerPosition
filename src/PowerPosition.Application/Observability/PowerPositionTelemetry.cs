using System.Diagnostics.Metrics;
using PowerPosition.Application.Handlers;

namespace PowerPosition.Application.Observability;

[Obsolete("Use ApplicationTelemetryConstants and TelemetryCommon instead.")]
public static class PowerPositionTelemetry
{
    public const string InstrumentationName = TelemetryCommon.InstrumentationName;
    public const string ExtractActivityName = ApplicationTelemetryConstants.ExtractActivityName;
    public const string AggregateActivityName = ApplicationTelemetryConstants.AggregateActivityName;
    public const string StartupTrigger = ApplicationTelemetryConstants.StartupTrigger;
    public const string TimerTrigger = ApplicationTelemetryConstants.TimerTrigger;
    public const string ExtractIdTag = ApplicationTelemetryConstants.ExtractIdTag;
    public const string TradeDateTag = TelemetryCommon.TradeDateTag;
    public const string TriggerTag = ApplicationTelemetryConstants.TriggerTag;
    public const string FailureKindTag = TelemetryCommon.FailureKindTag;
    public const string ExceptionTypeTag = TelemetryCommon.ExceptionTypeTag;
    public const string ProviderFailureKind = TelemetryCommon.ProviderFailureKind;
    public const string DataFailureKind = TelemetryCommon.DataFailureKind;
    public const string IoFailureKind = ApplicationTelemetryConstants.IoFailureKind;
    public const string CancelledFailureKind = TelemetryCommon.CancelledFailureKind;
    public const string UnexpectedFailureKind = ApplicationTelemetryConstants.UnexpectedFailureKind;

    public static readonly System.Diagnostics.ActivitySource ActivitySource = TelemetryCommon.ActivitySource;
    public static readonly Counter<long> ExtractsCompleted = ExtractPowerPositionHandler.ExtractsCompleted;
    public static readonly Counter<long> ExtractsFailed = ExtractPowerPositionHandler.ExtractsFailed;
    public static readonly Histogram<double> ExtractDuration = ExtractPowerPositionHandler.ExtractDuration;

    public static void RecordExtractCompleted(string trigger, double durationMilliseconds)
        => ExtractPowerPositionHandler.RecordExtractCompleted(trigger, durationMilliseconds);

    public static void RecordExtractFailed(string trigger, string failureKind, double durationMilliseconds)
        => ExtractPowerPositionHandler.RecordExtractFailed(trigger, failureKind, durationMilliseconds);

    public static void RecordOperationFailure(System.Diagnostics.Activity? activity, Exception exception)
        => TelemetryCommon.RecordOperationFailure(activity, exception);
}