# syntax=docker/dockerfile:1
# Frameinator: one image with everything (the frame page, the setup page and the Immich integration).
#   docker build -t ssr-frameinator .

# The SDK stage runs on the build machine's own architecture and cross-compiles for the target, so multi-arch
# builds (amd64 + arm64) don't have to emulate the whole .NET build.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore from the project files alone, so this layer stays cached until a project file changes.
# (The Web project sets RequiresAspNetWebAssets so blazor.web.js survives this csproj-only restore.)
COPY SSR_Frameinator.Web/SSR_Frameinator.Web.csproj SSR_Frameinator.Web/
COPY SSR_Frameinator.Core/SSR_Frameinator.Core.csproj SSR_Frameinator.Core/
COPY SSR_Frameinator.Contracts/SSR_Frameinator.Contracts.csproj SSR_Frameinator.Contracts/
COPY SSR_Frameinator.ServiceDefaults/SSR_Frameinator.ServiceDefaults.csproj SSR_Frameinator.ServiceDefaults/
RUN dotnet restore SSR_Frameinator.Web/SSR_Frameinator.Web.csproj -a $TARGETARCH

COPY SSR_Frameinator.Web/ SSR_Frameinator.Web/
COPY SSR_Frameinator.Core/ SSR_Frameinator.Core/
COPY SSR_Frameinator.Contracts/ SSR_Frameinator.Contracts/
COPY SSR_Frameinator.ServiceDefaults/ SSR_Frameinator.ServiceDefaults/

# Shown in the UI (setup page footer, the frame's waiting screen) and logged at startup. The release workflow passes
# the tag's version and the commit; a local build is "0.0.0-dev". Declared here, after the restore, so changing them
# doesn't invalidate the cached restore layer.
ARG VERSION=0.0.0-dev
ARG COMMIT=
RUN dotnet publish SSR_Frameinator.Web/SSR_Frameinator.Web.csproj \
    -c Release -a $TARGETARCH --no-restore -o /app /p:UseAppHost=false \
    "/p:Version=$VERSION" "/p:SourceRevisionId=$COMMIT"

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# /data holds everything the setup page saves: settings.json (Immich address, the API key encrypted, albums,
# display options, the setup PIN encrypted) and the encryption keys. Mount a volume here. It's created owned by
# the image's non-root "app" user so a new named volume starts out writable.
RUN mkdir /data && chown $APP_UID /data

COPY --from=build /app .

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataPath=/data
EXPOSE 8080
USER $APP_UID

# No curl/wget in the runtime image: the app checks its own /health when started with --healthcheck.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD ["dotnet", "SSR_Frameinator.Web.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "SSR_Frameinator.Web.dll"]
