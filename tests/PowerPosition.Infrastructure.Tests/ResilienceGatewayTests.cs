using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Axpo;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Paramore.Fences.Timeout;
using PowerPosition.Application.Ports;
using PowerPosition.Infrastructure;
using PowerPosition.Infrastructure.PowerService;
using Xunit;

namespace PowerPosition.Infrastructure.Tests;

public class ResilienceGatewayTests
{
    private const int MaximumRetryAttempts = 2;
    private const int TotalAttempts = MaximumRetryAttempts + 1;
    private const double SensitiveTradeVolume = 987654.321;
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task GetTradesAsync_RetriesTransientProviderFailureWithinBound()
    {
        var timeProvider = CreateTimeProvider();
        var providerException = CreatePowerServiceException();
        var callCount = 0;
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(_ => Interlocked.Increment(ref callCount) == 1
                ? Task.FromException<IEnumerable<PowerTrade>>(providerException)
                : Task.FromResult<IEnumerable<PowerTrade>>([]));
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var result = await CompleteWithAdvancingTimeAsync(
            gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None),
            timeProvider);

        Assert.Empty(result);
        Assert.Equal(2, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_StopsAfterRetryLimitForTransientProviderFailure()
    {
        var timeProvider = CreateTimeProvider();
        var providerException = CreatePowerServiceException();
        var callCount = 0;
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromException<IEnumerable<PowerTrade>>(providerException);
            });
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();
        var resultTask = gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await CompleteWithAdvancingTimeAsync(resultTask, timeProvider));

        Assert.IsType<PowerServiceException>(exception.InnerException);
        Assert.Equal(TotalAttempts, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_DoesNotRetryInvalidData()
    {
        var timeProvider = CreateTimeProvider();
        var callCount = 0;
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromResult<IEnumerable<PowerTrade>>(null!);
            });
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None));

        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_DoesNotRetryNonTransientProviderFailure()
    {
        var timeProvider = CreateTimeProvider();
        var providerException = new ArgumentException("Invalid provider configuration.");
        var callCount = 0;
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref callCount);
                return Task.FromException<IEnumerable<PowerTrade>>(providerException);
            });
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None));

        Assert.Same(providerException, exception.InnerException);
        Assert.Equal(1, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_DoesNotRetryCallerCancellation()
    {
        var timeProvider = CreateTimeProvider();
        var powerService = Substitute.For<IPowerService>();
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            gateway.GetTradesAsync(new DateTime(2025, 1, 14), cancellationSource.Token));

        _ = powerService.DidNotReceive().GetTradesAsync(Arg.Any<DateTime>());
    }

    [Fact]
    public async Task GetTradesAsync_TimeoutIsBoundedAndRetried()
    {
        var timeProvider = CreateTimeProvider();
        var callCount = 0;
        var firstCallStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingProviderCall = new TaskCompletionSource<IEnumerable<PowerTrade>>(
            TaskCreationOptions.RunContinuationsAsynchronously).Task;
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(_ =>
            {
                Interlocked.Increment(ref callCount);
                firstCallStarted.TrySetResult();
                return pendingProviderCall;
            });
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();
        var resultTask = gateway.GetTradesAsync(new DateTime(2025, 1, 14), CancellationToken.None);
        await firstCallStarted.Task.WaitAsync(TestTimeout);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await CompleteWithAdvancingTimeAsync(resultTask, timeProvider));

        Assert.IsType<TimeoutRejectedException>(exception.InnerException);
        Assert.Contains("2025-01-14", exception.Message);
        Assert.Equal(TotalAttempts, callCount);
    }

    [Fact]
    public async Task GetTradesAsync_LogsAttemptAndFinalOutcomeWithoutTradeVolumes()
    {
        var timeProvider = CreateTimeProvider();
        var tradeDate = new DateTime(2025, 1, 14);
        var trade = PowerTrade.Create(tradeDate, 1);
        trade.Periods[0].SetVolume(SensitiveTradeVolume);
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(Task.FromResult<IEnumerable<PowerTrade>>([trade]));
        var logger = Substitute.For<ILogger<AxpoPowerTradeGateway>>();
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider, logger);
        var gateway = serviceProvider.GetRequiredService<AxpoPowerTradeGateway>();

        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        var messages = logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call => call.GetArguments()[2]?.ToString() ?? string.Empty)
            .ToArray();
        Assert.Contains(messages, message => message.Contains("Power service attempt", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("Power service returned", StringComparison.Ordinal));
        Assert.DoesNotContain(
            messages,
            message => message.Contains(SensitiveTradeVolume.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddPowerPositionInfrastructure_RegistersCachedGatewayWithBoundedMemoryCache()
    {
        var timeProvider = TimeProvider.System;
        var londonTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
        var tradeDate = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), londonTimeZone).Date.AddDays(-1);
        var powerService = Substitute.For<IPowerService>();
        powerService.GetTradesAsync(Arg.Any<DateTime>())
            .Returns(Task.FromResult<IEnumerable<PowerTrade>>([]));
        using var serviceProvider = CreateServiceProvider(powerService, timeProvider);
        var gateway = serviceProvider.GetRequiredService<IPowerTradeGateway>();
        var cacheOptions = serviceProvider.GetRequiredService<IOptions<MemoryCacheOptions>>().Value;

        Assert.IsType<CachedPowerTradeGateway>(gateway);
        Assert.Equal(365L, cacheOptions.SizeLimit);

        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);
        await gateway.GetTradesAsync(tradeDate, CancellationToken.None);

        _ = powerService.Received(1).GetTradesAsync(tradeDate);
    }

    private static ServiceProvider CreateServiceProvider(
        IPowerService powerService,
        TimeProvider timeProvider,
        ILogger<AxpoPowerTradeGateway>? logger = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(timeProvider);
        services.AddPowerPositionInfrastructure();
        services.AddSingleton(powerService);
        if (logger is not null)
        {
            services.AddSingleton<ILogger<AxpoPowerTradeGateway>>(logger);
        }

        return services.BuildServiceProvider();
    }

    private static FakeTimeProvider CreateTimeProvider() =>
        new(new DateTimeOffset(2025, 1, 15, 12, 0, 0, TimeSpan.Zero));

    private static async Task<TValue> CompleteWithAdvancingTimeAsync<TValue>(
        Task<TValue> task,
        FakeTimeProvider timeProvider)
    {
        using var timeoutCancellationSource = new CancellationTokenSource(TestTimeout);
        while (!task.IsCompleted)
        {
            timeoutCancellationSource.Token.ThrowIfCancellationRequested();
            timeProvider.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Yield();
        }

        return await task.ConfigureAwait(false);
    }

    private static Exception CreatePowerServiceException()
    {
        var exceptionType = typeof(IPowerService).Assembly.GetType("Axpo.PowerServiceException", throwOnError: true);
        return (Exception)RuntimeHelpers.GetUninitializedObject(exceptionType!);
    }
}