# Build context: repository root.  docker build -f src/SmartSupport.API/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first for better layer caching.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/SmartSupport.API/SmartSupport.API.csproj src/SmartSupport.API/
COPY src/SmartSupport.Application/SmartSupport.Application.csproj src/SmartSupport.Application/
COPY src/SmartSupport.Domain/SmartSupport.Domain.csproj src/SmartSupport.Domain/
COPY src/SmartSupport.Infrastructure/SmartSupport.Infrastructure.csproj src/SmartSupport.Infrastructure/
COPY src/SmartSupport.Shared/SmartSupport.Shared.csproj src/SmartSupport.Shared/
RUN dotnet restore src/SmartSupport.API/SmartSupport.API.csproj

COPY src/ src/
RUN dotnet publish src/SmartSupport.API/SmartSupport.API.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DataProtection__KeysPath=/app/keys
RUN mkdir -p /app/keys && chown -R app:app /app/keys
COPY --from=build /app/publish .
USER app
EXPOSE 8080
# Liveness/readiness: GET /health (configured as an HTTP probe in Azure Container Apps).
ENTRYPOINT ["dotnet", "SmartSupport.API.dll"]
