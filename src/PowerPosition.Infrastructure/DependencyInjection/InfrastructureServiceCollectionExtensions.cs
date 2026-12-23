using Axpo;
using AxpoPowerService = Axpo.PowerService;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Fences;
using Paramore.Fences.Retry;
using Paramore.Fences.Timeout;
using PowerPosition.Application.Ports;
using PowerPosition.Infrastructure.Csv;
using PowerPosition.Infrastructure.PowerService;
using PowerPosition.Infrastructure.Time;

namespace PowerPosition.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddPowerPositionInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddMemoryCache(options => options.SizeLimit = PowerTradeGatewayDefaults.MaximumCacheEntries);
        services.AddResiliencePipeline(
            PowerTradeGatewayDefaults.ResiliencePipelineName,
            (builder, context) =>
            {
                builder.TimeProvider = context.ServiceProvider.GetRequiredService<TimeProvider>();
                builder.AddRetry(new RetryStrategyOptions
                {
                    MaxRetryAttempts = PowerTradeGatewayDefaults.MaximumRetryAttempts,
                    Delay = TimeSpan.FromMilliseconds(PowerTradeGatewayDefaults.RetryBaseDelayMilliseconds),
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = false,
                    ShouldHandle = new PredicateBuilder()
                        .Handle<InvalidOperationException>(exception =>
                            exception.InnerException is Axpo.PowerServiceException)
                        .Handle<TimeoutRejectedException>()
                });
                builder.AddTimeout(TimeSpan.FromSeconds(PowerTradeGatewayDefaults.ProviderTimeoutSeconds));
            });

        services.AddSingleton<IPowerService, AxpoPowerService>();
        services.AddSingleton<ILondonClock, LondonClock>();
        services.AddSingleton<AxpoPowerTradeGateway>();
        services.AddSingleton<CachedPowerTradeGateway>(serviceProvider =>
            new CachedPowerTradeGateway(
                serviceProvider.GetRequiredService<AxpoPowerTradeGateway>(),
                serviceProvider.GetRequiredService<IMemoryCache>(),
                serviceProvider.GetRequiredService<TimeProvider>(),
                serviceProvider.GetRequiredService<ILogger<CachedPowerTradeGateway>>()));
        services.AddSingleton<IPowerTradeGateway>(serviceProvider =>
            serviceProvider.GetRequiredService<CachedPowerTradeGateway>());
        services.AddSingleton<ICsvPositionWriter, CsvPositionWriter>();

        return services;
    }
}