namespace PowerPosition.Application.Handlers;

public sealed record ExtractPowerPositionFailure(
    Guid ExtractId,
    ExtractFailureKind FailureKind,
    Exception Exception);