using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PowerPosition.ConsoleApp;
using PowerPosition.ConsoleApp.Configuration;
using Xunit;

namespace PowerPosition.Console.Tests;

public class ConfigurationTests
{
    [Fact]
    public void CreateHost_BindsCommandLineOptions()
    {
        using var host = PowerPositionHost.CreateHost(["--output", "custom-output", "--interval", "12"]);

        var options = host.Services.GetRequiredService<IOptions<PowerPositionOptions>>().Value;

        Assert.Equal("custom-output", options.OutputFolder);
        Assert.Equal(12, options.IntervalMinutes);
    }

    [Theory]
    [InlineData("--interval", "0")]
    [InlineData("--output", " ")]
    public async Task CreateHost_InvalidOptionsFailDuringStartup(string option, string value)
    {
        using var host = PowerPositionHost.CreateHost([option, value]);

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }
}