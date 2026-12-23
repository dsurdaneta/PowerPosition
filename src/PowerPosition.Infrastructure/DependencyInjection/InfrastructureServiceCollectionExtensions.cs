using Axpo;
using AxpoPowerService = Axpo.PowerService;
using Microsoft.Extensions.DependencyInjection;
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

        services.AddSingleton<IPowerService, AxpoPowerService>();
        services.AddSingleton<ILondonClock, LondonClock>();
        services.AddSingleton<IPowerTradeGateway, AxpoPowerTradeGateway>();
        services.AddSingleton<ICsvPositionWriter, CsvPositionWriter>();

        return services;
    }
}