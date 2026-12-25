# Stage 1: Build React SPA (Vite)
FROM node:22-alpine AS frontend
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npm run build

# Stage 2: Build & publish ASP.NET Core 10 API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props global.json TradeCoreEngine.sln ./
COPY src/TradeCore.Domain/TradeCore.Domain.csproj src/TradeCore.Domain/
COPY src/TradeCore.Application/TradeCore.Application.csproj src/TradeCore.Application/
COPY src/TradeCore.Infrastructure/TradeCore.Infrastructure.csproj src/TradeCore.Infrastructure/
COPY src/TradeCore.Api/TradeCore.Api.csproj src/TradeCore.Api/
RUN dotnet restore src/TradeCore.Api/TradeCore.Api.csproj
COPY src/ src/
RUN dotnet publish src/TradeCore.Api/TradeCore.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3: Minimal production runtime serving API + SignalR + React SPA
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=backend /app/publish ./
COPY --from=frontend /src/web/dist ./wwwroot

ENV ASPNETCORE_ENVIRONMENT=Production \
    PORT=8000 \
    Database__AutoMigrateAndSeedOnStartup=true \
    Outbox__PollIntervalMs=360000

EXPOSE 8000
ENTRYPOINT ["dotnet", "TradeCore.Api.dll"]
