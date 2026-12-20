# Déploiement Kubernetes (Minikube)

Déploiement complet du POC sur un cluster Minikube : services applicatifs, PostgreSQL (CloudNativePG),
RabbitMQ (Cluster et Topology Operators), Keycloak, Traefik et cert-manager (TLS), NetworkPolicies (Calico),
HPA, PDB et observabilité (OpenTelemetry Collector, Prometheus, Grafana, Jaeger).
Choix et justifications : [docs/05-architecture.md](../../docs/05-architecture.md) ;
mise en œuvre et mesures : [docs/07-deploiement-montee-en-charge.md](../../docs/07-deploiement-montee-en-charge.md).

## Prérequis

Docker Desktop, Minikube ≥ 1.37, Helm ≥ 3.18, .NET SDK (pour construire les images).

```powershell
minikube start -p collector-sandbox --driver=docker --cni=calico --cpus=4 --memory=6144 --addons=metrics-server
```

## Déployer

Depuis la racine du dépôt :

```powershell
./deploy/k8s/deploy.ps1 -BuildImages     # première fois : construit puis charge les images dans Minikube
./deploy/k8s/deploy.ps1 -SkipPlatform    # redéploiement des applications seules
```

Le script est idempotent. Les mots de passe (PostgreSQL, RabbitMQ, Keycloak, Grafana) sont générés au premier
passage, stockés uniquement dans des Secrets Kubernetes et réutilisés ensuite ; aucun n'est versionné.

## Accéder aux services

```powershell
kubectl port-forward -n ingress svc/traefik 8443:443
curl.exe -k --resolve collector.local:8443:127.0.0.1 https://collector.local:8443/api/items
curl.exe -k --resolve auth.collector.local:8443:127.0.0.1 https://auth.collector.local:8443/realms/collector/.well-known/openid-configuration

kubectl port-forward -n observability svc/grafana 3000:80        # tableau de bord « Collector.shop – vue d'ensemble »
kubectl port-forward -n observability svc/jaeger 16686:16686     # traces
kubectl port-forward -n observability svc/prometheus 9090:80     # requêtes PromQL
```

Mot de passe Grafana (utilisateur `admin`) :

```powershell
kubectl get secret grafana-admin -n observability -o jsonpath='{.data.admin-password}' |
  ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_)) }
```

## Contenu

| Fichier | Rôle |
|---|---|
| `platform/traefik-values.yaml`, `platform/tls-options.yaml` | Ingress controller, redirection HTTPS, TLS ≥ 1.2, suites AEAD |
| `platform/cert-issuers.yaml` | AC interne (cert-manager) qui signe les certificats des Ingress |
| `platform/observability/` | Valeurs Helm de Prometheus, Grafana, OTel Collector ; Jaeger ; tableau de bord Grafana (as code) |
| `apps/00-namespaces.yaml` | Namespaces et niveaux Pod Security Admission (`restricted` pour les applications) |
| `apps/10-postgres.yaml` | Cluster CNPG (primaire + réplica synchrone), une base et un rôle par service ; archivage des WAL et sauvegarde quotidienne (plugin Barman Cloud) |
| `apps/13-backup-store.yaml` | Stockage S3 des sauvegardes (Versity Gateway), namespace `backup`, HTTPS par l'AC interne |
| `backup/restore-test.sh` | Test de restauration chronométré (RPO, RTO), à exécuter chaque mois |
| `apps/11-rabbitmq.yaml`, `apps/12-rabbitmq-topology.yaml` | Broker, vhost, exchanges, files quorum, DLX, un utilisateur par service (moindre privilège) |
| `apps/20-keycloak.yaml` | Keycloak, realm `collector` dérivé de `deploy/keycloak/collector-realm.json` **sans** les comptes ni le client de démonstration, puis configuré par `deploy/keycloak/configure-cluster.sh` |
| `apps/migrations/migrations.yaml` | Jobs de migration EF Core (`--migrate-only`), exécutés avant les réplicas |
| `apps/30-catalog.yaml`, `apps/31-notifications.yaml` | Deployments durcis, Services, HPA, PDB |
| `apps/40-ingress.yaml` | Ingress TLS, en-têtes de sécurité, limitation de débit |
| `apps/50-network-policies.yaml` | Refus par défaut des flux entrants, puis ouverture flux par flux |

## Écarts assumés par rapport à la cible de production

| Sujet | Minikube | Production |
|---|---|---|
| PostgreSQL | 2 instances, `dataDurability: preferred` | 3 instances sur 3 zones, `required` (RPO = 0) |
| RabbitMQ | 1 nœud | 3 nœuds (files quorum répliquées) |
| TLS vers PostgreSQL | `SSL Mode=Require` (chiffré, certificat non vérifié) | `VerifyFull` avec l'AC du cluster CNPG |
| Keycloak | Métadonnées OIDC lues en HTTP interne | mTLS interne (maillage de services) |
| Certificats publics | AC interne auto-signée | ACME (Let's Encrypt, défi DNS-01) |
| Flux sortants | Non restreints | Politiques egress (DNS, dépendances explicites) |
| Images | Chargées dans Minikube (`image load`) | Registre privé, images signées et scannées en CI |
