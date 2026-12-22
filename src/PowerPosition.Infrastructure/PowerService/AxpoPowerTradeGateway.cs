using Axpo;
using Microsoft.Extensions.Logging;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;

namespace PowerPosition.Infrastructure.PowerService;

public sealed class AxpoPowerTradeGateway : IPowerTradeGateway
{
    private readonly IPowerService _powerService;
    private readonly ILogger<AxpoPowerTradeGateway> _logger;

    public AxpoPowerTradeGateway(IPowerService powerService, ILogger<AxpoPowerTradeGateway> logger)
    {
        ArgumentNullException.ThrowIfNull(powerService);
        ArgumentNullException.ThrowIfNull(logger);
        _powerService = powerService;
        _logger = logger;
    }

    public async Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesAsync(
        DateTime tradeDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IEnumerable<PowerTrade>? serviceTrades;
        try
        {
            serviceTrades = await _powerService.GetTradesAsync(tradeDate).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw CreateProviderException(tradeDate, exception);
        }

        if (serviceTrades is null)
        {
            throw CreateInvalidDataException(
                tradeDate,
                $"Power service returned a null trade collection for {tradeDate:yyyy-MM-dd}.");
        }

        PowerTrade[] trades;
        try
        {
            trades = serviceTrades.ToArray();
        }
        catch (Exception exception)
        {
            throw CreateProviderException(tradeDate, exception);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var snapshots = new List<PowerTradeSnapshot>(trades.Length);
        for (var tradeIndex = 0; tradeIndex < trades.Length; tradeIndex++)
        {
            var trade = trades[tradeIndex];
            if (trade is null)
            {
                throw CreateInvalidDataException(
                    tradeDate,
                    $"Power service returned a null trade at index {tradeIndex} for {tradeDate:yyyy-MM-dd}.");
            }

            var periods = trade.Periods;
            if (periods is null)
            {
                throw CreateInvalidDataException(
                    tradeDate,
                    $"Power service returned a null period array for trade at index {tradeIndex} " +
                    $"for {tradeDate:yyyy-MM-dd}.");
            }

            var periodSnapshots = new PowerPeriodSnapshot[periods.Length];
            for (var periodIndex = 0; periodIndex < periods.Length; periodIndex++)
            {
                var period = periods[periodIndex];
                periodSnapshots[periodIndex] = new PowerPeriodSnapshot(period.Period, period.Volume);
            }

            snapshots.Add(new PowerTradeSnapshot(trade.Date, periodSnapshots));
        }

        return snapshots;
    }

    private static InvalidOperationException CreateProviderException(DateTime tradeDate, Exception exception) =>
        new($"Power service failed to retrieve trades for {tradeDate:yyyy-MM-dd}.", exception);

    private InvalidDataException CreateInvalidDataException(DateTime tradeDate, string message)
    {
        var exception = new InvalidDataException(message);
        _logger.LogError(exception, "Power service returned invalid trade data for {TradeDate}.", tradeDate);
        return exception;
    }
}