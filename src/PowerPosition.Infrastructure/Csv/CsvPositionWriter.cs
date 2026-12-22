using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;

namespace PowerPosition.Infrastructure.Csv;

public sealed class CsvPositionWriter : ICsvPositionWriter
{
    public async Task<string> WriteAsync(
        PowerPositionExtract extract,
        string outputFolder,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(extract);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        cancellationToken.ThrowIfCancellationRequested();

        var positions = GetOrderedPositions(extract.Positions);
        var timestamp = extract.ExtractTime.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture);
        var fileName = $"PowerPosition_{timestamp}.csv";
        var outputPath = Path.Combine(outputFolder, fileName);

        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = new CsvWriter(
            output,
            new CsvConfiguration(CultureInfo.InvariantCulture) { NewLine = "\r\n" }))
        {
            csv.WriteField("Local Time");
            csv.WriteField("Volume");
            csv.NextRecord();

            foreach (var position in positions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                csv.WriteField(position.LocalTime);
                csv.WriteField(position.Volume.ToString("R", CultureInfo.InvariantCulture));
                csv.NextRecord();
            }
        }

        var contents = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(output.ToString());

        Directory.CreateDirectory(outputFolder);

        var temporaryPath = Path.Combine(outputFolder, $".{fileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var fileStream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: true))
            {
                await fileStream.WriteAsync(contents, cancellationToken);
                await fileStream.FlushAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, outputPath, overwrite: true);
            return outputPath;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static HourlyPosition[] GetOrderedPositions(IReadOnlyList<HourlyPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);

        if (positions.Count != 24)
        {
            throw new ArgumentException("An extract must contain exactly 24 hourly positions.", nameof(positions));
        }

        var orderedPositions = positions.OrderBy(position => position.Period).ToArray();
        if (orderedPositions.Where((position, index) => position.Period != index + 1).Any())
        {
            throw new ArgumentException(
                "Hourly position periods must contain each value from 1 through 24 exactly once.",
                nameof(positions));
        }

        return orderedPositions;
    }
}