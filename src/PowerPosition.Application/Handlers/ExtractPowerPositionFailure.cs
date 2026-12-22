namespace PowerPosition.Application.Handlers;

public record ExtractPowerPositionFailure(
    Guid ExtractId,
    ExtractFailureKind FailureKind,
    Exception Exception);