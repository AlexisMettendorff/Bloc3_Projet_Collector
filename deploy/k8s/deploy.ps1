<#
.SYNOPSIS
  Déploie le POC Collector.shop sur le cluster Minikube "collector-sandbox" (idempotent : relançable à volonté).

.DESCRIPTION
  1. Plateforme : cert-manager, Traefik, CloudNativePG, opérateurs RabbitMQ (versions épinglées).
  2. Observabilité : Prometheus, Grafana, OpenTelemetry Collector, Jaeger.
  3. Secrets : générés aléatoirement s'ils n'existent pas (jamais versionnés), recopiés dans chaque namespace qui en a besoin.
  4. Données et messagerie : PostgreSQL (CNPG), RabbitMQ et sa topologie (vhost, exchanges, files, utilisateurs).
  5. Keycloak : realm dérivé de deploy/keycloak/collector-realm.json sans comptes ni clients de démonstration,
     puis configuration idempotente (deploy/keycloak/configure-cluster.sh).
  6. Migrations EF Core (Jobs), puis services applicatifs et front, Ingress et NetworkPolicies (entrée et sortie,
     règles vers l'API Kubernetes générées selon l'adresse du cluster).
  Sécurité (docs/08) : AC interne recopiée pour les flux TLS internes (R-06), registres autorisés (R-09).

.EXAMPLE
  # Depuis la racine du dépôt, cluster déjà démarré (voir deploy/k8s/README.md) :
  ./deploy/k8s/deploy.ps1 -BuildImages
#>
[CmdletBinding()]
param(
    [string] $ClusterProfile = 'collector-sandbox',
    # Tag immuable : « minikube image load » ne remplace pas une image déjà chargée sous le même tag (incident D15)
    [string] $Version = '0.2.6',
    # Reconstruit les images avec le Docker de l'hôte avant de les charger dans Minikube
    [switch] $BuildImages,
    # Ne réinstalle pas les charts de plateforme et d'observabilité
    [switch] $SkipPlatform,
    # Haute disponibilité de Keycloak (R-10) : 2 pods. 1 sur un poste de moins de 16 Go de RAM (incident D14)
    [ValidateRange(1, 3)] [int] $KeycloakReplicas = 2
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$k8s = $PSScriptRoot

$kubectl = (Get-Command kubectl -ErrorAction SilentlyContinue).Source
if (-not $kubectl) {
    $kubectl = Join-Path $env:USERPROFILE '.minikube\cache\windows\amd64\v1.35.0\kubectl.exe'
}

function Write-Step([string] $message) {
    Write-Host ''
    Write-Host "==> $message" -ForegroundColor Cyan
}

# Exécute une commande native et s'arrête si elle échoue. Fonction simple (sans param) : les options
# comme -n ou -f sont transmises telles quelles à la commande au lieu d'être interprétées par PowerShell.
function Invoke-Native {
    # Seul le code de sortie fait foi : quand la sortie du script est redirigée, PowerShell 5.1 transforme
    # chaque ligne de stderr (ex. progression de « docker build ») en erreur, fatale avec « Stop ».
    $ErrorActionPreference = 'Continue'
    $exe, $rest = $args
    & $exe @rest
    if ($LASTEXITCODE -ne 0) { throw "Échec ($LASTEXITCODE) : $exe $($rest -join ' ')" }
}

function Invoke-Kubectl { Invoke-Native $kubectl @args }
function Invoke-Helm { Invoke-Native helm @args }

# Applique un manifest fourni sous forme de texte (ASCII uniquement : secrets, objets simples)
function Set-Manifest([string] $yaml) {
    $yaml | & $kubectl apply -f -
    if ($LASTEXITCODE -ne 0) { throw 'kubectl apply a échoué' }
}

# Sortie vers l'API Kubernetes pour les seuls pods qui en ont besoin (R-05) : les instances CNPG (gestionnaire
# d'instance, plugin de sauvegarde). Les adresses dépendent du cluster : IP du service kubernetes (avant
# traduction) et adresses réelles du serveur d'API (après traduction, celles que Calico voit), sur leurs ports.
function Set-ApiServerEgressPolicy {
    $svc = & $kubectl get service kubernetes -n default -o json | Out-String | ConvertFrom-Json
    $slices = & $kubectl get endpointslice -n default -l kubernetes.io/service-name=kubernetes -o json |
        Out-String | ConvertFrom-Json
    $rules = @("    - to: [{ ipBlock: { cidr: $($svc.spec.clusterIP)/32 } }]",
               "      ports: [{ port: $($svc.spec.ports[0].port), protocol: TCP }]")
    foreach ($slice in $slices.items) {
        foreach ($endpoint in $slice.endpoints) {
            foreach ($address in $endpoint.addresses) {
                $rules += "    - to: [{ ipBlock: { cidr: $address/32 } }]"
                $rules += "      ports: [{ port: $($slice.ports[0].port), protocol: TCP }]"
            }
        }
    }
    if ($rules.Count -lt 4) { throw "Adresse du serveur d'API introuvable" }
    Set-Manifest @"
apiVersion: networking.k8s.io/v1
kind: NetworkPolicy
metadata: { name: allow-apiserver, namespace: data }
spec:
  podSelector:
    matchExpressions: [{ key: cnpg.io/cluster, operator: Exists }]
  policyTypes: [Egress]
  egress:
$($rules -join "`n")
"@
}

# Crée (ou remplace) une ConfigMap à partir d'un fichier, sans transiter par le pipeline PowerShell
# (Windows PowerShell 5.1 réencoderait les caractères accentués).
function Set-ConfigMapFromFile([string] $name, [string] $namespace, [string] $key, [string] $path) {
    Invoke-Kubectl delete configmap $name -n $namespace --ignore-not-found
    Invoke-Kubectl create configmap $name -n $namespace "--from-file=$key=$path"
}

function New-Password([int] $length = 32) {
    $alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'.ToCharArray()
    $bytes = New-Object byte[] $length
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    -join ($bytes | ForEach-Object { $alphabet[$_ % $alphabet.Length] })
}

function Get-SecretValue([string] $name, [string] $namespace, [string] $key) {
    $exists = & $kubectl get secret $name -n $namespace --ignore-not-found -o name
    if (-not $exists) { return $null }
    $encoded = & $kubectl get secret $name -n $namespace -o "jsonpath={.data.$key}"
    if (-not $encoded) { return $null }
    [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded))
}

