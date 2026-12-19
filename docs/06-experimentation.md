# 6. Expérimentation en bac à sable

> Phase 2 — Développement et déploiement : expérimentation et documentation
> Réalisée le 19/12/2026. Manifests et scripts : [`sandbox/`](../sandbox/).

## 6.1 Objectif

Avant de développer, vérifier que les **plateformes support** retenues dans l'architecture ([05-architecture.md](05-architecture.md)) s'installent, fonctionnent **ensemble** sur Kubernetes et tiennent les propriétés dont dépendent les exigences : chiffrement, disponibilité, absence de perte de données, moindre privilège.

| # | Technologie testée | Hypothèse à valider | Exigence / indicateur concerné |
|---|---|---|---|
| E1 | **Traefik** (Ingress) + **cert-manager** | Le trafic entrant est chiffré (TLS ≥ 1.2) avec des certificats émis et renouvelés automatiquement ; en-têtes de sécurité et limitation de débit applicables sans code | Sécurité (ind. 3), remplaçant d'Ingress NGINX |
| E2 | **PostgreSQL 18** via l'opérateur **CloudNativePG** | Bascule automatique en quelques secondes **sans perte** de transaction validée ; isolation des bases par service | Fiabilité/disponibilité (ind. 4), sécurité |
| E3 | **RabbitMQ 4** via **Cluster Operator** + **Messaging Topology Operator** | Un événement publié une fois est livré à N files (Notifications, anti-fraude) ; messages conservés si un consommateur est absent ou si un nœud tombe ; permissions minimales par service | US-06, US-07, EF-10 |
| E4 | **NetworkPolicies** appliquées par **Calico** | Seuls les flux autorisés atteignent la base, sans casser la réplication ni l'opérateur | Sécurité en profondeur |

Hors périmètre : le framework applicatif (.NET), la communication REST et les tests unitaires (non pertinents pour une expérimentation de plateforme). Keycloak et la stack d'observabilité seront validés lors du déploiement du POC.

## 6.2 Environnement de test

| Élément | Version / valeur |
|---|---|
| Poste | Windows 11 Home, 12 cœurs logiques, 15,3 Go RAM |
| Docker Desktop | moteur 26.1.1 (VM : 12 CPU, 7,4 Go) |
| Minikube | v1.38.0, profil `collector-sandbox`, driver `docker`, **CNI Calico**, 4 CPU, 6 Go, addon `metrics-server` |
| Kubernetes | v1.35.0 (1 nœud) |
| kubectl | v1.35.0 (celui de Docker Desktop, v1.29, est trop ancien : voir D2) |
| Helm | v4.1.1 |
| cert-manager | chart `jetstack/cert-manager` v1.22.0 |
| Traefik | chart `traefik/traefik` 43.3.1 (Traefik v3.8.2) |
| CloudNativePG | chart `cnpg/cloudnative-pg` 0.30.0 (opérateur 1.31.0), image `postgresql:18.7-system-trixie` |
| RabbitMQ | Cluster Operator v2.23.3, Messaging Topology Operator v1.20.6, RabbitMQ 4.3.4 |
| Outils de test | curl 8 et OpenSSL (Git for Windows), PerfTest 2.26.0, client Python `pika` 1.3.2, `pg_isready`/`psql` 18.7 |

## 6.3 Plateformes testées et leurs interactions

