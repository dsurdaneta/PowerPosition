# Container Image Usage

The application is packaged as an OCI image that can run with Docker or Podman. Run the following commands from the `main` directory.

## Docker

```text
mkdir -p output
docker build -t power-position:dev .
docker run --rm -v ./output:/app/output power-position:dev --output /app/output --interval 5
```

## Podman

Podman uses the same image and command. Add `:Z` to the output mount on SELinux-enabled hosts:

```text
mkdir -p output
podman build -t power-position:dev .
podman run --rm -v ./output:/app/output:Z power-position:dev --output /app/output --interval 5
```

The image uses the supported .NET 10 runtime and rolls the .NET 8 application forward to that runtime. It runs as UID 1654, creates CSV files in `/app/output` by default, and accepts `--output` and `--interval` options to override the container defaults.