# Un identifiant partagé entre plusieurs namespaces (ex. mot de passe PostgreSQL : côté CNPG dans "data",
# côté application dans "collector"). La première copie trouvée fait foi ; sinon un mot de passe est généré.
function Set-SharedCredential {
    param([string] $username, [object[]] $targets)
    $password = $null
    foreach ($t in $targets) {
        $password = Get-SecretValue $t.Name $t.Namespace 'password'
        if ($password) { break }
    }
    if (-not $password) { $password = New-Password }

    foreach ($t in $targets) {
        $type = if ($t.ContainsKey('Type')) { $t.Type } else { 'Opaque' }
        # Le Topology Operator RabbitMQ n'importe que les Secrets qui portent son label
        $labels = 'app.kubernetes.io/managed-by: deploy.ps1'
        if ($t.Namespace -eq 'messaging') { $labels += ', rabbitmq.com/topology-operator: "true"' }
        # CNPG ne surveille que les Secrets qui portent ce label : sans lui, une rotation n'est pas appliquée (R-12)
        if ($t.Namespace -eq 'data') { $labels += ', cnpg.io/reload: "true"' }
        Set-Manifest @"
apiVersion: v1
kind: Secret
metadata:
  name: $($t.Name)
  namespace: $($t.Namespace)
  labels: { $labels }
type: $type
stringData:
  username: "$username"
  password: "$password"
"@
    }
}

# ---------------------------------------------------------------------------------------------------------
Write-Step "Contexte kubectl : $ClusterProfile"
Invoke-Native minikube -p $ClusterProfile status | Out-Null
Invoke-Kubectl config use-context $ClusterProfile

