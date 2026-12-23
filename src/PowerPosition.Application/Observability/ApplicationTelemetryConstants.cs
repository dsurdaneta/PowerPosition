namespace PowerPosition.Application.Observability;

public static class ApplicationTelemetryConstants
{
    public const string ExtractActivityName = "power-position.extract";
    public const string AggregateActivityName = "power-position.aggregate";
    public const string StartupTrigger = "startup";
    public const string TimerTrigger = "timer";
    public const string ExtractIdTag = "ExtractId";
    public const string TriggerTag = "Trigger";
    public const string IoFailureKind = "io";
    public const string UnexpectedFailureKind = "unexpected";
    public const string ExtractsCompletedInstrumentName = "power_position.extracts.completed";
    public const string ExtractsFailedInstrumentName = "power_position.extracts.failed";
    public const string ExtractDurationInstrumentName = "power_position.extract.duration";
    public const string TriggerDimensionName = "trigger";
}