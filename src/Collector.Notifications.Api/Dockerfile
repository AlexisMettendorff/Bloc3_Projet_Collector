# syntax=docker/dockerfile:1
# Image du service Notifications. Build depuis la racine du dépôt :
#   docker build -f src/Collector.Notifications.Api/Dockerfile -t collector/notifications-api:<version> .

# --- Build : SDK fixé à la version de global.json (build reproductible) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.404 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Collector.Contracts/Collector.Contracts.csproj src/Collector.Contracts/
COPY src/Collector.ServiceDefaults/Collector.ServiceDefaults.csproj src/Collector.ServiceDefaults/
COPY src/Collector.Notifications.Api/Collector.Notifications.Api.csproj src/Collector.Notifications.Api/
RUN dotnet restore src/Collector.Notifications.Api/Collector.Notifications.Api.csproj
COPY src/ src/
RUN dotnet publish src/Collector.Notifications.Api/Collector.Notifications.Api.csproj \
      -c Release --no-restore -o /app -p:UseAppHost=false

# --- Exécution : image « chiseled », utilisateur non root ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS runtime
LABEL org.opencontainers.image.title="collector-notifications-api" \
      org.opencontainers.image.description="Collector.shop - service Notifications" \
      org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Collector.Notifications.Api.dll"]
