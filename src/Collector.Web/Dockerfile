# syntax=docker/dockerfile:1
# Image du front de démonstration. Build depuis la racine du dépôt :
#   docker build -f src/Collector.Web/Dockerfile -t collector/web:<version> .

# --- Build : SDK fixé à la version de global.json (build reproductible) ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.404@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Collector.Web/Collector.Web.csproj src/Collector.Web/
RUN dotnet restore src/Collector.Web/Collector.Web.csproj
COPY src/Collector.Web/ src/Collector.Web/
RUN dotnet publish src/Collector.Web/Collector.Web.csproj \
      -c Release --no-restore -o /app -p:UseAppHost=false

# --- Exécution : même image « chiseled » que les API (ni shell, ni gestionnaire de paquets), utilisateur non root ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS runtime
LABEL org.opencontainers.image.title="collector-web" \
      org.opencontainers.image.description="Collector.shop - front de démonstration" \
      org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector"
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# 8080 : pages et fichiers statiques (Service, Ingress) ; 8081 : sondes Kubernetes uniquement
ENV ASPNETCORE_HTTP_PORTS=8080;8081
EXPOSE 8080 8081
ENTRYPOINT ["dotnet", "Collector.Web.dll"]
