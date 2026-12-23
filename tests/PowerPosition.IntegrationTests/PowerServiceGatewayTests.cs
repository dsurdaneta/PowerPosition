using System.Reflection;
using Axpo;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PowerPosition.Infrastructure;
using PowerPosition.Infrastructure.PowerService;
using Xunit;

namespace PowerPosition.IntegrationTests;

public class PowerServiceGatewayTests
{
    [Fact]
    public async Task GetTradesAsync_UsesSuppliedPowerServiceForKnownTradeDate()
    {
        var tradeDate = new DateTime(2015, 4, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var trade = PowerTrade.Create(tradeDate, 24);
        Array.Reverse(trade.Periods);
        var service = new StubPowerService(_ => Task.FromResult<IEnumerable<PowerTrade>>([trade]));
        using var serviceProvider = CreateServiceProvider(service);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var result = await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        Assert.Equal([tradeDate], service.RequestedDates);
        Assert.Equal(DateTimeKind.Unspecified, service.RequestedDates[0].Kind);
        var snapshot = Assert.Single(result);
        Assert.Equal(trade.Date, snapshot.TradeDate);
        Assert.Equal(trade.Periods.Select(period => period.Period), snapshot.Periods.Select(period => period.Period));
        Assert.Equal(trade.Periods.Select(period => period.Volume), snapshot.Periods.Select(period => period.Volume));
    }

    [Fact]
    public async Task GetTradesAsync_RejectsNullTradeCollection()
    {
        var tradeDate = new DateTime(2015, 4, 1);
        var service = new StubPowerService(_ => Task.FromResult<IEnumerable<PowerTrade>>(null!));
        var logger = Substitute.For<ILogger<AxpoPowerTradeGateway>>();
        using var serviceProvider = CreateServiceProvider(service, logger);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));

        AssertInvalidDataWasLogged(logger, exception);
    }

    [Fact]
    public async Task GetTradesAsync_RejectsNullTradeAndLogsInvalidData()
    {
        var tradeDate = new DateTime(2015, 4, 1);
        var service = new StubPowerService(_ => Task.FromResult<IEnumerable<PowerTrade>>([null!]));
        var logger = Substitute.For<ILogger<AxpoPowerTradeGateway>>();
        using var serviceProvider = CreateServiceProvider(service, logger);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));

        AssertInvalidDataWasLogged(logger, exception);
    }

    [Fact]
    public async Task GetTradesAsync_RejectsNullPeriodArray()
    {
        var tradeDate = new DateTime(2015, 4, 1);
        var trade = PowerTrade.Create(tradeDate, 24);
        var periodsField = typeof(PowerTrade).GetField("<Periods>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(periodsField);
        periodsField.SetValue(trade, null);
        var service = new StubPowerService(_ => Task.FromResult<IEnumerable<PowerTrade>>([trade]));
        var logger = Substitute.For<ILogger<AxpoPowerTradeGateway>>();
        using var serviceProvider = CreateServiceProvider(service, logger);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));

        AssertInvalidDataWasLogged(logger, exception);
    }

    [Fact]
    public async Task GetTradesAsync_AddsGatewayContextToProviderException()
    {
        var tradeDate = new DateTime(2015, 4, 1);
        var providerException = new InvalidOperationException("provider failure");
        var service = new StubPowerService(_ => Task.FromException<IEnumerable<PowerTrade>>(providerException));
        using var serviceProvider = CreateServiceProvider(service);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gateway.GetTradesAsync(tradeDate, CancellationToken.None));

        Assert.Contains("2015-04-01", exception.Message);
        Assert.Same(providerException, exception.InnerException);
    }

    [Fact]
    public async Task GetTradesAsync_DoesNotCallProviderWhenAlreadyCancelled()
    {
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        var service = new StubPowerService(_ => Task.FromResult<IEnumerable<PowerTrade>>([]));
        using var serviceProvider = CreateServiceProvider(service);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gateway.GetTradesAsync(new DateTime(2015, 4, 1), cancellationSource.Token));

        Assert.Empty(service.RequestedDates);
    }

    private static ServiceProvider CreateServiceProvider(
        IPowerService service,
        ILogger<AxpoPowerTradeGateway>? logger = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddPowerPositionInfrastructure();
        services.AddSingleton(service);
        services.AddSingleton<ILogger<AxpoPowerTradeGateway>>(
            logger ?? NullLogger<AxpoPowerTradeGateway>.Instance);
        return services.BuildServiceProvider();
    }

    private static void AssertInvalidDataWasLogged(
        ILogger<AxpoPowerTradeGateway> logger,
        InvalidDataException exception)
    {
        Assert.Contains(logger.ReceivedCalls(), call =>
        {
            if (call.GetMethodInfo().Name != nameof(ILogger.Log))
                return false;

            var arguments = call.GetArguments();
            return arguments[0] is LogLevel.Error && ReferenceEquals(arguments[3], exception);
        });
    }

    private class StubPowerService(Func<DateTime, Task<IEnumerable<PowerTrade>>> getTradesAsync) : IPowerService
    {
        public List<DateTime> RequestedDates { get; } = [];

        public IEnumerable<PowerTrade> GetTrades(DateTime date) =>
            getTradesAsync(date).GetAwaiter().GetResult();

        public Task<IEnumerable<PowerTrade>> GetTradesAsync(DateTime date)
        {
            RequestedDates.Add(date);
            return getTradesAsync(date);
        }
    }
}