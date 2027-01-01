# syntax=docker/dockerfile:1

# Build stage: pinned .NET 8 SDK
FROM mcr.microsoft.com/dotnet/sdk:8.0-bookworm-slim AS build
WORKDIR /src

# Restore dependencies first using only production project files for layer caching
COPY RentalAPI.sln ./
COPY Premisus.Domain/Premisus.Domain.csproj Premisus.Domain/
COPY Premisus.Application/Premisus.Application.csproj Premisus.Application/
COPY Premisus.Infrastructure/Premisus.Infrastructure.csproj Premisus.Infrastructure/
COPY RentalAPI/RentalAPI.csproj RentalAPI/

RUN dotnet restore "RentalAPI/RentalAPI.csproj"

# Copy production source layers only (tests/docs/uploads/secrets excluded via .dockerignore and explicit paths)
COPY Premisus.Domain/ Premisus.Domain/
COPY Premisus.Application/ Premisus.Application/
COPY Premisus.Infrastructure/ Premisus.Infrastructure/
COPY RentalAPI/ RentalAPI/

RUN dotnet publish "RentalAPI/RentalAPI.csproj" \
    -c Release \
    -o /app/publish \
    --no-restore \
    /p:UseAppHost=false

# Runtime stage: pinned .NET 8 ASP.NET runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0-bookworm-slim AS runtime
WORKDIR /app

# Install minimal curl binary solely for local container HEALTHCHECK (/health/live)
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish ./

# Pre-create photo mount targets owned by non-root APP_UID (1654)
RUN mkdir -p /app/App_Data/uploads/visitors /app/wwwroot/uploads/visitors /var/app-data/prmisus360/photos \
    && chown -R $APP_UID:$APP_UID /app /var/app-data/prmisus360

ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0

EXPOSE 8080

USER $APP_UID

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "RentalAPI.dll"]
