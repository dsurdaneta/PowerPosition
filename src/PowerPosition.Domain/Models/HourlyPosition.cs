namespace PowerPosition.Domain.Models;

public sealed record HourlyPosition(int Period, string LocalTime, double Volume);