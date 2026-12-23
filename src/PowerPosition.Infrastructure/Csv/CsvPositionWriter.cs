using System.Globalization;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.Extensions.Configuration;
using PowerPosition.Application.Observability;
using PowerPosition.Application.Ports;
using PowerPosition.Domain.Models;
using PowerPosition.Infrastructure.Observability;

namespace PowerPosition.Infrastructure.Csv;

public class CsvPositionWriter : ICsvPositionWriter
{
    private const int DefaultBufferSize = 4096;
    private const int FirstPeriodNumber = 1;
    private const int HourlyPositionCount = 24;
    private const int LastPeriodNumber = HourlyPositionCount;
    private const string BufferSizeSettingName = "CsvPositionWriter:BufferSize";
    private const string TimestampFormat = "yyyyMMdd_HHmm";
    private const string OutputFileNamePrefix = "PowerPosition_";
    private const string CsvFileExtension = ".csv";
    private const string TemporaryFileNameDelimiter = ".";
    private const string TemporaryFileExtension = ".tmp";
    private const string CompactGuidFormat = "N";
    private const string CsvNewLine = "\r\n";
    private const string LocalTimeHeader = "Local Time";
    private const string VolumeHeader = "Volume";
    private const string VolumeFormat = "R";
    internal static readonly Counter<long> CsvRows =
        TelemetryCommon.Meter.CreateCounter<long>(InfrastructureTelemetryConstants.CsvRowsInstrumentName);
    internal static readonly Histogram<double> CsvWriteDuration =
        TelemetryCommon.Meter.CreateHistogram<double>(InfrastructureTelemetryConstants.CsvWriteDurationInstrumentName);

    private readonly int _bufferSize;
    private readonly TimeProvider _timeProvider;

    public CsvPositionWriter(IConfiguration? configuration = null, TimeProvider? timeProvider = null)
    {
        var configuredBufferSize = configuration?[BufferSizeSettingName];
        _bufferSize = configuredBufferSize is null
            ? DefaultBufferSize
            : int.Parse(configuredBufferSize, NumberStyles.Integer, CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_bufferSize);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<string> WriteAsync(
        PowerPositionExtract extract,
        string outputFolder,
        CancellationToken cancellationToken)
    {
        var startedAt = _timeProvider.GetTimestamp();
        using var activity = TelemetryCommon.ActivitySource.StartActivity(
            InfrastructureTelemetryConstants.CsvWriteActivityName,
            ActivityKind.Internal);

        try
        {
            ArgumentNullException.ThrowIfNull(extract);
            ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
            cancellationToken.ThrowIfCancellationRequested();

            var positions = GetOrderedPositions(extract.Positions);
            activity?.SetTag(InfrastructureTelemetryConstants.PositionCountTag, positions.Length);
            var timestamp = extract.ExtractTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
            var fileName = $"{OutputFileNamePrefix}{timestamp}{CsvFileExtension}";
            var outputPath = Path.Combine(outputFolder, fileName);

            using var output = new StringWriter(CultureInfo.InvariantCulture);
            using (var csv = new CsvWriter(
                output,
                new CsvConfiguration(CultureInfo.InvariantCulture) { NewLine = CsvNewLine }))
            {
                csv.WriteField(LocalTimeHeader);
                csv.WriteField(VolumeHeader);
                csv.NextRecord();

                foreach (var position in positions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    csv.WriteField(position.LocalTime);
                    csv.WriteField(position.Volume.ToString(VolumeFormat, CultureInfo.InvariantCulture));
                    csv.NextRecord();
                }
            }

            var contents = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(output.ToString());

            Directory.CreateDirectory(outputFolder);

            var temporaryPath = Path.Combine(
                outputFolder,
                $"{TemporaryFileNameDelimiter}{fileName}{TemporaryFileNameDelimiter}" +
                $"{Guid.NewGuid().ToString(CompactGuidFormat)}" +
                TemporaryFileExtension);
            try
            {
                await using (var fileStream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: _bufferSize,
                    useAsync: true))
                {
                    await fileStream.WriteAsync(contents, cancellationToken);
                    await fileStream.FlushAsync(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporaryPath, outputPath, overwrite: true);
                CsvRows.Add(positions.Length);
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
        catch (OperationCanceledException)
        {
            activity?.SetTag(
                TelemetryCommon.FailureKindTag,
                TelemetryCommon.CancelledFailureKind);
            throw;
        }
        catch (Exception exception)
        {
            TelemetryCommon.RecordOperationFailure(activity, exception);
            throw;
        }
        finally
        {
            CsvWriteDuration.Record(
                _timeProvider.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    private static HourlyPosition[] GetOrderedPositions(IReadOnlyList<HourlyPosition> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);

        if (positions.Count != HourlyPositionCount)
        {
            throw new ArgumentException(
                $"An extract must contain exactly {HourlyPositionCount} " +
                "hourly positions.",
                nameof(positions));
        }

        var orderedPositions = positions.OrderBy(position => position.Period).ToArray();
        if (orderedPositions
            .Where((position, index) =>
                position.Period != index + FirstPeriodNumber)
            .Any())
        {
            throw new ArgumentException(
                $"Hourly position periods must contain each value from " +
                $"{FirstPeriodNumber} through {LastPeriodNumber} exactly once.",
                nameof(positions));
        }

        return orderedPositions;
    }
}