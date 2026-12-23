namespace PowerPosition.Application.Handlers;

public enum ExtractFailureKind
{
    Unexpected = 0,
    Provider,
    Data,
    Io,
    Cancelled,
}