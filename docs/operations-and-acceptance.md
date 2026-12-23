# Operations and Acceptance

This guide covers building, running, configuring, and supporting the Power Position application. The challenge requirements and sample remain in the root `README.md`.

## Prerequisites and build

Run commands from the `main` directory. Install the .NET 8 SDK or newer and ensure the supplied `netstandard2.0/PowerService.dll` is present.

```text
dotnet restore EtrmPowerPosition.sln
dotnet build EtrmPowerPosition.sln --configuration Release
```

## Run locally

The worker performs an extract immediately at startup, then schedules the next extract at the configured interval. The defaults are `./output` and five minutes; command-line options override environment variables, which override `src/PowerPosition.Console/appsettings.json`.

```text
dotnet run --configuration Release --project src/PowerPosition.Console -- --output ./output --interval 5
```

Configuration can also be supplied through environment variables:

```text
export PowerPosition__OutputFolder=./output
export PowerPosition__IntervalMinutes=5
```

The interval must be at least one minute and the output folder must not be empty. Stop the process with Ctrl+C or the service manager's normal shutdown signal; cancellation is propagated to in-flight work.

## Output contract

Each successful extract writes `PowerPosition_YYYYMMDD_HHMM.csv`, using the extract time in the `Europe/London` time zone. The CSV has the `Local Time,Volume` header followed by exactly 24 ordered hourly rows. The expected values for the challenge example are covered by `WritesReadmeExampleAsCompleteCsvAsync` in the infrastructure tests.

## Failures and support

Provider and output-write errors are logged with a correlation ID and a failure kind. The worker handles a failed extract without terminating its periodic schedule; the next scheduled attempt can proceed. CSV output is written to a temporary file and moved into place only after a complete write, so a failed write does not leave partial output, and its temporary file is cleaned up.

For a failed or missing extract:

1. Check the `ApplicationStarted` event for the configured interval, output folder, and provider implementation.
2. Find the corresponding `ExtractStarted` and `ExtractFailed` or `ExtractSucceeded` events using `ExtractId`.
3. Check provider availability and output-folder permissions; confirm the destination mount is writable when running in a container.
4. Review the `FailureKind` field (`Provider`, `Data`, `Io`, or `Unexpected`) and the exception details before retrying or escalating.

The application uses a sequential `PeriodicTimer` schedule. An extract is not overlapped by another; a provider or I/O failure is reported and does not stop future scheduled attempts.

## Logs, metrics, and traces

Structured logs, traces, and metrics are exported to the console by default. To additionally export all three through OTLP, set the collector endpoint; the service name defaults to `power-position` and can be overridden with `OTEL_SERVICE_NAME`.

```text
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 \
OTEL_SERVICE_NAME=power-position \
dotnet run --configuration Release --project src/PowerPosition.Console -- --output ./output --interval 5
```

Without `OTEL_EXPORTER_OTLP_ENDPOINT`, no collector is required and console observability remains enabled.

## Validation and related guides

Run the correctness suite without the separately invoked container smoke test:

```text
dotnet test EtrmPowerPosition.sln --configuration Release --filter "Category!=Container" --logger "console;verbosity=normal"
```

For a machine-readable TRX report, add `--logger "trx;LogFilePrefix=test-results" --results-directory artifacts/test-results`. See [container image usage](container-support.md) and [container smoke testing](container-testing.md) for runtime-specific commands, and [performance benchmarks](performance-benchmarks.md) for the benchmark suite.