# syntax=docker/dockerfile:1

# --- 1. Client: React + Vite -> web/dist ---
FROM node:24-alpine AS web
WORKDIR /web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

# --- 2. API: dotnet publish, client build goes into wwwroot ---
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Api/Api.csproj src/Api/
RUN dotnet restore src/Api/Api.csproj
COPY src/ src/
COPY content/ content/
COPY --from=web /web/dist/ src/Api/wwwroot/
RUN dotnet publish src/Api/Api.csproj -c Release -o /app --no-restore -p:OpenApiGenerateDocuments=false

# --- 3. Claude Code CLI: the official installer fetches the native binary of a pinned version ---
# The image holds only the binary. Authentication comes at run time from CLAUDE_CODE_OAUTH_TOKEN
# (a subscription token from `claude setup-token`); no token or API key is ever baked into the image.
FROM ubuntu:26.04 AS claude
ARG CLAUDE_CODE_VERSION=2.1.280
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
RUN curl -fsSL https://claude.ai/install.sh -o /tmp/install.sh \
    && bash /tmp/install.sh "$CLAUDE_CODE_VERSION" \
    && cp "$(readlink -f /root/.local/bin/claude)" /usr/local/bin/claude \
    && /usr/local/bin/claude --version

# --- 4a. Hosted site: Claude never runs there (Claude:Mode=Offline), so no CLI and a chiseled runtime ---
# A smaller image means a faster cold start after scaling to zero. "-extra" keeps ICU and time zones,
# so text handling is the same as in the full image. Chiseled images have no shell and run as non-root.
# Build: docker build --target site .
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS site
WORKDIR /app
# The base image already listens on 8080 (HTTP_PORTS).
ENV ASPNETCORE_ENVIRONMENT=Production \
    Claude__Mode=Offline
EXPOSE 8080
COPY --from=api /app ./
USER $APP_UID
ENTRYPOINT ["dotnet", "Api.dll"]

# --- 4b. Full runtime with the Claude CLI (default target: docker compose, local runs) ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    # The CLI keeps its settings under $HOME, which must be writable by the app user.
    HOME=/home/app \
    Claude__ExecutablePath=/usr/local/bin/claude \
    # The version is pinned by the image: no self-updates, no non-essential traffic.
    DISABLE_AUTOUPDATER=1 \
    CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1
EXPOSE 8080
COPY --from=claude /usr/local/bin/claude /usr/local/bin/claude
COPY --from=api /app ./
USER $APP_UID
ENTRYPOINT ["dotnet", "Api.dll"]
