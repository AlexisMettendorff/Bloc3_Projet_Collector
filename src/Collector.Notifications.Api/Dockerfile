# syntax=docker/dockerfile:1
# Image du service Notifications. Build depuis la racine du dépôt :
#   docker build -f src/Collector.Notifications.Api/Dockerfile -t collector/notifications-api:<version> .

# --- Build : SDK fixé à la version de global.json (build reproductible) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff AS build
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
# Images de base épinglées par empreinte (R-09) : un tag mobile ne peut plus changer le contenu sous nos pieds ;
# Dependabot propose chaque nouvelle empreinte dans une pull request qui repasse toute la CI.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS runtime
LABEL org.opencontainers.image.title="collector-notifications-api" \
      org.opencontainers.image.description="Collector.shop - service Notifications" \
      org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Collector.Notifications.Api.dll"]
