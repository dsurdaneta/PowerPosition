using PowerPosition.Domain.Models;

namespace PowerPosition.Application.Ports;

public interface IPowerTradeGateway
{
    Task<IReadOnlyCollection<PowerTradeSnapshot>> GetTradesAsync(
        DateTime tradeDate,
        CancellationToken cancellationToken);
}