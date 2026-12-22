using PowerPosition.Domain.Models;

namespace PowerPosition.Application.Ports;

public interface ICsvPositionWriter
{
    Task<string> WriteAsync(
        PowerPositionExtract extract,
        string outputFolder,
        CancellationToken cancellationToken);
}