```mermaid
flowchart LR
    subgraph ingress["ns ingress"]
        T["Traefik 3.8"]
    end
    subgraph cm["ns cert-manager"]
        CM["cert-manager 1.22"]
        CA[("Secret AC<br/>collector-sandbox-ca")]
    end
    subgraph rs["ns rabbitmq-system"]
        RCO["Cluster Operator"]
        MTO["Topology Operator"]
    end
    subgraph cnpgs["ns cnpg-system"]
        CNPG["Opérateur CNPG"]
    end
    subgraph data["ns data : NetworkPolicies Calico"]
        PG[("PostgreSQL 18<br/>pg-1, pg-2, pg-3")]
    end
    subgraph msg["ns messaging"]
        RMQ[["RabbitMQ 4.3<br/>3 nœuds, files quorum"]]
    end
    subgraph app["ns collector, demo-tls"]
        W["whoami (témoin)"]
        P["pods sondes"]
    end

    CM -- "émet les certificats<br/>(Secrets TLS)" --> T
    CA -. "signe" .-> CM
    CM -- "certificat du webhook" --> MTO
    T -- "HTTPS → HTTP" --> W
    RCO -- "StatefulSet, Services" --> RMQ
    MTO -- "API HTTP de gestion :<br/>vhost, exchanges, files,<br/>bindings, users" --> RMQ
    CNPG -- "port 8000 : statut,<br/>pilotage de la bascule" --> PG
    P -- "5432 : autorisé seulement<br/>depuis ns tier=app" --> PG
```

Interactions vérifiées :

- **cert-manager → Traefik** : Traefik sert le Secret TLS que cert-manager crée à partir de l'annotation de l'Ingress (E1).
- **cert-manager → Messaging Topology Operator** : la variante `with-certmanager` du Topology Operator obtient le certificat de son *webhook* d'admission auprès de cert-manager. E1 est donc un **prérequis** de E3.
- **Opérateurs → services de données** : toute la topologie RabbitMQ (utilisateurs, permissions…) et les rôles PostgreSQL sont déclarés en YAML versionné, sans commande manuelle : c'est ce qui rend le déploiement reproductible dans la CI/CD.
- **Calico → CloudNativePG** : les NetworkPolicies doivent laisser passer la réplication entre instances et les appels de l'opérateur, sinon la haute disponibilité est compromise (E4).

## 6.4 Protocole et résultats

Toutes les commandes s'exécutent depuis la racine du dépôt, en PowerShell, avec `kubectl` 1.35.

### E0 — Création du cluster

```powershell
minikube start -p collector-sandbox --driver=docker --cni=calico --cpus=4 --memory=6144 --addons=metrics-server
helm repo add jetstack https://charts.jetstack.io
helm repo add traefik https://traefik.github.io/charts
helm repo add cnpg https://cloudnative-pg.github.io/charts
helm repo update
```

Pourquoi Calico : le CNI par défaut de Minikube **n'applique pas** les NetworkPolicies ; les objets seraient acceptés mais sans effet (fausse impression de sécurité).

### E1 — TLS et Ingress : Traefik + cert-manager

**Étapes**

```powershell
helm install cert-manager jetstack/cert-manager --version v1.22.0 -n cert-manager --create-namespace --set crds.enabled=true --wait
helm install traefik traefik/traefik --version 43.3.1 -n ingress --create-namespace -f sandbox/01-tls-ingress/traefik-values.yaml --wait
kubectl apply -f sandbox/01-tls-ingress/issuers.yaml -f sandbox/01-tls-ingress/tls-options.yaml -f sandbox/01-tls-ingress/whoami.yaml
kubectl wait --for=condition=Ready certificate/whoami-tls -n demo-tls --timeout=90s
kubectl get secret collector-sandbox-ca -n cert-manager -o jsonpath='{.data.ca\.crt}'   # décoder en base64 -> ca.crt
kubectl port-forward -n ingress svc/traefik 8443:443 8080:80
```

Chaîne de confiance : `ClusterIssuer` auto-signé → certificat d'**autorité interne** → `ClusterIssuer collector-ca` qui signe les certificats des Ingress (en production : `ClusterIssuer` ACME Let's Encrypt). `TLSOption default` : TLS ≥ 1.2, suites ECDHE/AEAD uniquement, SNI strict. Middlewares Traefik : en-têtes de sécurité et `rateLimit` (20 req/s en moyenne, rafale de 10).

**Résultats**

