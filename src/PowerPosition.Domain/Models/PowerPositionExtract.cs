namespace PowerPosition.Domain.Models;

public sealed record PowerPositionExtract(
    DateTimeOffset ExtractTime,
    IReadOnlyList<HourlyPosition> Positions);