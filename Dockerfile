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
COPY Directory.Build.props Directory.Packages.props global.json PerpArena.sln ./
COPY src/PerpArena.Domain/PerpArena.Domain.csproj src/PerpArena.Domain/
COPY src/PerpArena.Application/PerpArena.Application.csproj src/PerpArena.Application/
COPY src/PerpArena.Infrastructure/PerpArena.Infrastructure.csproj src/PerpArena.Infrastructure/
COPY src/PerpArena.Api/PerpArena.Api.csproj src/PerpArena.Api/
RUN dotnet restore src/PerpArena.Api/PerpArena.Api.csproj
COPY src/ src/
RUN dotnet publish src/PerpArena.Api/PerpArena.Api.csproj -c Release -o /app/publish --no-restore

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
ENTRYPOINT ["dotnet", "PerpArena.Api.dll"]
