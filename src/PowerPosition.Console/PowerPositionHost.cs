using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PowerPosition.Application.Handlers;
using PowerPosition.Application.Observability;
using PowerPosition.ConsoleApp.Configuration;
using PowerPosition.ConsoleApp.Scheduling;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Infrastructure;

namespace PowerPosition.ConsoleApp;

public static class PowerPositionHost
{
    private const string OutputFolderSwitch = "--output";
    private const string IntervalMinutesSwitch = "--interval";
    private const string OtlpEndpointConfigurationKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtelServiceNameConfigurationKey = "OTEL_SERVICE_NAME";
    private const string DefaultServiceName = "power-position";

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

        var otlpEndpointConfigured = !string.IsNullOrWhiteSpace(
            builder.Configuration[OtlpEndpointConfigurationKey]);
        var serviceName = builder.Configuration[OtelServiceNameConfigurationKey] ?? DefaultServiceName;

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing.AddSource(PowerPositionTelemetry.InstrumentationName);
                tracing.AddConsoleExporter();
                if (otlpEndpointConfigured)
                {
                    tracing.AddOtlpExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddMeter(PowerPositionTelemetry.InstrumentationName);
                metrics.AddConsoleExporter();
                if (otlpEndpointConfigured)
                {
                    metrics.AddOtlpExporter();
                }
            });

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeScopes = true;
            logging.AddConsoleExporter();
            if (otlpEndpointConfigured)
            {
                logging.AddOtlpExporter();
            }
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