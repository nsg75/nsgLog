# nsgLog – the release image: build with the .NET 10 SDK, run on the ASP.NET Core runtime as the user "app".
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG APP_VERSION=0.0.0-local
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY Directory.Build.props ./
COPY src/NsgLog.Web/NsgLog.Web.csproj src/NsgLog.Web/
RUN dotnet restore src/NsgLog.Web/NsgLog.Web.csproj
COPY src/ src/
RUN dotnet publish src/NsgLog.Web/NsgLog.Web.csproj --configuration Release --no-restore --output /app/publish \
        -p:UseAppHost=false -p:InformationalVersion="$APP_VERSION"

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG APP_VERSION=0.0.0-local
ARG VCS_REF=unknown
LABEL org.opencontainers.image.title="nsgLog" \
      org.opencontainers.image.description="Log-Dateien speichern, ansehen und vergleichen" \
      org.opencontainers.image.version="$APP_VERSION" \
      org.opencontainers.image.revision="$VCS_REF"
ENV ASPNETCORE_URLS=http://+:8080 \
    HTTP_PORTS="" \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    NSGLOG_DATA_DIR=/data \
    TZ=Europe/Berlin
# curl for the health check; tzdata so that the times of a logger in UTC (RaceBox) become the local time of TZ.
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl tzdata \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish ./
RUN mkdir -p /data && chown -R app:app /data && chmod 0770 /data
USER app
EXPOSE 8080
VOLUME ["/data"]
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/api/health || exit 1
ENTRYPOINT ["dotnet", "NsgLog.Web.dll"]
