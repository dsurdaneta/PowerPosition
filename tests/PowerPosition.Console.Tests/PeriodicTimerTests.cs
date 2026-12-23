using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using PowerPosition.Application.Handlers;
using PowerPosition.Application.Ports;
using PowerPosition.ConsoleApp.Configuration;
using PowerPosition.ConsoleApp.Scheduling;
using PowerPosition.Domain.Aggregation;
using PowerPosition.Domain.Models;
using Xunit;

namespace PowerPosition.Console.Tests;

[Collection("PowerPositionObservability")]
public class PeriodicTimerTests
{
    private const int IntervalMinutes = 1;
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(IntervalMinutes);
    private static readonly TimeSpan HalfInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);
    private static readonly IReadOnlyCollection<PowerTradeSnapshot> NoTrades =
        Array.Empty<PowerTradeSnapshot>();

    [Fact]
    public async Task ExecuteAsync_RunsImmediatelyAndContinuesAfterFailure()
    {
        var timeProvider = new FakeTimeProvider();
        var callNumbers = Channel.CreateUnbounded<int>();
        var callCount = 0;
        var gateway = Substitute.For<IPowerTradeGateway>();
        gateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var callNumber = Interlocked.Increment(ref callCount);
                callNumbers.Writer.TryWrite(callNumber);
                return callNumber == 1
                    ? Task.FromException<IReadOnlyCollection<PowerTradeSnapshot>>(
                        new InvalidOperationException("Provider unavailable."))
                    : Task.FromResult(NoTrades);
            });

        using var worker = CreateWorker(gateway, timeProvider);
        await worker.StartAsync(CancellationToken.None);

        Assert.Equal(1, await ReadCallNumberAsync(callNumbers));
        timeProvider.Advance(Interval);
        Assert.Equal(2, await ReadCallNumberAsync(callNumbers));

        await StopWorkerAsync(worker);
    }

    [Fact]
    public async Task ExecuteAsync_DoesNotOverlapAndKeepsPeriodicCadence()
    {
        var timeProvider = new FakeTimeProvider();
        var callNumbers = Channel.CreateUnbounded<int>();
        var secondCall = new TaskCompletionSource<IReadOnlyCollection<PowerTradeSnapshot>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdCall = new TaskCompletionSource<IReadOnlyCollection<PowerTradeSnapshot>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;
        var activeCalls = 0;
        var maximumActiveCalls = 0;
        var gateway = Substitute.For<IPowerTradeGateway>();
        gateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var callNumber = Interlocked.Increment(ref callCount);
                callNumbers.Writer.TryWrite(callNumber);
                var active = Interlocked.Increment(ref activeCalls);
                UpdateMaximum(ref maximumActiveCalls, active);

                return callNumber switch
                {
                    2 => CompleteAfterSignalAsync(secondCall.Task),
                    3 => CompleteAfterSignalAsync(thirdCall.Task),
                    _ => CompleteImmediately()
                };
            });

        using var worker = CreateWorker(gateway, timeProvider);
        await worker.StartAsync(CancellationToken.None);

        Assert.Equal(1, await ReadCallNumberAsync(callNumbers));
        timeProvider.Advance(Interval);
        Assert.Equal(2, await ReadCallNumberAsync(callNumbers));

        timeProvider.Advance(Interval);
        Assert.Equal(2, Volatile.Read(ref callCount));

        secondCall.SetResult(NoTrades);
        Assert.Equal(3, await ReadCallNumberAsync(callNumbers));

        timeProvider.Advance(HalfInterval);
        thirdCall.SetResult(NoTrades);
        Assert.False(callNumbers.Reader.TryRead(out _));

        timeProvider.Advance(HalfInterval);
        Assert.Equal(4, await ReadCallNumberAsync(callNumbers));
        Assert.Equal(1, Volatile.Read(ref maximumActiveCalls));

        await StopWorkerAsync(worker);

        async Task<IReadOnlyCollection<PowerTradeSnapshot>> CompleteAfterSignalAsync(
            Task<IReadOnlyCollection<PowerTradeSnapshot>> result)
        {
            try
            {
                return await result;
            }
            finally
            {
                Interlocked.Decrement(ref activeCalls);
            }
        }

        Task<IReadOnlyCollection<PowerTradeSnapshot>> CompleteImmediately()
        {
            Interlocked.Decrement(ref activeCalls);
            return Task.FromResult(NoTrades);
        }
    }

    [Fact]
    public async Task StopAsync_CancelsActiveExtraction()
    {
        var timeProvider = new FakeTimeProvider();
        var receivedToken = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var gateway = Substitute.For<IPowerTradeGateway>();
        gateway.GetTradesAsync(Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var cancellationToken = call.Arg<CancellationToken>();
                receivedToken.TrySetResult(cancellationToken);
                return new TaskCompletionSource<IReadOnlyCollection<PowerTradeSnapshot>>()
                    .Task
                    .WaitAsync(cancellationToken);
            });

        using var worker = CreateWorker(gateway, timeProvider);
        await worker.StartAsync(CancellationToken.None);
        var extractionToken = await receivedToken.Task.WaitAsync(TestTimeout);

        await StopWorkerAsync(worker);

        Assert.True(extractionToken.IsCancellationRequested);
    }

    private static PowerPositionWorker CreateWorker(
        IPowerTradeGateway gateway,
        TimeProvider timeProvider)
    {
        var londonClock = Substitute.For<ILondonClock>();
        londonClock.GetLondonDate().Returns(new DateTime(2025, 1, 15));

        var aggregator = Substitute.For<IPowerPositionAggregator>();
        aggregator.Aggregate(Arg.Any<IReadOnlyCollection<PowerTradeSnapshot>>())
            .Returns(Array.Empty<HourlyPosition>());

        var writer = Substitute.For<ICsvPositionWriter>();
        writer.WriteAsync(
                Arg.Any<PowerPositionExtract>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("position.csv"));

        var handler = new ExtractPowerPositionHandler(
            londonClock,
            gateway,
            aggregator,
            writer,
            timeProvider,
            NullLogger<ExtractPowerPositionHandler>.Instance);

        return new PowerPositionWorker(
            handler,
            Options.Create(new PowerPositionOptions
            {
                OutputFolder = "output",
                IntervalMinutes = IntervalMinutes
            }),
            timeProvider,
            NullLogger<PowerPositionWorker>.Instance);
    }

    private static async Task<int> ReadCallNumberAsync(Channel<int> callNumbers) =>
        await callNumbers.Reader.ReadAsync().AsTask().WaitAsync(TestTimeout);

    private static async Task StopWorkerAsync(PowerPositionWorker worker)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        await worker.StopAsync(timeout.Token);
    }

    private static void UpdateMaximum(ref int maximum, int value)
    {
        var currentMaximum = Volatile.Read(ref maximum);
        while (value > currentMaximum)
        {
            var previousMaximum = Interlocked.CompareExchange(ref maximum, value, currentMaximum);
            if (previousMaximum == currentMaximum)
            {
                return;
            }

            currentMaximum = previousMaximum;
        }
    }
}