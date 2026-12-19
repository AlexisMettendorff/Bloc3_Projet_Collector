# Collector.shop — POC Bloc 3

Prototype de la marketplace d'objets de collection entre particuliers **Collector.shop**
(projet « Superviser et assurer le développement des applications logicielles »).

## Prérequis

- SDK .NET **10.0.404** (version fixée par [`global.json`](global.json))
- Docker Desktop, Minikube, kubectl, Helm (pour le déploiement)

## Structure

```
src/
  Collector.Contracts/              Événements partagés entre services (ex. ItemPriceChanged)
  Collector.Catalog.Api/            API catalogue (ASP.NET Core, minimal APIs)
  Collector.Notifications.Api/      Abonnements, notifications + consommateur d'événements
tests/
  Collector.Catalog.UnitTests/
  Collector.Catalog.IntegrationTests/
deploy/k8s/                         Déploiement Minikube
load-tests/                         Tests de charge
docs/                               Livrables (processus, archi, expérimentation, remédiation)
.github/workflows/                  Pipeline CI/CD
```

## Commandes

```bash
dotnet build Collector.slnx
dotnet test Collector.slnx
dotnet run --project src/Collector.Catalog.Api
```

Sondes de santé : `GET /health/live`, `GET /health/ready`.
