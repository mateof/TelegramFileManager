#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

# Alpine base image (~110MB vs ~220MB Debian)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS base
WORKDIR /app
EXPOSE 80
EXPOSE 443

# Build argument to optionally include FFmpeg (default: true)
# Set to "false" to create a lighter image without video transcoding support
ARG INCLUDE_FFMPEG=true

# Set to "false" to leave out 7-Zip (about 3 MB): without it the server
# still extracts every format and creates zip / tar.gz, but not .7z
ARG INCLUDE_7ZIP=true

# Install ICU libraries for globalization support: the server runs with full
# globalization (DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false below), so .NET needs
# ICU for culture-aware string comparison and casing (file and folder names)
# Optionally install FFmpeg for video transcoding support (MKV, AVI, WMV, etc.)
# and 7-Zip to create .7z archives
RUN apk add --no-cache icu-libs && \
    if [ "$INCLUDE_FFMPEG" = "true" ]; then \
        apk add --no-cache ffmpeg; \
    fi && \
    if [ "$INCLUDE_7ZIP" = "true" ]; then \
        apk add --no-cache 7zip; \
    fi
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

# New web app (React SPA served at /app), built from ClientApp into
# /src/wwwroot/app. Plain static files: the same stage (and its cache) serves
# both image variants (full and -lite).
FROM node:22-alpine AS webapp
WORKDIR /src/ClientApp
# Manifests first, so npm ci stays cached until a package.json or the lockfile
# changes. Every npm workspace must be listed here (see ClientApp/package.json).
COPY ["ClientApp/package.json", "ClientApp/package-lock.json", "./"]
COPY ["ClientApp/apps/web/package.json", "apps/web/"]
COPY ["ClientApp/packages/api-client/package.json", "packages/api-client/"]
COPY ["ClientApp/packages/file-manager/package.json", "packages/file-manager/"]
COPY ["ClientApp/packages/ui/package.json", "packages/ui/"]
RUN npm ci --no-audit --no-fund
COPY ClientApp/ ./
# typecheck + vite build (into ../wwwroot/app) + chunk-cycle and size check
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
ARG BUILD_CONFIGURATION=Release
ARG VERSION=0.0.0.0
WORKDIR /src
COPY ["TelegramDownloader.csproj", "."]
RUN dotnet restore "TelegramDownloader.csproj"
COPY . .
WORKDIR "/src/."
RUN dotnet build "./TelegramDownloader.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
ARG VERSION=0.0.0.0
RUN dotnet publish "./TelegramDownloader.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false,InformationalVersion=$VERSION

FROM base AS final
WORKDIR /app

COPY --from=publish /app/publish .
# The built web app replaces the "not built" placeholder (Resources/app-not-built.html is still published)
COPY --from=webapp /src/wwwroot/app ./wwwroot/app
ENTRYPOINT ["dotnet", "TelegramDownloader.dll"]