| Test | Méthode | Attendu | Obtenu | ✔ |
|---|---|---|---|:---:|
| T1.1 Chaîne de certificats | `curl --cacert ca.crt https://whoami.collector.local:8443/` puis sans `--cacert` | 200 avec la CA ; échec sans | 200 (`ssl_verify_result=0`) ; échec sans la CA | ✔ |
| T1.2 En-têtes de sécurité | `curl -D -` | HSTS, nosniff, anti-framing | `Strict-Transport-Security: max-age=31536000; includeSubDomains`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer` | ✔ |
| T1.3 Redirection HTTP | `curl http://…:8080/` | 301 vers HTTPS | `301 → https://whoami.collector.local/` | ✔ |
| T1.4 Certificat émis | `openssl s_client \| openssl x509` | Émis par l'AC interne, SAN correct | Émetteur `CN=Collector Sandbox CA`, SAN `DNS:whoami.collector.local`, validité 90 j, renouvellement programmé à J+60 | ✔ |
| T1.5 Versions TLS | `openssl s_client -tls1_1 / -tls1_2 / -tls1_3` | 1.1 refusé | TLS 1.1 : refusé ; TLS 1.2 : `ECDHE-RSA-AES128-GCM-SHA256` ; TLS 1.3 : `TLS_AES_128_GCM_SHA256` | ✔ |
| T1.6 SNI strict | `openssl s_client -servername inconnu.local` | Refus | Poignée de main refusée | ✔ |
| T1.7 Limitation de débit | 100 requêtes, 20 en parallèle | Une partie en 429 | 74 × `200`, 26 × `429` | ✔ |
| T1.8 Répartition de charge | 10 requêtes successives | Réparties sur les 2 replicas | 5 / 5 | ✔ |
| T1.9 Réémission automatique | Suppression du Secret TLS | Recréé sans intervention | Recréé en **0,5 s** | ✔ |

Temps d'installation : cert-manager 27 s, Traefik 12 s, certificats prêts en moins de 2 s.

### E2 — PostgreSQL haute disponibilité : CloudNativePG

**Étapes**

```powershell
helm install cnpg cnpg/cloudnative-pg --version 0.30.0 -n cnpg-system --create-namespace --wait
kubectl apply --server-side -f sandbox/02-postgresql/cluster.yaml
kubectl wait --for=condition=Ready cluster/pg -n data --timeout=600s
kubectl run pgclient -n data --image=ghcr.io/cloudnative-pg/postgresql:18.7-system-trixie --restart=Never --command -- sleep infinity
# Test de bascule : boucle d'écriture (sandbox/02-postgresql/failover-writer.sh) puis suppression du primaire
kubectl cp sandbox/02-postgresql/failover-writer.sh data/pgclient:/tmp/w.sh
kubectl exec -n data pgclient -- env PGPASSWORD=<mot de passe du secret pg-app> bash /tmp/w.sh 60    # terminal 1
kubectl delete pod pg-1 -n data                                                                      # terminal 2, ~10 s après
```

Configuration : 3 instances (1 primaire, 2 réplicas), **réplication synchrone** (`method: any, number: 1, dataDurability: required`), base `catalog` (propriétaire `catalog_app`), rôle `notifications_app` et base `notifications` déclarés en YAML (CRD `Database`).

**Résultats**

| Test | Attendu | Obtenu | ✔ |
|---|---|---|:---:|
| T2.0 Réplication synchrone active | Réplicas en mode synchrone | `synchronous_standby_names = ANY 1 (pg-1,pg-2,pg-3)`, réplicas en `sync_state = quorum` | ✔ |
| T2.1 Écriture par `catalog_app` sur `catalog` | OK | Table créée, ligne insérée | ✔ |
| T2.2 `catalog_app` → base `notifications` | Refus | `FATAL: permission denied for database "notifications"` (pas de privilège `CONNECT`) | ✔ |
| T2.3 `notifications_app` → base `catalog` | Refus | Refus identique | ✔ |
| T2.4 Écriture via le service `pg-ro` | Refus | `cannot execute INSERT in a read-only transaction` | ✔ |
| T2.5 Bascule : suppression du pod primaire pendant 1 insertion / 200 ms | Reprise en quelques secondes, aucune perte | **Indisponibilité en écriture ≈ 2,1 s** (dernier succès à +68 ms, reprise à +2 194 ms) ; 3 échecs sur 221 tentatives ; nouveau primaire `pg-3` ; **218 insertions confirmées = 218 lignes en base → RPO = 0** ; ancien primaire réintégré comme réplica | ✔ |

