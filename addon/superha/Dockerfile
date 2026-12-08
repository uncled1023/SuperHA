ARG BUILD_FROM

# ---- Build: Home Assistant builds the add-on on your machine, compiling the release tagged
# v<add-on version> from GitHub. (The build context is only this folder, so the source has to
# come from the repository rather than ../../src.)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_VERSION
ARG SUPERHA_REPO=https://github.com/uncled1023/SuperHA.git
RUN git clone --depth 1 --branch "v${BUILD_VERSION}" "${SUPERHA_REPO}" /src
WORKDIR /src
RUN dotnet publish src/SuperHA.Server -c Release -o /app -p:UseAppHost=false \
 && find /app/runtimes -mindepth 1 -maxdepth 1 -type d ! -name 'linux-x64' ! -name 'linux-arm64' -exec rm -rf {} + \
 && rm -f /app/*.pdb

# ---- Run
FROM ${BUILD_FROM}
ARG BUILD_VERSION
WORKDIR /app
COPY --from=build /app /app

# SUPERHA_VERSION points the dashboard toggle at frontend/superha-eink.js from the same release tag.
ENV SUPERHA_VERSION=${BUILD_VERSION} \
    ASPNETCORE_URLS=http://0.0.0.0:8099 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_gcServer=0

ENTRYPOINT ["dotnet", "SuperHA.Server.dll"]
