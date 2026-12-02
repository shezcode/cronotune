# Production image for the ASP.NET Core API.
# NOT used during development — you run `dotnet run` inside the dev container.
# This is built by CI and pulled by the VPS.
#
# Build context is the backend/ folder, not the repository root:
#   docker build -f backend/src/Cronotune.Api/Dockerfile backend
#
# The 10.0 tags below are published; the image was built and run to confirm (step 12.2).

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only project files first so NuGet restore is cached and does not re-run
# on every source change. Restore is locked to the committed packages.lock.json files.
COPY Cronotune.slnx ./
COPY Directory.Build.props                                                              ./
COPY src/Cronotune.Domain/*.csproj src/Cronotune.Domain/packages.lock.json                  src/Cronotune.Domain/
COPY src/Cronotune.Application/*.csproj src/Cronotune.Application/packages.lock.json        src/Cronotune.Application/
COPY src/Cronotune.Infrastructure/*.csproj src/Cronotune.Infrastructure/packages.lock.json  src/Cronotune.Infrastructure/
COPY src/Cronotune.Api/*.csproj src/Cronotune.Api/packages.lock.json                        src/Cronotune.Api/
COPY src/Cronotune.Tools/*.csproj src/Cronotune.Tools/packages.lock.json                    src/Cronotune.Tools/
COPY tests/Cronotune.Domain.Tests/*.csproj tests/Cronotune.Domain.Tests/packages.lock.json  tests/Cronotune.Domain.Tests/
COPY tests/Cronotune.Api.Tests/*.csproj tests/Cronotune.Api.Tests/packages.lock.json        tests/Cronotune.Api.Tests/
RUN dotnet restore src/Cronotune.Api/Cronotune.Api.csproj --locked-mode

# Now the rest of the source.
COPY . .
RUN dotnet publish src/Cronotune.Api/Cronotune.Api.csproj \
        -c Release \
        -o /app/publish \
        --no-restore \
        /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Run as a non-root user: the image ships an `app` user (UID in $APP_UID), and no `adduser`.
USER $APP_UID

COPY --from=build /app/publish .

# 9091 serves only /metrics (LiveActivityMetrics) to Prometheus on the internal network; nothing proxies or publishes it.
ENV ASPNETCORE_URLS="http://0.0.0.0:8080;http://0.0.0.0:9091" \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

EXPOSE 8080 9091

ENTRYPOINT ["dotnet", "Cronotune.Api.dll"]
