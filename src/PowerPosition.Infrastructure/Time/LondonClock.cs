using PowerPosition.Application.Ports;

namespace PowerPosition.Infrastructure.Time;

public sealed class LondonClock : ILondonClock
{
    private static readonly TimeZoneInfo LondonTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private readonly TimeProvider _timeProvider;

    public LondonClock(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public DateTime GetLondonDate()
    {
        var londonDate = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), LondonTimeZone).Date;
        return DateTime.SpecifyKind(londonDate, DateTimeKind.Unspecified);
    }
}