if (-not $SkipPlatform) {
    Write-Step 'Dépôts Helm'
    $repos = @{
        'jetstack'             = 'https://charts.jetstack.io'
        'traefik'              = 'https://traefik.github.io/charts'
        'cnpg'                 = 'https://cloudnative-pg.github.io/charts'
        'prometheus-community' = 'https://prometheus-community.github.io/helm-charts'
        'grafana'              = 'https://grafana.github.io/helm-charts'
        'open-telemetry'       = 'https://open-telemetry.github.io/opentelemetry-helm-charts'
    }
    foreach ($name in $repos.Keys) { Invoke-Helm repo add $name $repos[$name] --force-update | Out-Null }
    Invoke-Helm repo update | Out-Null

    Write-Step 'Plateforme : cert-manager, Traefik, CloudNativePG, opérateurs RabbitMQ'
    Invoke-Helm upgrade --install cert-manager jetstack/cert-manager --version v1.22.0 `
        -n cert-manager --create-namespace --set crds.enabled=true --wait
    Invoke-Helm upgrade --install traefik traefik/traefik --version 43.3.1 `
        -n ingress --create-namespace -f "$k8s\platform\traefik-values.yaml" --wait
    Invoke-Helm upgrade --install cnpg cnpg/cloudnative-pg --version 0.30.0 `
        -n cnpg-system --create-namespace --wait
    # Sauvegardes PostgreSQL (R-04) : plugin Barman Cloud (CNPG-I), certificats émis par cert-manager
    Invoke-Kubectl apply -f https://github.com/cloudnative-pg/plugin-barman-cloud/releases/download/v0.16.0/manifest.yaml
    Invoke-Kubectl rollout status deployment/barman-cloud -n cnpg-system --timeout=300s
    Invoke-Kubectl apply -f https://github.com/rabbitmq/cluster-operator/releases/download/v2.23.3/cluster-operator.yml
    Invoke-Kubectl apply -f https://github.com/rabbitmq/messaging-topology-operator/releases/download/v1.20.6/messaging-topology-operator-with-certmanager.yaml
    Invoke-Kubectl rollout status deployment/rabbitmq-cluster-operator -n rabbitmq-system --timeout=300s
    Invoke-Kubectl rollout status deployment/messaging-topology-operator -n rabbitmq-system --timeout=300s

    Write-Step 'Autorité de certification interne et politique TLS'
    Invoke-Kubectl apply -f "$k8s\platform\cert-issuers.yaml"
    Invoke-Kubectl wait certificate/collector-sandbox-ca -n cert-manager --for=condition=Ready --timeout=120s
    Invoke-Kubectl apply -f "$k8s\platform\tls-options.yaml"
}

Write-Step 'Namespaces (Pod Security Admission)'
Invoke-Kubectl apply -f "$k8s\apps\00-namespaces.yaml"
# R-09 : seules les images de Collector.shop sont admises dans les namespaces collector et identity
Invoke-Kubectl apply -f "$k8s\apps\05-admission-policy.yaml"

Write-Step 'Secrets (générés s''ils n''existent pas)'
# R-12 : sans chiffrement au repos, etcd conserve les Secrets en clair. Activation unique, hors de ce script
# (elle redémarre le plan de contrôle) : deploy/k8s/platform/encrypt-secrets.sh
$apiServer = & minikube -p $ClusterProfile ssh -- 'sudo cat /etc/kubernetes/manifests/kube-apiserver.yaml'
if ("$apiServer" -notmatch 'encryption-provider-config') {
    Write-Warning 'Secrets non chiffrés dans etcd : exécuter deploy/k8s/platform/encrypt-secrets.sh (R-12)'
}
Set-SharedCredential 'catalog_app' @(
    @{ Name = 'catalog-db-credentials'; Namespace = 'data'; Type = 'kubernetes.io/basic-auth' },
    @{ Name = 'catalog-db'; Namespace = 'collector' })
Set-SharedCredential 'notifications_app' @(
    @{ Name = 'notifications-db-credentials'; Namespace = 'data'; Type = 'kubernetes.io/basic-auth' },
    @{ Name = 'notifications-db'; Namespace = 'collector' })
Set-SharedCredential 'keycloak' @(
    @{ Name = 'keycloak-db-credentials'; Namespace = 'data'; Type = 'kubernetes.io/basic-auth' },
    @{ Name = 'keycloak-db'; Namespace = 'identity' })
Set-SharedCredential 'catalog' @(
    @{ Name = 'catalog-amqp-credentials'; Namespace = 'messaging' },
    @{ Name = 'catalog-amqp'; Namespace = 'collector' })
Set-SharedCredential 'notifications' @(
    @{ Name = 'notifications-amqp-credentials'; Namespace = 'messaging' },
    @{ Name = 'notifications-amqp'; Namespace = 'collector' })
Set-SharedCredential 'fraud' @(
    @{ Name = 'fraud-amqp-credentials'; Namespace = 'messaging' })
Set-SharedCredential 'admin' @(
    @{ Name = 'keycloak-admin'; Namespace = 'identity' })
# Clé d'accès S3 du stockage des sauvegardes : côté stockage (backup) et côté PostgreSQL (data)
Set-SharedCredential 'collector-backup' @(
    @{ Name = 'backup-s3'; Namespace = 'backup' },
    @{ Name = 'backup-s3'; Namespace = 'data' })

$grafanaPassword = Get-SecretValue 'grafana-admin' 'observability' 'admin-password'
if (-not $grafanaPassword) { $grafanaPassword = New-Password }
Set-Manifest @"
apiVersion: v1
kind: Secret
metadata:
  name: grafana-admin
  namespace: observability
  labels: { app.kubernetes.io/managed-by: deploy.ps1 }
stringData:
  admin-user: "admin"
  admin-password: "$grafanaPassword"
"@

if (-not $SkipPlatform) {
    Write-Step 'Observabilité : Jaeger, OpenTelemetry Collector, Prometheus, Grafana'
    $obs = "$k8s\platform\observability"
    Invoke-Kubectl apply -f "$obs\jaeger.yaml"
    Invoke-Helm upgrade --install otel-collector open-telemetry/opentelemetry-collector --version 0.185.0 `
        -n observability -f "$obs\otel-collector-values.yaml" --wait
    Invoke-Helm upgrade --install prometheus prometheus-community/prometheus --version 31.3.1 `
        -n observability -f "$obs\prometheus-values.yaml" --wait
    Set-ConfigMapFromFile 'grafana-dashboard-collector' 'observability' 'collector-overview.json' "$obs\dashboards\collector-overview.json"
    Invoke-Helm upgrade --install grafana grafana/grafana --version 10.5.15 `
        -n observability -f "$obs\grafana-values.yaml" --wait
    Invoke-Kubectl rollout status deployment/jaeger -n observability --timeout=180s
}

