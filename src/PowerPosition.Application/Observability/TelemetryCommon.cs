using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PowerPosition.Application.Observability;

public static class TelemetryCommon
{
    public const string InstrumentationName = "PowerPosition";
    public const string TradeDateTag = "TradeDate";
    public const string FailureKindTag = "failure_kind";
    public const string ExceptionTypeTag = "error.type";
    public const string ProviderFailureKind = "provider";
    public const string DataFailureKind = "data";
    public const string CancelledFailureKind = "cancelled";

    public static readonly ActivitySource ActivitySource = new(InstrumentationName);
    public static readonly Meter Meter = new(InstrumentationName);

    public static void RecordOperationFailure(Activity? activity, Exception exception)
    {
        var exceptionType = exception.GetType().Name;
        activity?.SetTag(ExceptionTypeTag, exceptionType);
        activity?.SetStatus(ActivityStatusCode.Error, exceptionType);
    }
}