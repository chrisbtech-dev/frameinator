# syntax=docker/dockerfile:1
# Frameinator Web (the frame page the tablet loads, plus the setup page). Build from the repository root:
#   docker build -f SSR_Frameinator.Web/Dockerfile -t ssr-frameinator-web .

# The SDK stage runs on the build machine's own architecture and cross-compiles for the target, so multi-arch
# builds (amd64 + arm64) don't have to emulate the whole .NET build.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore from the project files alone, so this layer stays cached until a project file changes.
COPY SSR_Frameinator.Web/SSR_Frameinator.Web.csproj SSR_Frameinator.Web/
COPY SSR_Frameinator.Contracts/SSR_Frameinator.Contracts.csproj SSR_Frameinator.Contracts/
COPY SSR_Frameinator.ServiceDefaults/SSR_Frameinator.ServiceDefaults.csproj SSR_Frameinator.ServiceDefaults/
RUN dotnet restore SSR_Frameinator.Web/SSR_Frameinator.Web.csproj -a $TARGETARCH

COPY SSR_Frameinator.Web/ SSR_Frameinator.Web/
COPY SSR_Frameinator.Contracts/ SSR_Frameinator.Contracts/
COPY SSR_Frameinator.ServiceDefaults/ SSR_Frameinator.ServiceDefaults/
RUN dotnet publish SSR_Frameinator.Web/SSR_Frameinator.Web.csproj \
    -c Release -a $TARGETARCH --no-restore -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# /data holds this app's Data Protection keys (setup page tokens), so a restart doesn't break an open setup
# page. Mount a volume here. Created owned by the non-root "app" user so a new named volume starts writable.
RUN mkdir /data && chown $APP_UID /data

COPY --from=build /app .

# services__api__http__0 tells the Web app where the API is (http://api:8080 in docker-compose.yml).
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataPath=/data
EXPOSE 8080
USER $APP_UID

# No curl/wget in the runtime image: the app checks its own /health when started with --healthcheck.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "SSR_Frameinator.Web.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "SSR_Frameinator.Web.dll"]
