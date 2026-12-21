# Collector.shop — POC Bloc 3

Prototype de la marketplace d'objets de collection entre particuliers **Collector.shop**
(projet « Superviser et assurer le développement des applications logicielles »).

Fonctionnalité implémentée : **mise en vente d'un article et suivi de son prix** (US-01 à US-07,
voir [docs/04-exigences-backlog.md](docs/04-exigences-backlog.md)). Un changement de prix est enregistré par le
service Catalog, publié sur RabbitMQ via une *outbox* transactionnelle, puis transmis aux acheteurs qui suivent
l'article (service Notifications) et à la file du composant anti-fraude. Un **front de démonstration**
(`src/Collector.Web`) joue ce parcours dans le navigateur, sur le cluster.

## Prérequis

- SDK .NET **10.0.404** (version fixée par [`global.json`](global.json))
- Docker Desktop (PostgreSQL, RabbitMQ et Keycloak en local, Testcontainers pour les tests)
- Pour le déploiement : Minikube, kubectl **1.35**, Helm

## Démarrage local

```bash
dotnet tool restore                                       # dotnet-ef, ReportGenerator
docker compose -f deploy/local/compose.yaml up -d --wait  # PostgreSQL 18 (5432), RabbitMQ 4.3 (5672), Keycloak 26 (8081)
dotnet run --project src/Collector.Catalog.Api            # http://localhost:5261
dotnet run --project src/Collector.Notifications.Api      # http://localhost:5271
```

Les migrations sont appliquées au démarrage de chaque service (environnement `Development` uniquement).

- Documentation interactive des API : http://localhost:5261/scalar et http://localhost:5271/scalar
- Console Keycloak : http://localhost:8081 (admin / `dev-only-admin-pwd`), realm `collector`
- Console RabbitMQ : http://localhost:15672 (admin / `dev-only-rabbit-admin-pwd`), vhost `collector`
- Comptes de test : `alice` (vendeuse et acheteuse), `bob` (vendeur), `claire` (acheteuse) ; mot de passe `<nom>-dev-password`

La topologie RabbitMQ (exchange, files quorum, *dead-letter*, un utilisateur par service au moindre privilège) est
chargée depuis [`deploy/rabbitmq/definitions.json`](deploy/rabbitmq/definitions.json), le même fichier que les tests.
Après une mise à jour du dépôt qui modifie l'initialisation des bases, recréer le volume :
`docker compose -f deploy/local/compose.yaml down -v`.

Obtenir un jeton (client et comptes de démonstration, **uniquement en local** : ils sont retirés du realm déployé
dans le cluster, voir [docs/08](docs/08-audit-securite-remediation.md)) :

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
| `Collector.Catalog.IntegrationTests` | Intégration : API + PostgreSQL réel + validation JWT + publication RabbitMQ | WebApplicationFactory, Testcontainers |
| `Collector.Notifications.IntegrationTests` | Intégration : abonnements, consommateur RabbitMQ (idempotence, *dead-letter*), droits AMQP | WebApplicationFactory, Testcontainers |
| `Collector.AcceptanceTests` | Acceptation de bout en bout (critères Gherkin des US-01 à US-07) | Reqnroll |
| `Collector.Web.Tests` | Intégration de l'hôte du front : en-têtes de sécurité, 404 sans repli, configuration | WebApplicationFactory |
| `Collector.Testing` | Infrastructure partagée : APIs en mémoire, conteneurs, jetons JWT de test | — |
| `load-tests/` | Charge et élasticité (HPA), exécuté dans le cluster | k6 |

## Déploiement Kubernetes (Minikube)

```powershell
minikube start -p collector-sandbox --driver=docker --cni=calico --cpus=4 --memory=6144 --addons=metrics-server
./deploy/k8s/deploy.ps1 -BuildImages      # plateforme, observabilité, données, Keycloak, migrations, services
                                          # -KeycloakReplicas 1 sur un poste à moins de 8 Go libres
./load-tests/run-load-test.ps1            # test de charge k6 (lecture) + suivi de l'autoscaling
```

Vérifications et exploitation (bash ou Git Bash) :

```bash
deploy/k8s/platform/encrypt-secrets.sh    # une fois par cluster : Secrets chiffrés dans etcd
deploy/audit/smoke-test.sh                # parcours de bout en bout (--failover : sous panne)
deploy/audit/run-probes.sh                # 28 contrôles de sécurité, code de sortie 1 au premier écart
load-tests/run-write-test.sh 40           # scénario mixte 80/20 avec écritures authentifiées
deploy/k8s/backup/restore-test.sh         # restauration chronométrée (RPO, RTO)
deploy/k8s/rotate-credentials.sh catalog db   # rotation d'un mot de passe sans redémarrage
```

