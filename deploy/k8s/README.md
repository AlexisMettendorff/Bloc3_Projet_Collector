# Déploiement Kubernetes (Minikube)

Déploiement complet du POC sur un cluster Minikube : services applicatifs et front de démonstration, PostgreSQL (CloudNativePG),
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
./deploy/k8s/deploy.ps1 -SkipPlatform -KeycloakReplicas 1   # poste à moins de 8 Go libres (voir docs/07, D14)
```

Une seule fois par cluster, chiffrer les Secrets au repos dans etcd (redémarre le plan de contrôle, R-12) :

```bash
deploy/k8s/platform/encrypt-secrets.sh
```

Après le déploiement, vérifier le parcours et l'isolation (bash) :

```bash
deploy/audit/smoke-test.sh              # parcours authentifié de bout en bout, comptes temporaires supprimés à la fin
deploy/audit/smoke-test.sh --failover   # idem sous trafic, en supprimant un pod Keycloak puis un nœud RabbitMQ
deploy/audit/run-probes.sh              # 28 contrôles de sécurité (voir docs/08), code de sortie 1 au premier écart
```

Rotation d'un mot de passe applicatif, sans redémarrer les pods (à faire chaque trimestre) :

```bash
deploy/k8s/rotate-credentials.sh catalog db          # ou : notifications, amqp ; --reconnect pour le prouver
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

### Front de démonstration (navigateur)

Le front est servi sur `https://collector.local` par le même Ingress que les API. Le navigateur doit joindre
Traefik sur le port **443** : les URL de retour de Keycloak et l'origine autorisée (CORS) sont `https://collector.local`.

1. Fichier `C:\Windows\System32\drivers\etc\hosts` (éditeur lancé en administrateur), une fois :
   ```text
   127.0.0.1 collector.local auth.collector.local
   ```
2. Faire confiance à l'AC interne du bac à sable, une fois (magasin de l'utilisateur, sans droit administrateur) :
   ```powershell
   kubectl get secret collector-sandbox-ca -n cert-manager -o jsonpath='{.data.ca\.crt}' |
     ForEach-Object { [IO.File]::WriteAllBytes("$env:TEMP\collector-ca.crt", [Convert]::FromBase64String($_)) }
   Import-Certificate -FilePath "$env:TEMP\collector-ca.crt" -CertStoreLocation Cert:\CurrentUser\Root
   ```
   À retirer après la démonstration (`certmgr.msc`, *Autorités de certification racines de confiance*,
   « Collector Sandbox CA »).
3. Exposer Traefik sur le port 443 (terminal laissé ouvert) :
   ```powershell
   kubectl port-forward -n ingress svc/traefik 443:443
   ```
4. Créer les comptes et articles de démonstration (bash), puis ouvrir `https://collector.local` :
   ```bash
   deploy/k8s/demo-data.sh            # vendeur-demo et acheteur-demo, mot de passe aléatoire affiché une fois
   deploy/k8s/demo-data.sh --delete   # après l'enregistrement
   ```
   Vendeur et acheteur dans deux fenêtres séparées (fenêtre normale et fenêtre privée) : la session Keycloak est
   partagée entre les onglets d'une même fenêtre.

Mot de passe Grafana (utilisateur `admin`) :

```powershell
kubectl get secret grafana-admin -n observability -o jsonpath='{.data.admin-password}' |
  ForEach-Object { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($_)) }
```

## Contenu

| Fichier | Rôle |
|---|---|
| `platform/traefik-values.yaml`, `platform/tls-options.yaml` | Ingress controller, redirection HTTPS, TLS ≥ 1.2, suites AEAD |
| `platform/cert-issuers.yaml` | AC interne (cert-manager) qui signe les certificats des Ingress et des flux internes (PostgreSQL, RabbitMQ, Keycloak) |
| `platform/encrypt-secrets.sh` | Chiffrement des Secrets au repos dans etcd (clé hors du dépôt, dans `~/.minikube/files`) |
| `rotate-credentials.sh` | Rotation d'un mot de passe PostgreSQL ou RabbitMQ, appliquée par CNPG ou l'opérateur de topologie |
| `platform/topology-operator-ca.yaml` | Montage de l'AC interne dans l'opérateur de topologie RabbitMQ (API de gestion en HTTPS) |
| `apps/05-admission-policy.yaml` | Politique d'admission : seules les images du projet sont admises dans `collector` et `identity` |
| `platform/observability/` | Valeurs Helm de Prometheus, Grafana, OTel Collector ; Jaeger ; tableau de bord Grafana (as code) |
| `apps/00-namespaces.yaml` | Namespaces et niveaux Pod Security Admission (`restricted` pour les applications) |
| `apps/10-postgres.yaml` | Cluster CNPG (primaire + réplica synchrone), une base et un rôle par service ; archivage des WAL et sauvegarde quotidienne (plugin Barman Cloud) |
| `apps/13-backup-store.yaml` | Stockage S3 des sauvegardes (Versity Gateway), namespace `backup`, HTTPS par l'AC interne |
| `backup/restore-test.sh` | Test de restauration chronométré (RPO, RTO), à exécuter chaque mois |
| `apps/11-rabbitmq.yaml`, `apps/12-rabbitmq-topology.yaml` | Broker à 3 nœuds en AMQPS, vhost, exchanges, files quorum, DLX, un utilisateur par service (moindre privilège) |
| `apps/20-keycloak.yaml` | Keycloak, realm `collector` dérivé de `deploy/keycloak/collector-realm.json` **sans** les comptes ni le client de démonstration, puis configuré par `deploy/keycloak/configure-cluster.sh` |
| `apps/migrations/migrations.yaml` | Jobs de migration EF Core (`--migrate-only`), exécutés avant les réplicas |
| `apps/30-catalog.yaml`, `apps/31-notifications.yaml` | Deployments durcis, Services, HPA, PDB |
| `apps/32-web.yaml` | Front de démonstration : pages statiques, 2 réplicas, PDB, sondes sur un port de gestion non exposé, aucun flux sortant |
| `demo-data.sh` | Comptes de démonstration (mot de passe aléatoire, supprimables) et 6 articles, pour la vidéo et la soutenance |
| `apps/40-ingress.yaml` | Ingress TLS (API, puis le front sur `/`), en-têtes de sécurité, limitation de débit |
| `apps/50-network-policies.yaml` | Refus par défaut des flux entrants et sortants, puis ouverture flux par flux, par namespace et rôle de pod |

## Écarts assumés par rapport à la cible de production

| Sujet | Minikube | Production |
|---|---|---|
| PostgreSQL | 2 instances, `dataDurability: preferred` | 3 instances sur 3 zones, `required` (RPO = 0) |
| Keycloak | 2 réplicas, 1 sur un poste limité (`-KeycloakReplicas`) | 2 réplicas minimum |
| TLS interne | Vérifié par l'AC interne (PostgreSQL `VerifyFull`, AMQPS, Keycloak HTTPS) | Idem, plus mTLS (maillage de services) pour authentifier les clients au niveau réseau |
| Certificats publics | AC interne auto-signée | ACME (Let's Encrypt, défi DNS-01) |
| Images | Chargées dans Minikube (`image load`), registre contrôlé à l'admission | GHCR, images signées (cosign) et signature vérifiée à l'admission |
| Alertes | Visibles dans Alertmanager | Envoyées vers Teams |
| Secrets | Chiffrés dans etcd avec une clé locale (secretbox) ; rotation par script | Chiffrement KMS v2 (Azure Key Vault) ; coffre-fort de secrets (External Secrets Operator) |
