# syntax=docker/dockerfile:1
# Image du service Catalog. Build depuis la racine du dépôt :
#   docker build -f src/Collector.Catalog.Api/Dockerfile -t collector/catalog-api:<version> .

# --- Build : SDK fixé à la version de global.json (build reproductible) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
# Restauration dans une couche séparée : réutilisée tant que les dépendances ne changent pas
COPY src/Collector.Contracts/Collector.Contracts.csproj src/Collector.Contracts/
COPY src/Collector.ServiceDefaults/Collector.ServiceDefaults.csproj src/Collector.ServiceDefaults/
COPY src/Collector.Catalog.Api/Collector.Catalog.Api.csproj src/Collector.Catalog.Api/
RUN dotnet restore src/Collector.Catalog.Api/Collector.Catalog.Api.csproj
COPY src/ src/
RUN dotnet publish src/Collector.Catalog.Api/Collector.Catalog.Api.csproj \
      -c Release --no-restore -o /app -p:UseAppHost=false

# --- Exécution : image « chiseled » (Ubuntu minimale : ni shell, ni gestionnaire de paquets), utilisateur non root ---
# Images de base épinglées par empreinte (R-09) : un tag mobile ne peut plus changer le contenu sous nos pieds ;
# Dependabot propose chaque nouvelle empreinte dans une pull request qui repasse toute la CI.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS runtime
LABEL org.opencontainers.image.title="collector-catalog-api" \
      org.opencontainers.image.description="Collector.shop - service Catalog" \
      org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Collector.Catalog.Api.dll"]