Le saut d'identifiant observé après la bascule (49 → 82) n'est pas une perte : PostgreSQL journalise les séquences par blocs de 32 valeurs, les valeurs réservées par l'ancien primaire sont abandonnées.

Temps : opérateur 13 s, cluster de 3 instances prêt en 54 s.

### E3 — Messagerie : RabbitMQ et ses opérateurs

**Étapes**

```powershell
kubectl apply -f https://github.com/rabbitmq/cluster-operator/releases/download/v2.23.3/cluster-operator.yml
kubectl apply -f https://github.com/rabbitmq/messaging-topology-operator/releases/download/v1.20.6/messaging-topology-operator-with-certmanager.yaml
kubectl apply -f sandbox/03-rabbitmq/cluster.yaml
kubectl wait --for=condition=AllReplicasReady rabbitmqcluster/rmq -n messaging --timeout=600s
kubectl apply -f sandbox/03-rabbitmq/topology.yaml
# Client de test : pod python:3.13-slim + pika, script monté par ConfigMap
kubectl create configmap amqp-check -n messaging --from-file=sandbox/03-rabbitmq/amqp-check.py
# Publication de charge (identifiants : secrets catalog-user-credentials / notifications-user-credentials)
kubectl run pt-pub -n messaging --image=pivotalrabbitmq/perf-test:2.26.0 --restart=Never --rm --attach -- `
  --uri amqp://<user>:<mdp>@rmq.messaging.svc:5672/collector -x 1 -y 0 -e catalog.events -t topic `
  -k item.price-changed --predeclared -C 10000 -f persistent -c 200 -s 512
