namespace PowerPosition.Domain.Models;

public record PowerPositionExtract(
    DateTimeOffset ExtractTime,
    IReadOnlyList<HourlyPosition> Positions);