Front de démonstration : `https://collector.local`, après une préparation unique du poste (fichier `hosts`, AC
interne, port 443) ; comptes `vendeur-demo` et `acheteur-demo` créés par `deploy/k8s/demo-data.sh`. Il n'existe
que sur le cluster : il appelle les API par le même Ingress.

Détails, accès (front, Traefik, Grafana, Jaeger) et écarts avec la production : [deploy/k8s/README.md](deploy/k8s/README.md).
Mesures : [docs/07-deploiement-montee-en-charge.md](docs/07-deploiement-montee-en-charge.md).

## Intégration continue et sécurité

| Workflow | Déclencheur | Contrôles bloquants |
|---|---|---|
| [`ci.yml`](.github/workflows/ci.yml) | Push sur `main`, pull request vers `main` et `prod` | Secrets (Gitleaks, historique complet) ; build et tests, couverture ≥ 80 %, quality gate SonarQube Cloud ; CodeQL (C# et workflows) ; Trivy sur les manifests et Dockerfiles ; Trivy sur les 3 images (critique/haute corrigeable) + SBOM CycloneDX ; DAST OWASP ZAP authentifié sur les 2 API. Sur `main` uniquement : push des images vers GHCR, signature cosign sans clé et attestation du SBOM, puis promotion vers `test`. Sur les PR vers `prod` : contrôle de promotion (source `test`, contenu identique à une version de `main`) |
| [`nightly.yml`](.github/workflows/nightly.yml) | Chaque nuit | Nouvelles CVE dans les dépendances NuGet et les images reconstruites ; sondes sur la recette (job inactif tant qu'elle n'existe pas) |
| [`dependabot.yml`](.github/dependabot.yml) | Chaque lundi | Mises à jour groupées NuGet, images de base, actions GitHub (épinglées par SHA) |
| [`security-review.yml`](.github/workflows/security-review.yml) | Chaque trimestre | Ouvre l'issue de revue de sécurité avec sa [liste de contrôle](.github/security-review-checklist.md) |

Les mêmes contrôles tournent en local :

```bash
pre-commit install                      # Gitleaks + dotnet format avant chaque commit
deploy/ci/run-dast.sh zap-reports       # DAST : pile Docker Compose éphémère + ZAP (bash ou Git Bash)
```

Activation de SonarQube Cloud (secret `SONAR_TOKEN`, variables `SONAR_ORGANIZATION` et `SONAR_PROJECT_KEY`), portes et exceptions justifiées : [docs/02-devsecops-cicd.md § 2.5](docs/02-devsecops-cicd.md). Modèle de branches `dev` → `main` → `test` → `prod` : [§ 2.1](docs/02-devsecops-cicd.md#modèle-de-branches). Conformité de la chaîne au processus décrit : [§ 2.6](docs/02-devsecops-cicd.md#26-conformité-de-la-chaîne-au-processus-décrit). Mesures : [docs/01-indicateurs-qualite.md § 1.5](docs/01-indicateurs-qualite.md#15-mesures-effectuées-sur-le-poc).

## Structure

```
src/
  Collector.Contracts/              Événements partagés entre services (ItemPriceChanged, CatalogEvents)
  Collector.ServiceDefaults/        Socle commun : authentification Keycloak, sondes, Problem Details, RabbitMQ, OpenTelemetry
  Collector.Catalog.Api/            Service Catalog
    Domain/                         Règles métier (Item, Category, Commission, ContactInfoDetector)
    Features/                       Endpoints (minimal APIs) par fonctionnalité
    Infrastructure/                 EF Core, migrations, outbox et sa publication sur RabbitMQ
  Collector.Notifications.Api/      Service Notifications
    Domain/                         Abonnements, notifications
    Features/                       Endpoints (suivre un article, espace personnel)
    Messaging/                      Consommateur ItemPriceChanged (idempotent)
  Collector.Web/                    Front de démonstration : pages statiques (wwwroot, sans framework) et leur hôte
tests/                              Tests unitaires, d'intégration, d'acceptation + infrastructure partagée
deploy/                             Keycloak (realm, image), RabbitMQ (topologie), environnement local, Kubernetes, DAST (ci/), sondes d'audit (audit/)
.github/                            Workflows CI, nocturne et revue trimestrielle, Dependabot
sandbox/                            Expérimentation des plateformes (voir docs/06)
load-tests/                         Tests de charge k6 et leur exécution dans le cluster
docs/                               Livrables (processus, architecture, expérimentation, remédiation, démonstration) : voir docs/README.md
```
