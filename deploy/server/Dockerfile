# syntax=docker/dockerfile:1
# The Policy Server image (central-policy-server, design D3). Build it from the root of the repository:
#   docker build -f deploy/server/Dockerfile -t parental-control-server .
# Dockerfile.dockerignore next to this file keeps bin/, obj/, node_modules/ and dist/ of the host out of the build.

# 1. The web admin (web/admin, ADR 0009).
FROM node:22-bookworm-slim AS web
WORKDIR /src/web/admin
COPY web/admin/package.json web/admin/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/admin/ ./
RUN npm run build

# 2. The server. Only the server project and the Domain: the other projects are Windows only.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SERVER_VERSION=0.1.0
WORKDIR /src
COPY src/ParentalControl.Domain/ParentalControl.Domain.csproj src/ParentalControl.Domain/
COPY src/ParentalControl.Server/ParentalControl.Server.csproj src/ParentalControl.Server/
RUN dotnet restore src/ParentalControl.Server/ParentalControl.Server.csproj
COPY src/ParentalControl.Domain/ src/ParentalControl.Domain/
COPY src/ParentalControl.Server/ src/ParentalControl.Server/
RUN dotnet publish src/ParentalControl.Server/ParentalControl.Server.csproj -c Release -o /app --no-restore \
    -p:Version=${SERVER_VERSION} -p:UseAppHost=false

# 3. The runtime: no SDK, a non-root user, and one volume for all data.
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app ./
COPY --from=web /src/web/admin/dist ./admin
COPY deploy/server/pcserver /usr/local/bin/pcserver
# The base image sets ASPNETCORE_HTTP_PORTS=8080. The server opens its ports itself: HTTPS always, plain HTTP only
# with PCS_TRUSTED_PROXY (design D15).
ENV ASPNETCORE_HTTP_PORTS= \
    PCS_DATA_DIR=/data \
    PCS_HTTPS_PORT=8443 \
    PCS_HTTP_PORT=8080 \
    DOTNET_NOLOGO=1
# The folder must exist with its owner before VOLUME: a change after VOLUME is lost.
RUN chmod 0755 /usr/local/bin/pcserver \
    && mkdir -p /data \
    && chown "$APP_UID" /data \
    && chmod 0700 /data
VOLUME /data
USER $APP_UID
EXPOSE 8443
ENTRYPOINT ["dotnet", "/app/ParentalControl.Server.dll"]
