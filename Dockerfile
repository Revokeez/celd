
# ==========================================
# Stage 1: Build React frontend
# ==========================================
FROM node:22-alpine AS frontend-build

WORKDIR /app/client

COPY client/package*.json ./
RUN npm ci

COPY client/ ./
RUN npm run build


# ==========================================
# Stage 2: Build ASP.NET Core backend
# ==========================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build

WORKDIR /src

COPY server/Celd.Api/Celd.Api.csproj server/Celd.Api/

RUN dotnet restore server/Celd.Api/Celd.Api.csproj

COPY server/Celd.Api/ server/Celd.Api/

RUN dotnet publish server/Celd.Api/Celd.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore


# ==========================================
# Stage 3: Combine frontend and backend
# ==========================================
FROM backend-build AS combined

COPY --from=frontend-build /app/client/dist/ /app/publish/wwwroot/


# ==========================================
# Stage 4: Production runtime
# ==========================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

WORKDIR /app

COPY --from=combined /app/publish .

ENV ASPNETCORE_URLS=http://+:10000

EXPOSE 10000

ENTRYPOINT ["dotnet", "Celd.Api.dll"]
