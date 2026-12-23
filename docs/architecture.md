# Architecture

The diagram shows the main runtime components and the path taken by each extract. The application can run directly as a .NET worker or inside the Docker/Podman image described in [Container image usage](container-support.md).

```mermaid
flowchart LR
    subgraph Runtime["Local process or optional OCI container"]
        Config["Configuration<br/>appsettings → environment → command line"]
        Host["PowerPositionHost<br/>dependency injection + OpenTelemetry"]
        Worker["PowerPositionWorker<br/>startup extract + periodic schedule"]
        Handler["ExtractPowerPositionHandler<br/>orchestrates one extract"]
        ClockPort["ILondonClock<br/>application port"]
        GatewayPort["IPowerTradeGateway"]
        AggregatorPort["IPowerPositionAggregator"]
        WriterPort["ICsvPositionWriter"]

        subgraph Infrastructure["PowerPosition.Infrastructure"]
            Cache["CachedPowerTradeGateway"]
            Adapter["AxpoPowerTradeGateway<br/>retry + timeout"]
            Provider["Axpo.PowerService<br/>supplied service DLL"]
            LondonClock["LondonClock<br/>Europe/London date"]
            CsvWriter["CsvPositionWriter"]
        end

        Aggregator["PowerPosition.Domain<br/>24-period aggregation"]
        Output[("CSV output directory<br/>optional mounted volume")]

        Config --> Host
        Host --> Worker
        Worker --> Handler
        Handler -->|get trade date| ClockPort
        ClockPort --> LondonClock
        LondonClock -->|London trade date| Handler
        Handler -->|trade date| GatewayPort
        GatewayPort --> Cache
        Cache --> Adapter
        Adapter -->|fetch trades| Provider
        Provider -->|trade data| Adapter
        Adapter --> Cache
        Cache -->|trade snapshots| Handler
        Handler -->|trades| AggregatorPort
        AggregatorPort --> Aggregator
        Aggregator -->|hourly positions| Handler
        Handler -->|extract| WriterPort
        WriterPort --> CsvWriter
        CsvWriter -->|atomic CSV write| Output
    end

    Host -. "logs, traces, and metrics" .-> Telemetry["OpenTelemetry exporters<br/>console by default; OTLP optional"]
```

The host wires configuration and dependencies. The worker runs an extract at startup and then on its configured interval; the handler obtains the London trade date, retrieves trades, aggregates their periods into hourly positions, and writes the result. The infrastructure layer implements application ports, adapts the supplied provider, caches eligible historical requests, and writes the CSV; observability is exported independently of that data flow.