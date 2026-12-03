# syntax=docker/dockerfile:1
# Tevrin API image: ASP.NET Core app + self-contained EF Core migration bundle (/app/efbundle).
# Build context: backend/   (docker build -f backend/Dockerfile backend)

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Build-time OpenAPI generation (Microsoft.Extensions.ApiDescription.Server) is for the committed
# contract only; skip it in the image build. MSBuild reads this env var as a global property.
ENV OpenApiGenerateDocuments=false \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

# Restore layer: only the files that affect restore, so code edits don't bust the package cache.
COPY global.json Directory.Build.props Directory.Packages.props dotnet-tools.json ./
COPY src/Tevrin.Api/Tevrin.Api.csproj src/Tevrin.Api/
COPY src/Tevrin.Domain/Tevrin.Domain.csproj src/Tevrin.Domain/
COPY src/Tevrin.Infrastructure/Tevrin.Infrastructure.csproj src/Tevrin.Infrastructure/
COPY src/Tevrin.Hosting/Tevrin.Hosting.csproj src/Tevrin.Hosting/
COPY src/Tevrin.Engine.Domain/Tevrin.Engine.Domain.csproj src/Tevrin.Engine.Domain/
COPY src/Tevrin.Engine.Runtime/Tevrin.Engine.Runtime.csproj src/Tevrin.Engine.Runtime/
COPY src/Tevrin.Engine.Api/Tevrin.Engine.Api.csproj src/Tevrin.Engine.Api/
COPY src/Tevrin.Pack.Sdlc/Tevrin.Pack.Sdlc.csproj src/Tevrin.Pack.Sdlc/
COPY src/Tevrin.Pack.Coach/Tevrin.Pack.Coach.csproj src/Tevrin.Pack.Coach/
COPY src/Tevrin.Pack.Careers/Tevrin.Pack.Careers.csproj src/Tevrin.Pack.Careers/
COPY src/Tevrin.Pack.Studio/Tevrin.Pack.Studio.csproj src/Tevrin.Pack.Studio/
COPY src/Tevrin.Pack.Forecasting/Tevrin.Pack.Forecasting.csproj src/Tevrin.Pack.Forecasting/
COPY src/Tevrin.Pack.Markets/Tevrin.Pack.Markets.csproj src/Tevrin.Pack.Markets/
COPY src/Tevrin.Packs.Hosting/Tevrin.Packs.Hosting.csproj src/Tevrin.Packs.Hosting/
RUN dotnet tool restore
RUN RID="linux-$(uname -m | sed 's/x86_64/x64/;s/aarch64/arm64/')" \
 && dotnet restore src/Tevrin.Api/Tevrin.Api.csproj \
 && dotnet restore src/Tevrin.Api/Tevrin.Api.csproj -r "$RID"

COPY src/ src/

RUN dotnet publish src/Tevrin.Api/Tevrin.Api.csproj -c Release --no-restore -o /app/publish

# Migration bundle for the node's architecture (uname -m in the build stage matches the local node).
# The DbContext tolerates a missing connection string at design time (EF.IsDesignTime); the Job passes --connection.
RUN RID="linux-$(uname -m | sed 's/x86_64/x64/;s/aarch64/arm64/')" \
 && dotnet ef migrations bundle --configuration Release --self-contained -r "$RID" \
      --project src/Tevrin.Infrastructure --startup-project src/Tevrin.Api -o /app/efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
# git: required by the Local Git provider and project working copies (/data/workspaces).
# setpriv (util-linux): the entrypoint drops from root to $APP_UID with it (FR-106). Installed only if the base image
# lacks it (some distros ship it as its own package); the final check fails the build if it is still missing.
# tzdata: IANA time zones for pipeline schedules (FR-336, §4.71), which TimeZoneInfo reads from /usr/share/zoneinfo.
RUN apt-get update \
 && apt-get install -y --no-install-recommends git tzdata \
 && (command -v setpriv >/dev/null \
     || apt-get install -y --no-install-recommends setpriv \
     || apt-get install -y --no-install-recommends util-linux) \
 && command -v setpriv \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=build /app/efbundle /app/efbundle
COPY --chmod=0755 entrypoint.sh /app/entrypoint.sh
# The pod runs with a read-only root FS; /tmp is a writable emptyDir. HOME=/tmp gives git (and .NET) a writable
# home for ~/.gitconfig; GIT_CONFIG_NOSYSTEM skips /etc/gitconfig so only the app's own config applies.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp \
    HOME=/tmp \
    GIT_CONFIG_NOSYSTEM=1
# FR-106, D-V3-10: no USER here. The image starts as root only so /app/entrypoint.sh can hand a root-owned /data
# volume (Railway) to $APP_UID; it then drops to $APP_UID with setpriv, so the app never runs as root. Kubernetes pins
# runAsUser/runAsGroup 1654 with runAsNonRoot (deploy/k8s/base/api.yaml, migrate-job.yaml), and the entrypoint then
# just execs the app. /app/efbundle stays directly runnable (the migration Job overrides the command).
EXPOSE 8080
ENTRYPOINT ["/app/entrypoint.sh"]
