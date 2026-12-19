# Collector.shop — POC Bloc 3

Prototype de la marketplace d'objets de collection entre particuliers **Collector.shop**
(projet « Superviser et assurer le développement des applications logicielles »).

Fonctionnalité implémentée : **mise en vente d'un article et suivi de son prix** (US-01 à US-04,
voir [docs/04-exigences-backlog.md](docs/04-exigences-backlog.md)).

## Prérequis

- SDK .NET **10.0.404** (version fixée par [`global.json`](global.json))
- Docker Desktop (PostgreSQL et Keycloak en local, Testcontainers pour les tests)
- Pour le déploiement : Minikube, kubectl **1.35**, Helm

## Démarrage local

```bash
dotnet tool restore                                   # dotnet-ef, ReportGenerator
docker compose -f deploy/local/compose.yaml up -d     # PostgreSQL 18 (5432) + Keycloak 26 (8081)
dotnet run --project src/Collector.Catalog.Api        # http://localhost:5261, migrations appliquées au démarrage
```

- Documentation interactive de l'API : http://localhost:5261/scalar
- Console Keycloak : http://localhost:8081 (admin / `dev-only-admin-pwd`), realm `collector`
- Comptes de test : `alice` (vendeuse et acheteuse), `bob` (vendeur), `claire` (acheteuse) ; mot de passe `<nom>-dev-password`

Obtenir un jeton (client de démonstration `collector-cli`, à désactiver en production) :

```bash
curl -s -d grant_type=password -d client_id=collector-cli -d username=alice -d password=alice-dev-password \
  http://localhost:8081/realms/collector/protocol/openid-connect/token
```

## Tests

```bash
dotnet test Collector.slnx --settings tests/coverage.runsettings --results-directory TestResults
dotnet reportgenerator "-reports:TestResults/**/coverage.cobertura.xml" "-targetdir:TestResults/report" \
  "-classfilters:-Microsoft.AspNetCore.OpenApi.Generated*;-System.*"
```

| Projet | Type | Outils |
|---|---|---|
| `Collector.Catalog.UnitTests` | Unitaires (règles métier RG-01 à RG-12) | xUnit |
| `Collector.Catalog.IntegrationTests` | Intégration (API + PostgreSQL réel + validation JWT) | WebApplicationFactory, Testcontainers |
| `Collector.Catalog.AcceptanceTests` | Acceptation (critères Gherkin des US) | Reqnroll |

## Structure

```
src/
  Collector.Contracts/              Événements partagés entre services (ItemPriceChanged)
  Collector.Catalog.Api/            Service Catalog
    Domain/                         Règles métier (Item, Category, Commission, ContactInfoDetector)
    Features/                       Endpoints (minimal APIs) par fonctionnalité
    Infrastructure/                 EF Core, outbox, migrations
    Security/                       Authentification Keycloak (JWT) et politiques d'autorisation
  Collector.Notifications.Api/      Abonnements, notifications + consommateur d'événements
tests/                              Tests unitaires, d'intégration, d'acceptation + infrastructure partagée
deploy/                             Keycloak (realm), environnement local, Kubernetes
sandbox/                            Expérimentation des plateformes (voir docs/06)
load-tests/                         Tests de charge
docs/                               Livrables (processus, architecture, expérimentation, remédiation)
```
