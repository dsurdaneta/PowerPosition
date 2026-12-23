namespace PowerPosition.ConsoleApp.Configuration;

public class PowerPositionOptions
{
    public const string SectionName = "PowerPosition";
    public const int DefaultIntervalMinutes = 5;
    public const int MinimumIntervalMinutes = 1;
    public const string DefaultOutputFolder = "./output";

    public string OutputFolder { get; set; } = DefaultOutputFolder;

    public int IntervalMinutes { get; set; } = DefaultIntervalMinutes;
}