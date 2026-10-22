# Production image for the ASP.NET Core API.
# NOT used during development — you run `dotnet run` inside the dev container.
# This is built by CI and pulled by the VPS.
#
# Build context is the backend/ folder, not the repository root:
#   docker build -f backend/src/Hitster.Api/Dockerfile backend
#
# The 10.0 tags below are published; the image was built and run to confirm (step 12.2).

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only project files first so NuGet restore is cached and does not re-run
# on every source change. Restore is locked to the committed packages.lock.json files.
COPY HitsterOnline.slnx ./
COPY Directory.Build.props                                                              ./
COPY src/Hitster.Domain/*.csproj src/Hitster.Domain/packages.lock.json                  src/Hitster.Domain/
COPY src/Hitster.Application/*.csproj src/Hitster.Application/packages.lock.json        src/Hitster.Application/
COPY src/Hitster.Infrastructure/*.csproj src/Hitster.Infrastructure/packages.lock.json  src/Hitster.Infrastructure/
COPY src/Hitster.Api/*.csproj src/Hitster.Api/packages.lock.json                        src/Hitster.Api/
COPY src/Hitster.Tools/*.csproj src/Hitster.Tools/packages.lock.json                    src/Hitster.Tools/
COPY tests/Hitster.Domain.Tests/*.csproj tests/Hitster.Domain.Tests/packages.lock.json  tests/Hitster.Domain.Tests/
COPY tests/Hitster.Api.Tests/*.csproj tests/Hitster.Api.Tests/packages.lock.json        tests/Hitster.Api.Tests/
RUN dotnet restore src/Hitster.Api/Hitster.Api.csproj --locked-mode

# Now the rest of the source.
COPY . .
RUN dotnet publish src/Hitster.Api/Hitster.Api.csproj \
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

ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

EXPOSE 8080

ENTRYPOINT ["dotnet", "Hitster.Api.dll"]
