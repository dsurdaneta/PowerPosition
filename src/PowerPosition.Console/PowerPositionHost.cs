using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PowerPosition.Application.Handlers;
using PowerPosition.ConsoleApp.Configuration;
using PowerPosition.ConsoleApp.Scheduling;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Infrastructure;

namespace PowerPosition.ConsoleApp;

public static class PowerPositionHost
{
    private const string OutputFolderSwitch = "--output";
    private const string IntervalMinutesSwitch = "--interval";

    public static IHost CreateHost(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Configuration.AddCommandLine(
            args,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [OutputFolderSwitch] = $"{PowerPositionOptions.SectionName}:{nameof(PowerPositionOptions.OutputFolder)}",
                [IntervalMinutesSwitch] = $"{PowerPositionOptions.SectionName}:{nameof(PowerPositionOptions.IntervalMinutes)}"
            });

        builder.Services
            .AddOptions<PowerPositionOptions>()
            .Bind(builder.Configuration.GetSection(PowerPositionOptions.SectionName))
            .Validate(
                options => options.IntervalMinutes >= PowerPositionOptions.MinimumIntervalMinutes,
                $"{nameof(PowerPositionOptions.IntervalMinutes)} must be greater than zero.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.OutputFolder),
                $"{nameof(PowerPositionOptions.OutputFolder)} must not be empty.")
            .ValidateOnStart();

        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddPowerPositionInfrastructure();
        builder.Services.AddSingleton<IPowerPositionAggregator, PowerPositionAggregator>();
        builder.Services.AddTransient<ExtractPowerPositionHandler>();
        builder.Services.AddHostedService<PowerPositionWorker>();

        return builder.Build();
    }
}