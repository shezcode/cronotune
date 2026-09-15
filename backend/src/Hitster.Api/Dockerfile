# Production image for the ASP.NET Core API.
# NOT used during development — you run `dotnet run` inside the dev container.
# This is built by CI and pulled by the VPS.
#
# Build context is the backend/ folder, not the repository root:
#   docker build -f backend/src/Hitster.Api/Dockerfile backend
#
# VERIFY the tags below against https://mcr.microsoft.com/en-us/product/dotnet/sdk/tags
# Fall back to 9.0 if 10.0 is not published.

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only project files first so NuGet restore is cached and does not re-run
# on every source change.
COPY HitsterOnline.slnx ./
COPY src/Hitster.Domain/*.csproj          src/Hitster.Domain/
COPY src/Hitster.Application/*.csproj     src/Hitster.Application/
COPY src/Hitster.Infrastructure/*.csproj  src/Hitster.Infrastructure/
COPY src/Hitster.Api/*.csproj             src/Hitster.Api/
COPY src/Hitster.Tools/*.csproj           src/Hitster.Tools/
COPY tests/Hitster.Domain.Tests/*.csproj  tests/Hitster.Domain.Tests/
COPY tests/Hitster.Api.Tests/*.csproj     tests/Hitster.Api.Tests/
RUN dotnet restore src/Hitster.Api/Hitster.Api.csproj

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

# Run as a non-root user.
RUN adduser --system --group --no-create-home hitster
USER hitster

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

EXPOSE 8080

ENTRYPOINT ["dotnet", "Hitster.Api.dll"]
