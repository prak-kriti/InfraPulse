# syntax=docker/dockerfile:1
# Multi-stage build for the two ASP.NET Core hosts. Build context: repository root.
#   docker build -f deploy/dotnet.Dockerfile --build-arg PROJECT=InfraPulse.Api -t infrapulse/api .
#   docker build -f deploy/dotnet.Dockerfile --build-arg PROJECT=InfraPulse.Portal -t infrapulse/portal .
ARG PROJECT=InfraPulse.Api

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
# Restore first (cached layer): only build metadata and project files.
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/global.json backend/
COPY backend/src/InfraPulse.Domain/*.csproj backend/src/InfraPulse.Domain/
COPY backend/src/InfraPulse.Application/*.csproj backend/src/InfraPulse.Application/
COPY backend/src/InfraPulse.Infrastructure/*.csproj backend/src/InfraPulse.Infrastructure/
COPY backend/src/InfraPulse.Api/*.csproj backend/src/InfraPulse.Api/
COPY backend/src/InfraPulse.Portal/*.csproj backend/src/InfraPulse.Portal/
RUN dotnet restore backend/src/${PROJECT}/${PROJECT}.csproj
COPY backend/src backend/src
COPY fixtures fixtures
RUN dotnet publish backend/src/${PROJECT}/${PROJECT}.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG PROJECT
WORKDIR /app
COPY --from=build /out .
# Writable runtime folders for the non-root "app" user (uploads, data-protection keys, logs).
RUN mkdir -p /app/storage /app/logs && chown -R $APP_UID /app/storage /app/logs \
    && ln -s /app/${PROJECT}.dll /app/entry.dll
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
EXPOSE 8080
# No curl in the base image: probe /health with bash's /dev/tcp.
HEALTHCHECK --interval=15s --timeout=5s --start-period=40s --retries=5 \
  CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n" >&3 && head -1 <&3 | grep -q " 200 "'
ENTRYPOINT ["dotnet", "/app/entry.dll"]
