# Container Smoke Test

The integration smoke test builds the image and verifies that the application starts, writes a 24-period CSV file to a mounted directory, and runs as the non-root UID 1654. The test discovers Docker or Podman when `DOCKER_HOST` is unset, honors an existing `DOCKER_HOST`, and explicitly disposes of its container and image.

Run the test from the `main` directory:

```text
dotnet test tests/PowerPosition.IntegrationTests --configuration Release --filter FullyQualifiedName~ContainerSmokeTests
```

For rootless Podman, start its user socket and configure Testcontainers to use it. If the local Podman setup cannot run Ryuk, disable it for this test run; the test performs explicit cleanup:

```text
systemctl --user start podman.socket
export DOCKER_HOST=unix:///run/user/1000/podman/podman.sock
export TESTCONTAINERS_RYUK_DISABLED=true
dotnet test tests/PowerPosition.IntegrationTests --configuration Release --filter FullyQualifiedName~ContainerSmokeTests
```