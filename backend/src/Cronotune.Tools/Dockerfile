# Seeder image: loads the committed catalogue into the production database, which is reachable only on the
# compose stack's internal network. Built by CI next to the API image and run on demand on the VPS:
#   docker compose -f docker-compose.prod.yml run --rm seeder
#
# Build context is the backend/ folder, not the repository root:
#   docker build -f backend/src/Cronotune.Tools/Dockerfile backend
#
# Only seed and verify are meant to run here; scrape signs in through a browser and match/years call
# rate-limited APIs, so they stay on the developer's machine.

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first so NuGet restore is cached (same layout as src/Cronotune.Api/Dockerfile).
COPY Directory.Build.props                                                              ./
COPY src/Cronotune.Domain/*.csproj src/Cronotune.Domain/packages.lock.json                  src/Cronotune.Domain/
COPY src/Cronotune.Application/*.csproj src/Cronotune.Application/packages.lock.json        src/Cronotune.Application/
COPY src/Cronotune.Infrastructure/*.csproj src/Cronotune.Infrastructure/packages.lock.json  src/Cronotune.Infrastructure/
COPY src/Cronotune.Tools/*.csproj src/Cronotune.Tools/packages.lock.json                    src/Cronotune.Tools/
RUN dotnet restore src/Cronotune.Tools/Cronotune.Tools.csproj --locked-mode

COPY src/ src/
RUN dotnet publish src/Cronotune.Tools/Cronotune.Tools.csproj \
        -c Release \
        -o /app/publish \
        --no-restore \
        /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

USER $APP_UID

COPY --from=build /app/publish .
COPY src/Cronotune.Tools/catalogue/*.matched.csv src/Cronotune.Tools/catalogue/year-corrections.csv catalogue/
COPY --chmod=755 src/Cronotune.Tools/seed-catalogue.sh .

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1

# Seeds every deck. Any other command: `... run --rm seeder dotnet Cronotune.Tools.dll verify --deck <id>`.
CMD ["./seed-catalogue.sh"]
