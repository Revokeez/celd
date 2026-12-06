# One container: the ASP.NET Core API also serves the built React client from wwwroot.
# Same origin for both, so the SameSite=Strict cookies and the no-CORS design hold in production.
#
#   docker build --build-arg GIT_SHA=$(git rev-parse HEAD) -t celd:$(git rev-parse --short HEAD) .
#
# On Render, GIT_SHA can be left out: the app falls back to RENDER_GIT_COMMIT (see /api/version).

# ---- Stage 1: React client ---------------------------------------------------------------------
FROM node:22-alpine AS frontend-build
WORKDIR /app/client
COPY client/package.json client/package-lock.json ./
RUN npm ci
COPY client/ ./
RUN npm run build

# ---- Stage 2: ASP.NET Core API ------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src
COPY server/Celd.Api/Celd.Api.csproj server/Celd.Api/packages.lock.json server/Celd.Api/
# --locked-mode: fail instead of silently resolving different package versions than CI tested.
RUN dotnet restore server/Celd.Api/Celd.Api.csproj --locked-mode
COPY server/Celd.Api/ server/Celd.Api/
RUN dotnet publish server/Celd.Api/Celd.Api.csproj -c Release -o /app/publish --no-restore
COPY --from=frontend-build /app/client/dist/ /app/publish/wwwroot/

# ---- Stage 3: runtime ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=backend-build /app/publish .

ARG GIT_SHA=unknown
ENV Build__Commit=$GIT_SHA \
    ASPNETCORE_URLS=http://+:10000
LABEL org.opencontainers.image.revision=$GIT_SHA

# The base image's non-root user.
USER $APP_UID
EXPOSE 10000
ENTRYPOINT ["dotnet", "Celd.Api.dll"]
