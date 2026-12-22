using PowerPosition.Infrastructure.Time;
using Xunit;

namespace PowerPosition.Infrastructure.Tests;

public sealed class LondonClockTests
{
    [Theory]
    [InlineData(2025, 1, 15, 23, 30, 2025, 1, 15)]
    [InlineData(2025, 7, 14, 23, 30, 2025, 7, 15)]
    [InlineData(2025, 3, 30, 0, 30, 2025, 3, 30)]
    [InlineData(2025, 10, 26, 1, 30, 2025, 10, 26)]
    public void GetLondonDate_ConvertsUtcInstantAndReturnsUnspecifiedDate(
        int utcYear,
        int utcMonth,
        int utcDay,
        int utcHour,
        int utcMinute,
        int expectedYear,
        int expectedMonth,
        int expectedDay)
    {
        var instant = new DateTimeOffset(utcYear, utcMonth, utcDay, utcHour, utcMinute, 0, TimeSpan.Zero);
        var clock = new LondonClock(new FixedTimeProvider(instant));

        var result = clock.GetLondonDate();

        Assert.Equal(new DateTime(expectedYear, expectedMonth, expectedDay), result);
        Assert.Equal(DateTimeKind.Unspecified, result.Kind);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}