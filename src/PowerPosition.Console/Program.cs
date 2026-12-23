using Microsoft.Extensions.Hosting;
using PowerPosition.ConsoleApp;

using var host = PowerPositionHost.CreateHost(args);
await host.RunAsync();
