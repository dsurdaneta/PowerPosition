namespace PowerPosition.Domain.Aggregation;

public sealed class PowerPositionDataException : Exception
{
    public PowerPositionDataException(string message)
        : base(message)
    {
    }
}