kubectl exec -n messaging amqpclient -- python /s/amqp-check.py <uri> consume notifications.item-price-changed 20000
kubectl exec -n messaging rmq-server-0 -c rabbitmq -- rabbitmqctl list_queues -p collector name messages leader
```

Topologie déclarée : exchange `topic` `catalog.events` → files **quorum** `notifications.item-price-changed` et `fraud.item-price-changed` (clé `item.price-changed`), *dead-letter exchange* et file de messages en échec. Utilisateur `catalog` : écriture sur `catalog.events` uniquement ; utilisateur `notifications` : lecture de sa file uniquement ; aucun n'a le droit `configure`.

**Résultats**

| Test | Attendu | Obtenu | ✔ |
|---|---|---|:---:|
| T3.1 Topologie créée par l'opérateur | Objets prêts, files répliquées | 3 files quorum à 3 membres, leaders répartis sur 2 nœuds | ✔ |
| T3.2 Diffusion d'un événement (fan-out) | 1 publication → 1 message dans **chaque** file | 10 000 publiés → **10 000** dans `notifications.*` **et 10 000** dans `fraud.*` ; 0 en *dead-letter* | ✔ |
| T3.2b Débit et latence (persistant + *publisher confirms*, 512 o) | Largement supérieur au besoin v1 | **4 454 msg/s** ; latence de confirmation médiane 33,6 ms, p95 73,9 ms, p99 93,3 ms | ✔ |
| T3.3 Moindre privilège (4 cas) | `403 ACCESS_REFUSED` | `catalog` ne lit pas `notifications.*` ; `notifications` ne publie pas sur `catalog.events` ; `notifications` ne lit pas `fraud.*` ; `catalog` ne publie pas sur `amq.topic` | ✔ |
| T3.4 Consommation par Notifications | File vidée ; file anti-fraude intacte | 10 000 messages acquittés en 4,06 s ; `fraud.*` conserve **10 000** messages en attente de son consommateur (scénario 2 de l'US-07) | ✔ |
| T3.5 Perte du nœud leader de `fraud.*` pendant une publication de 5 000 messages | Pas de perte, réélection automatique | Nouveau leader élu (observé en ≤ 4,9 s) ; 5 000/5 000 publications confirmées ; `fraud.*` = **15 000** (10 000 + 5 000) → **0 perte** ; nœud revenu en 58 s | ✔ |

Temps : opérateurs 24 s, cluster de 3 nœuds 65 s, topologie 21 s.

### E4 — Isolation réseau : NetworkPolicies Calico

**Étapes**

```powershell
kubectl apply -f sandbox/04-network-policies/policies.yaml
kubectl run probe -n collector --image=ghcr.io/cloudnative-pg/postgresql:18.7-system-trixie --restart=Never --command -- sleep infinity
kubectl run probe -n demo-tls  --image=ghcr.io/cloudnative-pg/postgresql:18.7-system-trixie --restart=Never --command -- sleep infinity
kubectl exec -n collector probe -- pg_isready -h pg-rw.data.svc -t 3
kubectl exec -n demo-tls  probe -- pg_isready -h pg-rw.data.svc -t 3
```

Règles : refus par défaut sur le namespace `data`, puis autorisation de la réplication entre instances (5432, 8000), de l'opérateur (8000) et des namespaces étiquetés `collector.shop/tier=app` (5432).

**Résultats**

| Source | Avant | Après | ✔ |
|---|---|---|:---:|
| `collector/probe` (namespace applicatif) | accepté | **accepté** | ✔ |
| `demo-tls/probe` (autre namespace) | accepté | **pas de réponse** (délai dépassé) | ✔ |
| `data/pgclient` (même namespace, pod non autorisé) | accepté | **pas de réponse** | ✔ |
| Santé du cluster PostgreSQL | sain | sain, réplication `streaming` / `quorum` | ✔ |

## 6.5 Difficultés rencontrées

| # | Difficulté | Cause | Résolution | Enseignement pour le projet |
|---|---|---|---|---|
| D1 | Avertissement de Minikube au démarrage : registre `registry.k8s.io` injoignable | Coupure réseau transitoire | Vérification depuis le nœud (`curl` → 401, réponse normale) | Vérifier avant de conclure à un blocage |
| D2 | kubectl de Docker Desktop en v1.29 pour un cluster en v1.35 | Écart de 6 versions mineures (non supporté au-delà de ±1) | kubectl 1.35 (cache Minikube) | Fixer la version de kubectl dans la doc d'onboarding et en CI |
| D3 | `helm install traefik` refusé : `additional properties 'type' not allowed` | Le chart 43 valide ses valeurs par schéma JSON ; `service.type` est devenu `service.spec.type` | Valeurs corrigées. Les CRD avaient été installées malgré l'échec | Toujours épingler la version des charts et relire leurs notes de version |
| D4 | `TLSOption` refusée : namespace inexistant | Ordre d'application | Appliquer après l'installation de Traefik | Ordonner les dépendances dans la pipeline de déploiement |
| D5 | curl : `CERT_TRUST_REVOCATION_STATUS_UNKNOWN` | Le curl de Windows (Schannel) vérifie la révocation, impossible avec une AC interne sans liste de révocation | Option `--ssl-no-revoke` | Spécifique aux clients Windows avec une AC privée ; sans objet avec Let's Encrypt |
| D6 | PostgreSQL **19.0** déployé au lieu de 18 | Sans `imageName`, l'image par défaut dépend de la version de l'opérateur | Version fixée (`18.7`) ; le retour à une version majeure inférieure étant impossible, cluster et volumes recréés | **Toujours fixer les versions d'images** : une mise à jour d'opérateur ne doit pas changer la version majeure de la base |
| D7 | Avertissement : réplication non synchrone | Réplication **asynchrone** par défaut : une bascule peut perdre les dernières transactions | Réplication synchrone en quorum ; RPO = 0 vérifié en T2.5 | Indispensable pour des données financières ; coût : légère latence d'écriture |
| D8 | Erreurs YAML affichées par l'IDE sur les manifests | Mauvais schéma associé au fichier par l'éditeur | Aucune (faux positifs, manifests acceptés par l'API) | Valider en CI avec `kubeconform` et les schémas des CRD |
| D9 | `kubectl get bindings` → `MethodNotAllowed` | Conflit de nom avec la ressource native `Binding` | Nom complet `bindings.rabbitmq.com` | — |
| D10 | PerfTest renvoie `ACCESS_REFUSED` sur `configure` | PerfTest déclare toujours un exchange, même avec `--predeclared` | Client Python minimal sans déclaration de topologie | Les applications ne doivent pas déclarer de topologie : elle appartient à l'infrastructure (opérateur) |
| D11 | Compteurs de messages incohérents juste après consommation | Les statistiques des files quorum sont agrégées avec quelques secondes de retard | Nouvelle mesure après 5 s | Ne pas utiliser ces compteurs pour des assertions de test immédiates |

## 6.6 Limites de l'expérimentation

- **Un seul nœud Kubernetes** : la suppression d'un pod simule la panne d'une instance, pas celle d'une machine ou d'une zone. L'anti-affinité a été désactivée pour y loger 3 réplicas. En production (AKS), répartir les réplicas sur 3 zones de disponibilité.
- **Performances mesurées sur un poste de travail** : les débits (4 454 msg/s) et temps de bascule sont des ordres de grandeur, pas des engagements de capacité.
- **Accès par `port-forward`** et non par un vrai LoadBalancer ; le rate limiting est testé avec une seule IP source.
- **Autorité de certification interne** : l'émission ACME (Let's Encrypt), qui exige un domaine public, n'est pas testée.
- **T3.5** : la connexion du client n'était pas portée par le nœud supprimé. Si elle l'avait été, le client aurait dû se reconnecter : c'est le rôle de la tâche de publication de l'*outbox* (nouvelle tentative), à tester sur le POC.
- **E4** : seules les règles en entrée du namespace `data` sont testées (pas les règles de sortie, ni le namespace `messaging`). Le retrait de la règle de l'opérateur pendant 45 s n'a produit **aucun effet observable** (l'opérateur n'a pas réconcilié pendant la fenêtre) : test non concluant, règle conservée car c'est un prérequis documenté par CloudNativePG.
- Les mesures de temps incluent la latence des commandes `kubectl exec` (de l'ordre de 0,3 à 0,5 s).

## 6.7 Conclusion : décisions

| Technologie | Décision | Justification par les résultats |
|---|---|---|
| **Traefik** + **cert-manager** | **Adoptées** | TLS ≥ 1.2 imposé, certificats émis et réémis automatiquement (0,5 s), HSTS et rate limiting déclaratifs (T1.1 à T1.9). Remplacent Ingress NGINX, retiré par le projet Kubernetes |
| **CloudNativePG** / PostgreSQL 18 | **Adoptés, avec conditions** : version d'image fixée, réplication synchrone obligatoire | Bascule en ≈ 2 s sans perte de transaction (RPO = 0) ; isolation des bases par utilisateur native (T2.1 à T2.5) |
| PostgreSQL 19 | **Écarté pour la v1** | Version majeure sortie récemment ; la 18 offre plus d'un an de correctifs. Réévaluation au premier correctif mineur de la 19 |
| **RabbitMQ** + opérateurs | **Adoptés** | Fan-out vérifié (US-07), messages conservés sans consommateur et après perte d'un nœud (0 perte), débit très supérieur au besoin v1, permissions par service (T3.1 à T3.5). Topologie versionnée en YAML |
| PerfTest | **Écarté** pour les tests fonctionnels avec permissions minimales | Incompatible avec l'absence de droit `configure` (D10) ; conservé pour les tests de débit avec un compte dédié |
| **Calico** (NetworkPolicies) | **Adopté** | Isolation effective sans dégrader la réplication (E4) ; le CNI par défaut de Minikube ne l'applique pas |

**Conséquences sur le POC** : fixer les versions de toutes les images et de tous les charts ; déployer cert-manager **avant** le Topology Operator ; laisser la topologie RabbitMQ à l'opérateur (les services ne déclarent ni exchange ni file) ; implémenter la reconnexion et les nouvelles tentatives de publication dans l'*outbox*.

## 6.8 Nettoyage

```powershell
minikube delete -p collector-sandbox
```
