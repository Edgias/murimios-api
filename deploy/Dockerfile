# syntax=docker/dockerfile:1.7
# Multi-target image build for MurimiOS. Build context is the repository root:
#   docker build -f deploy/Dockerfile --target api .
#   docker build -f deploy/Dockerfile --target worker .
#   docker build -f deploy/Dockerfile --target migrator .
# All runtime targets use the official .NET 11 images and run as the non-root `app` user (uid 1654).

ARG DOTNET_VERSION=11.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
# Restore first so the package layer is cached while source changes.
COPY global.json Directory.Build.props MurimiOS.sln ./
COPY .config/dotnet-tools.json .config/
COPY src/Domain/Domain.csproj src/Domain/
COPY src/Application/Application.csproj src/Application/
COPY src/Infrastructure/Infrastructure.csproj src/Infrastructure/
COPY src/API/API.csproj src/API/
COPY src/Worker/Worker.csproj src/Worker/
RUN dotnet restore src/API/API.csproj && dotnet restore src/Worker/Worker.csproj && dotnet tool restore
COPY src/ src/
COPY Infrastructure/ Infrastructure/

FROM build AS publish-api
RUN dotnet publish src/API/API.csproj -c Release --no-restore -o /out/api /p:UseAppHost=false

FROM build AS publish-worker
RUN dotnet publish src/Worker/Worker.csproj -c Release --no-restore -o /out/worker /p:UseAppHost=false

FROM build AS publish-migrator
# One bundle per context: platform tables, then ASP.NET Core Identity accounts (own history table).
# Connection strings are passed at run time.
RUN for context in PlatformDbContext AccountIdentityDbContext; do \
      dotnet ef migrations bundle \
        --project src/Infrastructure/Infrastructure.csproj \
        --startup-project src/API/API.csproj \
        --context "$context" \
        --configuration Release \
        --output "/out/migrator/$context" \
        --force || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS runtime-base
# Shared state paths. Named volumes mounted here inherit this ownership on first use.
RUN mkdir -p /var/lib/murimios/keys /var/lib/murimios/media-staging /var/lib/murimios/tenant-migrations /var/lib/murimios/health \
    && chown -R app:app /var/lib/murimios \
    && chmod 0700 /var/lib/murimios/keys
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_gcServer=0 \
    Storage__DataProtectionKeyRoot=/var/lib/murimios/keys \
    Storage__S3__StagingRoot=/var/lib/murimios/media-staging
WORKDIR /app
USER app

FROM runtime-base AS api
COPY --from=publish-api --chown=root:root /out/api ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
EXPOSE 8080
# The image has no curl; probe readiness over bash's /dev/tcp. A 200 means Healthy or Degraded.
HEALTHCHECK --interval=15s --timeout=5s --start-period=40s --retries=4 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/ready HTTP/1.1\\r\\nHost: localhost\\r\\nConnection: close\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]
ENTRYPOINT ["dotnet", "API.dll"]

FROM runtime-base AS worker
COPY --from=publish-worker --chown=root:root /out/worker ./
ENV Heartbeat__FilePath=/var/lib/murimios/health/worker-heartbeat \
    Heartbeat__IntervalSeconds=30
# Healthy while the heartbeat file (touched after each database round trip) is under 2 minutes old.
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 \
  CMD ["bash", "-c", "test -n \"$(find /var/lib/murimios/health/worker-heartbeat -mmin -2 2>/dev/null)\""]
ENTRYPOINT ["dotnet", "Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS migrator
COPY --from=publish-migrator --chown=root:root /out/migrator ./migrator/
WORKDIR /migrator
USER app
# Runs once per release as the database owner role; a non-zero exit aborts the release.
ENTRYPOINT ["sh", "-c", "set -e; for context in PlatformDbContext AccountIdentityDbContext; do echo \"Migrating $context\"; ./$context --connection \"$MIGRATION_CONNECTION\"; done"]
