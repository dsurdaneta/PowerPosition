using System.Diagnostics;
using Docker.DotNet;
using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Xunit;

namespace PowerPosition.IntegrationTests;

[Trait("Category", "Container")]
public class ContainerSmokeTests
{
    private const string OutputFolder = "/app/output";
    private static readonly TimeSpan OutputTimeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ContainerStartup_WritesCsvAndRunsAsNonRoot()
    {
        var originalDockerHost = Environment.GetEnvironmentVariable("DOCKER_HOST");
        var outputDirectory = Path.Combine(Path.GetTempPath(), $"power-position-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                outputDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute);
        }

        ConfigureContainerRuntime(originalDockerHost);
        var imageName = $"power-position-smoke:{Guid.NewGuid():N}";
        var image = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(FindProjectRoot())
            .WithDockerfile("Dockerfile")
            .WithName(imageName)
            .WithCleanUp(true)
            .Build();
        var dockerEndpoint = Environment.GetEnvironmentVariable("DOCKER_HOST");
        using var dockerClient = string.IsNullOrWhiteSpace(dockerEndpoint)
            ? new DockerClientConfiguration().CreateClient()
            : new DockerClientConfiguration(new Uri(dockerEndpoint)).CreateClient();
        IContainer? container = null;
        var imageCreated = false;

        try
        {
            await image.CreateAsync();
            imageCreated = true;
            container = new ContainerBuilder()
                .WithImage(image)
                .WithBindMount(outputDirectory, OutputFolder)
                .WithEntrypoint("/bin/sh", "-c")
                .WithCommand(
                    $"id -u > {OutputFolder}/.container-user-id; exec dotnet PowerPosition.Console.dll --output {OutputFolder} --interval 1")
                .Build();

            await container.StartAsync();

            var csvPath = await WaitForCsvAsync(outputDirectory);
            Assert.NotNull(csvPath);
            var userId = await File.ReadAllTextAsync(Path.Combine(outputDirectory, ".container-user-id"));
            Assert.Equal("1654", userId.Trim());
            var csvLines = await File.ReadAllLinesAsync(csvPath!);
            Assert.Equal("Local Time,Volume", csvLines[0]);
            Assert.Equal(25, csvLines.Length);
        }
        finally
        {
            try
            {
                if (container is not null)
                {
                    await container.DisposeAsync();
                }
            }
            finally
            {
                try
                {
                    await image.DisposeAsync();
                    if (imageCreated)
                    {
                        await dockerClient.Images.DeleteImageAsync(
                            imageName,
                            new ImageDeleteParameters { Force = true });
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable("DOCKER_HOST", originalDockerHost);
                    Directory.Delete(outputDirectory, recursive: true);
                }
            }
        }
    }

    private static void ConfigureContainerRuntime(string? originalDockerHost)
    {
        if (!string.IsNullOrWhiteSpace(originalDockerHost) || !OperatingSystem.IsLinux())
        {
            return;
        }

        var runtimeDirectory = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? "/run/user/1000";
        var dockerSocket = Path.Combine(runtimeDirectory, "docker.sock");
        if (File.Exists("/var/run/docker.sock"))
        {
            return;
        }

        if (File.Exists(dockerSocket))
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", $"unix://{dockerSocket}");
            return;
        }

        var podmanSocket = Path.Combine(runtimeDirectory, "podman", "podman.sock");
        if (File.Exists(podmanSocket))
        {
            Environment.SetEnvironmentVariable("DOCKER_HOST", $"unix://{podmanSocket}");
        }
    }

    private static string FindProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EtrmPowerPosition.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not find the solution directory.");
    }

    private static async Task<string?> WaitForCsvAsync(string outputDirectory)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < OutputTimeout)
        {
            var csvPath = Directory.EnumerateFiles(outputDirectory, "PowerPosition_*.csv").FirstOrDefault();
            if (csvPath is not null)
            {
                return csvPath;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
        }

        return null;
    }
}