Write-Step "Images applicatives $Version"
$images = @(
    @{ Name = "collector/catalog-api:$Version"; Dockerfile = 'src/Collector.Catalog.Api/Dockerfile'; Context = $root },
    @{ Name = "collector/notifications-api:$Version"; Dockerfile = 'src/Collector.Notifications.Api/Dockerfile'; Context = $root },
    @{ Name = "collector/web:$Version"; Dockerfile = 'src/Collector.Web/Dockerfile'; Context = $root },
    # Keycloak pré-compilé : version propre, indépendante de celle des services
    @{ Name = 'collector/keycloak:26.8.3-2'; Dockerfile = 'deploy/keycloak/Dockerfile'; Context = "$root\deploy\keycloak" })
foreach ($image in $images) {
    # « docker images -q » : vide si l'image est absente, sans écrire sur stderr (fatal ici sous PowerShell 5.1)
    $exists = & docker images -q $image.Name
    if ($BuildImages -or -not $exists) {
        Invoke-Native docker build -f "$root\$($image.Dockerfile)" -t $image.Name $image.Context
    }
    Invoke-Native minikube -p $ClusterProfile image load $image.Name
}

Write-Step 'Sauvegardes : stockage objet S3 (HTTPS, AC interne)'
Invoke-Kubectl apply -f "$k8s\apps\13-backup-store.yaml"
Invoke-Kubectl wait certificate/backup-store-tls -n backup --for=condition=Ready --timeout=120s
Invoke-Kubectl rollout status deployment/backup-store -n backup --timeout=180s
# PostgreSQL vérifie le certificat du stockage : l'AC est recopiée dans le namespace data
$backupCa = & $kubectl get secret backup-store-tls -n backup -o 'jsonpath={.data.ca\.crt}'
if (-not $backupCa) { throw 'AC du stockage des sauvegardes introuvable' }
Set-Manifest @"
apiVersion: v1
kind: Secret
metadata:
  name: backup-store-ca
  namespace: data
  labels: { app.kubernetes.io/managed-by: deploy.ps1 }
data:
  ca.crt: $backupCa
"@

