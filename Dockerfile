FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/PowerPosition.Console/PowerPosition.Console.csproj \
    --configuration Release \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build --chown=1654:1654 /app/publish/ ./
COPY --from=build --chown=1654:1654 /src/netstandard2.0/PowerService.dll ./PowerService.dll
RUN mkdir -p /app/output && chown 1654:1654 /app/output
ENV DOTNET_ROLL_FORWARD=Major \
    PowerPosition__OutputFolder=/app/output
USER 1654:1654
ENTRYPOINT ["dotnet", "PowerPosition.Console.dll"]