# R-06 : AC interne (certificat public seul, jamais la clé) recopiée là où des clients vérifient des serveurs
# internes : services et migrations (PostgreSQL, RabbitMQ, Keycloak), Keycloak (PostgreSQL), Traefik vers Keycloak,
# opérateur de topologie RabbitMQ (API de gestion en HTTPS)
$internalCa = & $kubectl get secret collector-sandbox-ca -n cert-manager -o 'jsonpath={.data.ca\.crt}'
if (-not $internalCa) { throw 'AC interne introuvable (secret collector-sandbox-ca)' }
foreach ($namespace in 'collector', 'identity', 'rabbitmq-system') {
    Set-Manifest @"
apiVersion: v1
kind: Secret
metadata:
  name: collector-ca
  namespace: $namespace
  labels: { app.kubernetes.io/managed-by: deploy.ps1 }
data:
  ca.crt: $internalCa
"@
}
Invoke-Kubectl patch deployment messaging-topology-operator -n rabbitmq-system `
    --patch-file "$k8s\platform\topology-operator-ca.yaml"
Invoke-Kubectl rollout status deployment/messaging-topology-operator -n rabbitmq-system --timeout=300s

Write-Step 'Données et messagerie : PostgreSQL (CNPG) et RabbitMQ'
Invoke-Kubectl apply -f "$k8s\apps\10-postgres.yaml"
Invoke-Kubectl apply -f "$k8s\apps\11-rabbitmq.yaml"
Invoke-Kubectl wait cluster.postgresql.cnpg.io/pg -n data --for=condition=Ready --timeout=600s
# R-04 : l'archivage continu doit fonctionner et une sauvegarde de base doit exister avant de continuer
Invoke-Kubectl wait cluster.postgresql.cnpg.io/pg -n data --for=condition=ContinuousArchiving --timeout=300s
$backupPhases = & $kubectl get backup.postgresql.cnpg.io -n data -o 'jsonpath={.items[*].status.phase}'
# Interpolation en chaîne : sans sauvegarde, la commande ne renvoie rien ($null) et « $null -notmatch » vaut faux
if (-not ("$backupPhases" -match '\bcompleted\b')) {
    $initialBackup = 'pg-initial-' + (Get-Date -Format 'yyyyMMddHHmmss')
    Set-Manifest @"
apiVersion: postgresql.cnpg.io/v1
kind: Backup
metadata: { name: $initialBackup, namespace: data }
spec:
  cluster: { name: pg }
  method: plugin
  pluginConfiguration: { name: barman-cloud.cloudnative-pg.io }
"@
    Invoke-Kubectl wait "backup.postgresql.cnpg.io/$initialBackup" -n data '--for=jsonpath={.status.phase}=completed' --timeout=600s
}
Invoke-Kubectl wait database.postgresql.cnpg.io --all -n data '--for=jsonpath={.status.applied}=true' --timeout=180s
Invoke-Kubectl wait rabbitmqcluster/rabbitmq -n messaging --for=condition=AllReplicasReady --timeout=600s
Invoke-Kubectl apply -f "$k8s\apps\12-rabbitmq-topology.yaml"
foreach ($kind in 'vhosts.rabbitmq.com', 'exchanges.rabbitmq.com', 'queues.rabbitmq.com', 'bindings.rabbitmq.com',
                  'users.rabbitmq.com', 'permissions.rabbitmq.com') {
    Invoke-Kubectl wait $kind --all -n messaging --for=condition=Ready --timeout=180s
}

Write-Step 'Identité : Keycloak'
# R-01 (docs/08) : le realm de cluster est dérivé du realm de développement (une seule source de vérité),
# sans les comptes de démonstration ni les clients à mot de passe direct, qui ne servent qu'en local.
function Test-DirectGrant($client) {
    $p = $client.PSObject.Properties['directAccessGrantsEnabled']
    $null -ne $p -and [bool] $p.Value
}
$realm = [IO.File]::ReadAllText("$root\deploy\keycloak\collector-realm.json", [Text.Encoding]::UTF8) | ConvertFrom-Json
$demoUsers = @(if ($realm.PSObject.Properties['users']) { $realm.users | ForEach-Object { $_.username } })
$demoClients = @($realm.clients | Where-Object { Test-DirectGrant $_ } | ForEach-Object { $_.clientId })
$realm.PSObject.Properties.Remove('users')
$realm.clients = @($realm.clients | Where-Object { -not (Test-DirectGrant $_) })
# R-11 : URL de retour HTTPS uniquement (plus de http://localhost du poste de développement) ; « webOrigins: + »
# se déduit alors des seules URL HTTPS restantes. Vérification de l'email obligatoire avant la première connexion.
foreach ($client in $realm.clients) {
    if ($client.PSObject.Properties['redirectUris']) {
        $client.redirectUris = @($client.redirectUris | Where-Object { $_ -like 'https://*' })
    }
}
$realm.verifyEmail = $true
$clusterRealm = $realm | ConvertTo-Json -Depth 32
if ($clusterRealm -match '"credentials"|"directAccessGrantsEnabled":\s*true|http://localhost|"verifyEmail":\s*false') {
    throw 'Le realm de cluster contient encore un réglage de développement (identifiants, mot de passe direct, localhost)'
}
$clusterRealmPath = Join-Path $env:TEMP 'collector-realm.cluster.json'
[IO.File]::WriteAllText($clusterRealmPath, $clusterRealm, (New-Object Text.UTF8Encoding $false))
Set-ConfigMapFromFile 'keycloak-realm' 'identity' 'collector-realm.json' $clusterRealmPath
Remove-Item $clusterRealmPath
Invoke-Kubectl apply -f "$k8s\apps\20-keycloak.yaml"
if ($KeycloakReplicas -ne 2) { Invoke-Kubectl scale deployment/keycloak -n identity "--replicas=$KeycloakReplicas" }
Invoke-Kubectl rollout status deployment/keycloak -n identity --timeout=600s

# Le realm n'est importé qu'à sa création : un realm existant est corrigé par kcadm (R-01 : retrait des comptes
# de démonstration ; R-03 : protection du realm d'administration). Script idempotent, exécuté dans le pod.
Write-Step 'Identité : configuration de Keycloak (kcadm)'
function Invoke-KeycloakConfiguration([string] $users, [string] $clients, [string] $realmJson) {
    # kcadm écrit sur stderr (« Logging into… ») : seul le code de sortie fait foi (voir Invoke-Native)
    $ErrorActionPreference = 'Continue'
    # Le realm dérivé accompagne le script (heredoc) : le fichier monté depuis la ConfigMap n'est rafraîchi
    # par le kubelet qu'après un délai. Encodage UTF-8 explicite pour le pipe vers kubectl.
    $OutputEncoding = New-Object Text.UTF8Encoding $false
    $script = "REALM_FILE=`$(mktemp /tmp/realm.XXXXXX)`ncat > `"`$REALM_FILE`" <<'COLLECTOR_REALM_EOF'`n" +
        $realmJson + "`nCOLLECTOR_REALM_EOF`n" +
        ([IO.File]::ReadAllText("$root\deploy\keycloak\configure-cluster.sh") -replace "`r", '')
    $script = $script -replace "`r", ''
    $script | & $kubectl exec -i -n identity deployment/keycloak -- bash -s -- $users $clients 2>&1 |
        ForEach-Object { Write-Host "$_" }
    if ($LASTEXITCODE -ne 0) { throw "Échec ($LASTEXITCODE) de la configuration de Keycloak" }
}
Invoke-KeycloakConfiguration ($demoUsers -join ',') ($demoClients -join ',') $clusterRealm

Write-Step 'Migrations EF Core'
Invoke-Kubectl delete job catalog-migrate notifications-migrate -n collector --ignore-not-found
Invoke-Kubectl apply -f "$k8s\apps\migrations\migrations.yaml"
Invoke-Kubectl wait job/catalog-migrate job/notifications-migrate -n collector --for=condition=Complete --timeout=300s

Write-Step 'Services applicatifs, Ingress et politiques réseau'
Invoke-Kubectl apply -f "$k8s\apps\30-catalog.yaml"
Invoke-Kubectl apply -f "$k8s\apps\31-notifications.yaml"
Invoke-Kubectl apply -f "$k8s\apps\32-web.yaml"
Invoke-Kubectl apply -f "$k8s\apps\40-ingress.yaml"
Set-ApiServerEgressPolicy
Invoke-Kubectl apply -f "$k8s\apps\50-network-policies.yaml"
# Une image retaguée à l'identique n'entraîne pas de nouveau déploiement : on force le redémarrage
Invoke-Kubectl rollout restart deployment/catalog-api deployment/notifications-api deployment/web -n collector
Invoke-Kubectl rollout status deployment/catalog-api -n collector --timeout=300s
Invoke-Kubectl rollout status deployment/notifications-api -n collector --timeout=300s
Invoke-Kubectl rollout status deployment/web -n collector --timeout=300s
Invoke-Kubectl wait certificate --all -n collector --for=condition=Ready --timeout=120s
Invoke-Kubectl wait certificate --all -n identity --for=condition=Ready --timeout=120s

Write-Step 'Déploiement terminé'
Invoke-Kubectl get pods -A -l 'app.kubernetes.io/part-of=collector'
Write-Host @"

Accès (dans un autre terminal) :
  kubectl port-forward -n ingress svc/traefik 8443:443
  curl.exe --resolve collector.local:8443:127.0.0.1 -k https://collector.local:8443/api/items
  Front (navigateur) : https://collector.local, voir « Front de démonstration » dans deploy/k8s/README.md
  Grafana : kubectl port-forward -n observability svc/grafana 3000:80   (admin / secret grafana-admin)
  Jaeger  : kubectl port-forward -n observability svc/jaeger 16686:16686
"@
