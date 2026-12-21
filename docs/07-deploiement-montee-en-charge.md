# 7. Déploiement, observabilité et montée en charge

> Critère 5 de la grille : déployer le POC sur un orchestrateur, de façon sécurisée, observable et élastique,
> et le démontrer par des mesures. Procédure : [deploy/k8s/README.md](../deploy/k8s/README.md).
> Mesures réalisées le 19/12/2026 sur Minikube (profil `collector-sandbox`, 4 vCPU, 6 Go, CNI Calico).

## 7.1 Ce qui est déployé

```mermaid
flowchart LR
    client([Navigateur, client HTTPS]) --> traefik
    subgraph ingress
        traefik["Traefik 3<br/>TLS ≥ 1.2, en-têtes, rate limit"]
    end
    subgraph collector["collector (PSA restricted)"]
        catalog["catalog-api ×2..5<br/>HPA, PDB"]
        notif["notifications-api ×2..4<br/>HPA, PDB"]
        web["web ×2<br/>front de démonstration, PDB"]
    end
    subgraph identity["identity (PSA restricted)"]
        kc[Keycloak 26]
    end
    subgraph data
        pg[("PostgreSQL 18<br/>CNPG : primaire + réplica synchrone")]
    end
    subgraph messaging
        mq[["RabbitMQ 4.3<br/>files quorum, DLX"]]
    end
    subgraph observability
        otel[OTel Collector] --> prom[Prometheus] --> graf[Grafana]
        otel --> jaeger[Jaeger]
    end
    traefik --> catalog & notif & web & kc
    catalog -->|TLS| pg
    notif -->|TLS| pg
    kc --> pg
    catalog -->|outbox| mq -->|ItemPriceChanged| notif
    catalog & notif -. OTLP .-> otel
```

| Couche | Composant | Version épinglée | Rôle |
|---|---|---|---|
| Entrée | Traefik (chart 43.3.1), cert-manager v1.22.0 | 3.x | HTTPS, redirection HTTP → HTTPS, certificats émis par une AC interne |
| Applications | `catalog-api`, `notifications-api` | 0.2.6 | Images *chiseled* .NET 10 (sans shell ni gestionnaire de paquets), 137 Mo |
| Front | `web` (ajouté le 21/12/2026) | 0.2.6 | Pages statiques servies par un hôte ASP.NET Core minimal, même image de base *chiseled* (124 Mo) ; sondes sur un port de gestion (8081) absent du Service |
| Données | CloudNativePG (chart 0.30.0) | PostgreSQL 18.7 | Une base et un rôle par service ; réplication synchrone |
| Messagerie | RabbitMQ Cluster et Topology Operators v2.23.3 / v1.20.6 | RabbitMQ 4.3.4 | 3 nœuds, files *quorum* répliquées, AMQPS seul (5671) ; topologie déclarée en CRD (vhost, exchanges, files, utilisateurs, permissions) |
| Identité | Keycloak, image `collector/keycloak:26.8.3-2` | 26.8.3 | 2 réplicas (paramètre `-KeycloakReplicas`), HTTPS interne. Image pré-compilée, base épinglée par empreinte (`kc.sh build` dans [deploy/keycloak/Dockerfile](../deploy/keycloak/Dockerfile)) : démarrage `--optimized`, système de fichiers en lecture seule ; realm dérivé du dépôt sans comptes de démonstration, puis configuré par kcadm (R-01, R-03 de [08](08-audit-securite-remediation.md)) |
| Sauvegardes | Plugin Barman Cloud v0.16.0, Versity Gateway 1.12.0 (S3) | — | Archivage continu des WAL et sauvegarde quotidienne de PostgreSQL vers un stockage S3 isolé, en HTTPS ; restauration testée (R-04 de [08](08-audit-securite-remediation.md)) |
| Observabilité | OTel Collector (chart 0.185.0), Prometheus (31.3.1), Grafana (10.5.15), Jaeger | Jaeger 2.20.0 | Traces, métriques, tableau de bord provisionné *as code* |

Un seul script, [`deploy/k8s/deploy.ps1`](../deploy/k8s/deploy.ps1), enchaîne les étapes dans l'ordre des
dépendances, et attend à chaque fois l'état prêt :

1. plateforme ;
2. observabilité ;
3. secrets ;
4. stockage des sauvegardes, PostgreSQL (archivage vérifié, première sauvegarde réussie) et RabbitMQ ;
5. Keycloak, puis sa configuration par kcadm ;
6. migrations ;
7. services et front, Ingress et politiques réseau.

Il est **idempotent** : il a été relancé 5 fois pendant la mise au point, sur un cluster partiellement déployé, sans nettoyage manuel sauf dans le cas D3 (§ 7.5).

**Migrations.** Elles sont exécutées par des **Jobs** dédiés (même image, option `--migrate-only`) avant le déploiement des réplicas. Si plusieurs réplicas migraient au démarrage, ils entreraient en concurrence sur le schéma.

## 7.2 Sécurité du déploiement

| Mesure | Mise en œuvre | Vérification |
|---|---|---|
| Secrets hors du dépôt | Mots de passe aléatoires de 32 caractères générés par `deploy.ps1` au premier passage, stockés uniquement dans des Secrets Kubernetes, puis réutilisés | Aucun secret de cluster dans Git ; les mots de passe `dev-only-*` ne servent qu'en local |
| Secrets protégés (R-12) | Secrets **chiffrés au repos dans etcd** ([`encrypt-secrets.sh`](../deploy/k8s/platform/encrypt-secrets.sh)) ; identifiants des API **montés en fichiers** (pas de variables d'environnement), relus à chaque connexion ; rotation sans redémarrage ([`rotate-credentials.sh`](../deploy/k8s/rotate-credentials.sh)) | 0 Secret en clair sur 73, lu directement dans etcd ; rotation PostgreSQL et RabbitMQ vérifiée, 0 redémarrage |
| Moindre privilège des données | Un rôle PostgreSQL par service ; un utilisateur RabbitMQ par service, sans droit `configure` (catalog : écriture sur `catalog.events` uniquement ; notifications : lecture de sa seule file) | Testé en intégration (refus AMQP 403) |
| Pods durcis | Pod Security Admission `restricted` sur `collector` et `identity` : non-root, `allowPrivilegeEscalation: false`, capabilities supprimées, seccomp `RuntimeDefault`, système de fichiers en lecture seule (Keycloak compris depuis l'étape CI de sécurité), UID et GID ≥ 10000 (pas de collision avec un utilisateur de l'hôte), limites CPU, mémoire et stockage éphémère, jeton de compte de service non monté | Pods admis ; tout pod non conforme est refusé ; `trivy config` : 0 constat sur les manifests (exceptions justifiées dans `.trivyignore.yaml`, voir [02 § 2.5](02-devsecops-cicd.md)) |
| Isolation réseau | 32 NetworkPolicies : refus par défaut des flux **entrants et sortants** (DNS seul autorisé en sortie), puis ouverture flux par flux, filtrée par namespace **et** rôle de pod (`app.kubernetes.io/component`) : seuls les pods des API et des migrations atteignent PostgreSQL, seul `ingress` atteint les API et le front (qui ne joint rien), seules les API atteignent Keycloak et RabbitMQ, seuls les pods PostgreSQL atteignent le stockage des sauvegardes (R-05 de [08](08-audit-securite-remediation.md)) | `run-probes.sh` : 28 contrôles, 0 écart ; parcours de bout en bout par `smoke-test.sh` ; le test de charge a eu besoin d'une ouverture explicite (§ 7.4) |
| Chiffrement | TLS en entrée (Traefik, TLS ≥ 1.2, suites AEAD, `sniStrict`) ; TLS interne vérifié par une AC unique (cert-manager) : PostgreSQL en `VerifyFull`, AMQPS, Keycloak en HTTPS (R-06). Télémétrie OTLP encore en clair (A-14, correction R-14) | En-têtes HSTS et `nosniff` présents ; `nosniff` et `Cross-Origin-Resource-Policy` sont aussi posés par les services eux-mêmes (constat OWASP ZAP), donc sans dépendre de l'Ingress |
| Exposition minimale | Ingress limité aux routes publiques des API et aux pages du front (`/`, sans repli : tout chemin inconnu répond 404) ; pour Keycloak, seuls `/realms/collector` et `/resources` sont exposés (console d'administration non exposée) ; limitation de débit (50 req/s par IP, 20 sur Keycloak) | — |
| Disponibilité | 2 réplicas minimum (API, Keycloak), RabbitMQ à 3 nœuds, `PodDisruptionBudget`, sondes *startup*, *readiness* et *liveness* | Le PDB autorise une seule interruption volontaire à la fois ; `smoke-test.sh --failover` : perte d'un Keycloak puis d'un nœud RabbitMQ sous trafic, 0 erreur sur 36 requêtes |
| Sauvegardes | Archivage continu des WAL (`archive_timeout` 60 s), sauvegarde quotidienne, rétention 30 jours ; stockage dans un namespace séparé, accès HTTPS vérifié par l'AC interne | Restauration chronométrée par [`restore-test.sh`](../deploy/k8s/backup/restore-test.sh) : RPO 11 s, RTO 47 s, puis RPO 0 s, RTO 90 s après le passage au TLS interne |
| Admission des images | `ValidatingAdmissionPolicy` sur `collector` et `identity` : seules les images du projet et l'image de sonde épinglée par empreinte sont admises ; images signées par cosign dans la CI (R-09) | `nginx`, `ghcr.io/attacker/…` et une image non épinglée sont refusées |
| Détection | Alertmanager et 8 règles d'alerte (connexions en échec, verrouillages, 429, 5xx, outbox, messages rejetés) ; événements Keycloak exportés en métriques (R-08) | Force brute rejouée : alertes `ConnexionsEnEchecEnSerie` et `ComptesVerrouilles` actives |

## 7.3 Observabilité

Les services sont instrumentés avec OpenTelemetry (code commun dans `Collector.ServiceDefaults`) et exportent en
OTLP vers le Collector. Celui-ci achemine les traces vers Jaeger et les métriques vers Prometheus. Changer de
backend, par exemple pour Azure Monitor en production, ne demande aucune modification du code des services.

### Trace distribuée de bout en bout

Le contexte de trace W3C (`traceparent`) est conservé dans la table d'outbox, puis propagé dans les en-têtes AMQP. Une requête HTTP et ses effets asynchrones forment ainsi **une seule trace**, même quand la publication a lieu plus tard. Le tableau ci-dessous reproduit la trace relevée dans Jaeger pour un changement de prix (US-04 → US-06), première requête après le démarrage des pods :

| Service | Opération | Début (ms) | Durée (ms) |
|---|---|---:|---:|
| catalog-api | `PATCH /api/items/{id}/price` | 0 | 1 102 |
| catalog-api | `postgresql` (lecture de l'article) | 298 | 371 |
| catalog-api | `postgresql` (article + historique + outbox, une transaction) | 994 | 66 |
| catalog-api | `outbox publish` | 2 081 | 64 |
| catalog-api | `publish catalog.events:item.price-changed` | 2 085 | 59 |
| notifications-api | `deliver catalog.events:item.price-changed` | 2 151 | 522 |
| notifications-api | `postgresql` ×5 (idempotence, abonnés, notifications) | 2 180 | < 5 chacune |

La trace montre aussi ce qui coûte du temps. Les 1,1 s de la première requête viennent de l'ouverture des connexions : TLS PostgreSQL, puis récupération des clés de signature de Keycloak, visible sous forme de spans `GET`. En régime établi, les requêtes de lecture prennent 3 ms (§ 7.4). Le délai entre l'écriture et la publication, environ 1 s ici, correspond à l'intervalle de scrutation de l'outbox. La notification est disponible pour l'acheteuse **1,5 s** après le changement de prix.

### Métriques et tableau de bord

Le tableau de bord « Collector.shop – vue d'ensemble » est versionné dans
[`dashboards/collector-overview.json`](../deploy/k8s/platform/observability/dashboards/collector-overview.json) et
provisionné automatiquement. Ses 14 panneaux sont regroupés en 4 rangées :

| Rangée | Signaux |
|---|---|
| API (signaux d'or) | Débit, latence p95 (avec la ligne de l'objectif de 300 ms), taux de 5xx, détail par route et par code |
| Chaîne événementielle | Délai outbox → confirmation du broker (p50, p95), messages publiés, échecs, messages consommés par résultat (`processed`, `duplicate`, `rejected`, `failed`), profondeur de chaque file RabbitMQ |
| Élasticité | Réplicas actuels et souhaités de l'HPA, CPU et mémoire par pod |
| Dépendances | Connexions PostgreSQL par base, retard de réplication, pool Npgsql |

Les métriques métier (`collector_items_submitted_total{status}`, `collector_notifications_created_total`…)
s'ajoutent aux métriques techniques. Elles permettent de répondre à des questions produit, par exemple la part d'annonces bloquées par le contrôle automatique (RG-08).

Chaque requête du tableau de bord a été exécutée contre Prometheus pour vérifier qu'elle renvoie des séries. Cette vérification a révélé trois erreurs :
- CNPG était collecté deux fois ;
- l'étiquette `queue` de RabbitMQ n'existait pas avant l'activation des métriques par objet ;
- le cAdvisor de Minikube n'expose pas l'étiquette `container`.

## 7.4 Montée en charge (HPA)

### Configuration

| | catalog-api | notifications-api |
|---|---|---|
| Réplicas | 2 à 5 | 2 à 4 |
| Cible | 70 % du CPU demandé (requête : 100 m, limite : 500 m) | idem |
| Montée | Immédiate, +2 pods par 15 s au plus | idem |
| Descente | Après 120 s de stabilisation, −1 pod par minute | idem |

La montée est rapide et la descente prudente, pour ne pas retirer de capacité pendant un pic irrégulier. Le seuil de 70 % laisse une marge avant la saturation, ce que demande l'indicateur 4.

### Protocole

Le scénario k6 [`catalog-browse.js`](../load-tests/k6/catalog-browse.js) simule la navigation anonyme dans le catalogue, le trafic dominant d'une marketplace :
- liste filtrée par catégorie ;
- fiche d'un article une fois sur deux ;
- débit montant de 10 à 150 itérations/s en 1 min, palier de 3 min, puis redescente.

Le test est lancé par [`run-load-test.ps1`](../load-tests/run-load-test.ps1) **dans le cluster**, contre le Service :
- la machine hôte et son port-forward ne limitent pas la mesure ;
- la limitation de débit de Traefik, 50 req/s par IP, est contournée, sinon c'est elle qui serait mesurée.

Cela exige une NetworkPolicy temporaire, créée avec le namespace `load-testing` puis supprimée avec lui. C'est une preuve que l'isolation réseau est effective.

### Résultats

| Mesure | Passage 1 (départ à 2 réplicas) | Passage 2 (départ à 5 réplicas) | Objectif |
|---|---:|---:|---|
| Requêtes | 39 063 | 39 121 | — |
| Débit moyen | 130 req/s | 130 req/s | — |
| Latence p50 / p95 / p99 | 2,7 / **3,7** / 5,1 ms | 2,8 / **3,9** / 5,5 ms | p95 < 300 ms ✅ |
| Latence maximale | 301 ms | 530 ms | — |
| Taux d'erreur | **0 %** | **0 %** | < 1 % ✅ |
| Seuils k6 | Tous tenus (Job `Complete`) | Tous tenus | — |

Chronologie de l'HPA au passage 1 (relevé toutes les 15 s et événements `SuccessfulRescale`) :

| t | CPU moyen / requête | Réplicas | Événement |
|---:|---:|---:|---|
| 0 à 45 s | 35 % | 2 | Montée du débit |
| 61 s | 69 % | 2 | Juste sous la cible |
| 106 s | 160 % | 2 → **4** | Cible dépassée : +2 pods |
| 122 s | 160 % | 4 → **5** | Maximum atteint |
| 167 à 320 s | 174 % puis 74 % | 5 | Charge absorbée ; la latence ne bouge pas |
| +4 min après la fin | 4 % | 5 → 4 → 3 → 2 | Descente d'un pod par minute après la stabilisation |

### Analyse

1. **L'élasticité fonctionne de bout en bout.** Entre le premier relevé au-dessus de la cible et le maximum de 5 réplicas, il s'est écoulé moins de 30 s. Une partie de ce délai vient de la fenêtre de mesure du serveur de métriques, qui publie une moyenne sur environ 1 min. Aucune requête n'a échoué pendant l'ajout des pods, et le p95 est resté sous 4 ms.
2. **L'HPA a réagi avant toute dégradation visible.** À 174 % de la requête CPU, chaque pod consommait environ 170 m sur une limite de 500 m : la limite n'était pas atteinte. C'est le comportement voulu : on ajoute de la capacité avant la saturation.
3. **Axe d'amélioration : la requête CPU est sous-dimensionnée.** Avec 100 m demandés, le service franchit la cible dès 65 req/s par pod, alors qu'il en supporte bien plus sans perte de latence. En production, il faudra calibrer la requête sur la consommation mesurée en régime nominal, soit environ 150 à 200 m, pour ne pas lancer des pods inutiles. On pourra aussi ajouter une métrique de débit (req/s par pod via Prometheus Adapter ou KEDA), plus directement liée à la charge qu'un pourcentage de CPU.
4. **Le maximum de 5 réplicas est atteint dès 130 req/s.** C'est suffisant pour un POC, mais la cible de production doit être fixée d'après la volumétrie attendue de la marketplace. Le goulot suivant sera PostgreSQL. Le tableau de bord suit déjà les connexions par base et le pool Npgsql : au-delà de 5 réplicas × 20 connexions, il faudra un pooler (PgBouncer, intégré à CNPG).
5. **Limite du protocole.** Ce scénario ne couvre que la lecture. Le scénario mixte de l'indicateur 4 (80 % de lectures, 20 % d'écritures authentifiées) fait l'objet de la section suivante.

### Scénario mixte : écritures authentifiées (20/12/2026)

**Protocole.** Le scénario [`catalog-mixed.js`](../load-tests/k6/catalog-mixed.js) reprend la navigation précédente
pour 80 % des itérations. Les 20 % restantes sont des écritures authentifiées, à parts égales :
- création d'un article (US-02, détecteur RG-07 compris) ;
- baisse de prix d'un article du même vendeur (US-04 : historique, événement dans l'outbox, une transaction).

[`run-write-test.sh`](../load-tests/run-write-test.sh) prépare et vérifie le test :
- **vendeurs temporaires** : créés par l'API d'administration de Keycloak, avec un mot de passe aléatoire, puis
  supprimés avec leurs articles. Leur nombre est calculé pour rester à 15 écritures par minute et par vendeur,
  la moitié de la limite par utilisateur (R-07) : c'est la latence qui est mesurée, pas la limite ;
- **connexion comme le front** : chaque vendeur se connecte par Authorization Code + PKCE via Traefik. Le realm du
  cluster n'a plus de client à mot de passe direct (R-01). Les jetons (5 min) sont rafraîchis pendant le test, à
  des instants étalés pour ne pas créer de rafale sur Keycloak ;
- **suivi pendant le test** : HPA et nombre de messages de l'outbox en attente, toutes les 15 s ;
- **contrôle après le test** : délai de vidage de l'outbox, et **un événement publié par changement de prix**.

Même profil de débit qu'en lecture : montée en 1 min, palier de 3 min, redescente.

**Résultats** au débit de 40 itérations/s, soit environ 39 requêtes/s dont 7 écritures/s :

| Mesure | Passage 1 | Passage 2 | Objectif |
|---|---:|---:|---|
| Requêtes (dont écritures) | 11 949 (2 015) | 11 943 (2 097) | — |
| Écriture p50 / p95 / p99 | 6,3 / **11,7** / 67,8 ms | 6,1 / **8,8** / 14,3 ms | p95 < 500 ms ✅ |
| Création d'article / changement de prix, p95 | — | 8,4 / 9,1 ms | — |
| Lecture p95 | 6,6 ms | 6,0 ms | < 300 ms ✅ |
| Latence maximale | 1,55 s | 158 ms | — |
| Taux d'erreur | **0 %** | **0 %** | < 1 % ✅ |
| Échecs de connexion ou de rafraîchissement des jetons | 0 | 0 | 0 |
| Réplicas de catalog-api | 2 → 3 | 2 | — |
| Outbox : vidée après la fin du test | en 1 s | en 1 s | — |
| Changements de prix / événements publiés | 963 / 963 | 1 027 / 1 027 | Égalité |

**Analyse.**
1. **L'écriture coûte environ 1,5 fois la lecture** (p95 de 8,8 à 11,7 ms contre 6 ms), du fait de la transaction,
   de la validation et de l'écriture dans l'outbox. La marge reste de deux ordres de grandeur sur l'objectif.
2. **L'outbox suit le rythme.** Au plus 5 messages étaient en attente pendant le palier, et la file est vide 1 s
   après la fin du test. Aucun événement ne manque : un événement publié pour chaque changement de prix.
3. **Le maximum de 1,55 s du passage 1 coïncide avec l'ajout du 3e pod.** Comme pour la première requête tracée
   au § 7.3, les premières requêtes d'un pod ouvrent leurs connexions (TLS PostgreSQL, clés de Keycloak, AMQPS). Le
   p99 du passage 1 (68 ms) en porte la trace ; au passage 2, sans ajout de pod, le maximum est de 158 ms. Piste :
   ouvrir ces connexions au démarrage, avant que le pod soit déclaré prêt.
4. **Capacité du bac à sable : 100 itérations/s n'ont pas tenu, et ce n'est pas l'application qui a cédé.** Au
   premier essai (100 itérations/s, 80 vendeurs), le nœud Minikube est passé `NotReady` après 2 min. La charge du nœud
   est montée à 34, presque tous les composants ont redémarré, PostgreSQL compris, et 25 % des requêtes ont échoué
   (incident D20). Le même hôte fait tourner 5 réplicas d'API, 3 nœuds RabbitMQ, 2 PostgreSQL, Keycloak,
   l'observabilité et k6. Ce résultat ne dit rien de la capacité de l'application en production. Il confirme la
   limite déjà rencontrée (D14) : la campagne à pleine charge demande un environnement de recette dimensionné.
5. **Écart avec la charge de référence** de l'indicateur 4 (100 utilisateurs virtuels). Le test utilise un modèle
   ouvert, exprimé en itérations par seconde, qui ne ralentit pas quand le système ralentit. Il est plus exigeant
   qu'un nombre fixe d'utilisateurs, mais 40 itérations/s restent en dessous de la charge de référence. La mesure à
   pleine charge est reportée à la recette.

## 7.5 Incidents de mise au point

| # | Symptôme | Cause | Correction | Enseignement |
|---|---|---|---|---|
| D1 | `helm upgrade traefik` refusé : `additional properties 'logs' not allowed` | Le schéma du chart 43 renomme `logs.access` en `accessLog` | Valeurs corrigées, puis toutes les valeurs validées par `helm template` avant de relancer | Valider les valeurs hors cluster avant d'installer |
| D2 | OTel Collector en `CrashLoopBackOff` | L'option `resource_to_telemetry_conversion` de l'exporteur Prometheus est désactivée par un *feature gate* dans les versions récentes | Option retirée : `service.name` devient l'étiquette `job`, les autres attributs restent dans `target_info` (sans explosion de cardinalité) | Lire les journaux du pod avant de modifier la configuration |
| D3 | Release Helm bloquée en `pending-install` | Script interrompu pendant un `--wait` | `helm uninstall`, puis relance | Un déploiement interrompu peut laisser un verrou ; le script idempotent permet de repartir proprement |
| D4 | Utilisateurs RabbitMQ refusés par le webhook | Le Topology Operator n'importe que les Secrets qui portent le label `rabbitmq.com/topology-operator=true` | Label ajouté par `deploy.ps1` aux Secrets du namespace `messaging` | Contrôle de sécurité de l'opérateur : il ne peut pas lire n'importe quel Secret |
| D5 | Source Jaeger en erreur dans Grafana | Jaeger 2.21+ ne sert plus l'API HTTP interne (`/api/services`) qu'utilise Grafana 12.3 | Jaeger épinglé en 2.20.0 après test de 4 versions (404 en 2.21 et 2.22, 200 en 2.20) | Tester la compatibilité entre composants, pas seulement chaque version isolément |
| D6 | Services nommés `Collector.Catalog.Api` au lieu de `catalog-api` dans les traces | `AddService()` écrasait la variable `OTEL_SERVICE_NAME` | Le code relit `OTEL_SERVICE_NAME` (le commentaire l'annonçait déjà) ; images passées en 0.2.1 | Vérifier le comportement réel de la configuration dans l'environnement cible |
| D7 | PATCH en 400 et boucle de suivi sans fin dans les scripts | Windows PowerShell 5.1 retire les guillemets des arguments passés aux programmes natifs (JSON, filtres jsonpath) | Corps JSON passés par fichier ; jsonpath sans guillemets | Déjà rencontré en phase de développement : cela confirme la règle de ne pas passer de JSON en ligne de commande sous PS 5.1 |
| D8 | Nouveau pod Keycloak jamais prêt pendant une mise à jour progressive | Pendant la mise à jour, l'ancien et le nouveau pod Keycloak forment un cluster (cache Infinispan, JGroups sur 7800/57800) : le refus par défaut bloquait ce flux, que le premier déploiement (un seul pod) n'avait pas révélé | Politique `allow-keycloak-cluster` (pods Keycloak entre eux, ports 7800 et 57800) | Une politique « refus par défaut » doit être testée dans tous les états du déploiement, mise à jour progressive comprise |
| D9 | Message `libgssapi` au démarrage des API | Npgsql tente une négociation GSSAPI (Kerberos) avant TLS | `GSS Encryption Mode=Disable` dans les chaînes de connexion | Désactiver explicitement les mécanismes d'authentification inutilisés |
| D10 | Première sauvegarde en échec : `requested plugin is not available` | La sauvegarde « immédiate » de la `ScheduledBackup` partait avant que le cluster ait redémarré avec le plugin | `immediate: false` ; `deploy.ps1` attend l'archivage continu, puis crée et attend une première sauvegarde | Vérifier l'état atteint plutôt que supposer que `kubectl apply` suffit |
| D11 | `deploy.ps1` interrompu sans message après la configuration de Keycloak | kcadm écrit « Logging into… » sur stderr : sous redirection, PowerShell 5.1 en fait une erreur fatale | Appel encapsulé dans une fonction où seul le code de sortie fait foi (même principe qu'`Invoke-Native`) | Troisième occurrence d'un piège de PS 5.1 : les nouveaux scripts d'exploitation (sondes, restauration) sont écrits en bash |
| D12 | Aucune sauvegarde initiale créée, sans erreur | En PowerShell 5.1, `$null -notmatch '…'` vaut faux : la condition « aucune sauvegarde réussie » n'était jamais vraie | Comparaison sur une chaîne (`"$x" -match`) | Tester aussi la branche « rien n'existe encore » d'un script idempotent |
| D13 | Passage de RabbitMQ de 1 à 3 nœuds bloqué : `rabbitmq-server-0` ne s'arrête jamais | Les files *quorum* créées avec un seul nœud n'ont qu'un membre ; le `preStop` de l'opérateur attend qu'elles soient répliquées | `rabbitmq-queues grow` vers les nœuds 1 et 2, puis réconciliation continue des membres (`target_group_size=3`) dans la configuration | Un changement de taille d'un cluster avec état se prépare : migrer les données avant de redémarrer |
| D14 | Nœud `NotReady`, bascule PostgreSQL, Keycloak en boucle de redémarrage | Redémarrage simultané de 2 Keycloak, 3 RabbitMQ et 3 PostgreSQL : la VM WSL2, paginée par Windows (2 Go libres sur l'hôte), sature (charge 26 à 35) | Keycloak en `maxSurge 0` (pas de 3e pod pendant une mise à jour) ; paramètre `-KeycloakReplicas` (1 dans le bac à sable) | Dimensionner le bac à sable sur le pic de redémarrage, pas sur le régime établi |
| D15 | 401 sur toutes les écritures et AMQPS refusé après une modification du code | `minikube image load` ne remplace pas une image de même tag : le cluster exécutait l'ancien code (0.2.4) | Version 0.2.5 ; chaque modification du code change désormais le tag | Des tags immuables, y compris en local |
| D16 | Topologie RabbitMQ (utilisateurs, files) plus réconciliée après le passage en TLS | L'opérateur de topologie passe en HTTPS (15671) : port bloqué par la NetworkPolicy, puis certificat signé par une AC inconnue de l'opérateur | Port 15671 dans `allow-operators` ; AC interne montée dans le conteneur de l'opérateur ([`topology-operator-ca.yaml`](../deploy/k8s/platform/topology-operator-ca.yaml)) | Activer TLS change les ports **et** les clients à qui il faut distribuer l'AC |
| D17 | Aucune alerte après le rejeu de la force brute | `increase()` ignore la première valeur d'une série nouvelle : le compteur d'échecs d'un realm sans échec antérieur n'existait pas encore | `clamp_min(x - x offset 5m, 0) or x` | Une règle d'alerte se teste en rejouant l'attaque, comme un test unitaire |
| D18 | Première rotation de mot de passe non appliquée ; pods catalog **non prêts** | CNPG ne surveille que les Secrets qui portent le label `cnpg.io/reload` : le rôle PostgreSQL gardait l'ancien mot de passe, alors que les pods lisaient déjà le nouveau | Label posé par `deploy.ps1` sur les Secrets de `data` ; CNPG a appliqué le mot de passe en quelques secondes, pods redevenus prêts sans redémarrage. Le script compare la version du Secret appliquée par CNPG à celle qu'il a écrite, et s'arrête sinon | Vérifier qu'un changement a été **appliqué**, pas seulement écrit |
| D19 | k6 : aucun jeton obtenu après le premier vendeur | `cookieJar().clear()` n'effaçait pas la session Keycloak du vendeur précédent : Keycloak sautait le formulaire et redirigeait vers le front | Un pot à cookies neuf par connexion | Isoler explicitement chaque session de test |
| D20 | Nœud `NotReady` pendant le test d'écriture à 100 itérations/s ; 25 % d'erreurs ; nettoyage des vendeurs incomplet | Hôte saturé (charge 34), comme en D14 : tous les composants partagent un seul nœud sur un poste de 15 Go. Le port-forward vers Keycloak est tombé avec le nœud | Mesure faite à 40 itérations/s ; le nettoyage rouvre le port-forward ; vendeurs restants supprimés ensuite | Distinguer la limite de l'environnement de celle de l'application ; un nettoyage doit survivre à l'incident qu'il suit |
| D21 | CI rouge sur `main` à chaque push : signature cosign en échec, `UNAUTHORIZED` sur `index.docker.io` | L'image porte deux noms, le tag local `collector/…` et le nom GHCR. `docker inspect` renvoyait d'abord l'empreinte du nom local ; sans registre, cosign l'a cherchée sur Docker Hub | Seule l'empreinte du dépôt GHCR est retenue, avec un arrêt explicite si elle manque | Une étape réservée à `main` n'est jamais exercée par les pull requests : il faut vérifier son premier passage. L'échec est resté inaperçu pendant trois pushes |

## 7.6 Écarts avec la production et points pour l'audit (phase 3)

> Ces points ont été vérifiés sur le cluster, cotés et planifiés dans
> [08 — Audit de sécurité et plan de remédiation](08-audit-securite-remediation.md).
> **État au 20/12/2026** : tous sont traités par les horizons 1 et 2 ([08 § 8.6](08-audit-securite-remediation.md)),
> sauf la vérification de signature à l'admission (registre restreint seulement) et les 3 CVE Keycloak, classées
> non exploitables par une analyse VEX en attendant le correctif. Le tableau est conservé comme état d'avant l'audit.

Le tableau des écarts de dimensionnement est dans [deploy/k8s/README.md](../deploy/k8s/README.md#écarts-assumés-par-rapport-à-la-cible-de-production) : nombre de nœuds PostgreSQL et RabbitMQ, AC interne, images non signées. Points de sécurité à reprendre dans l'audit :

| Constat | Risque | Piste de remédiation |
|---|---|---|
| `SSL Mode=Require` vers PostgreSQL : chiffrement sans vérification du certificat | Interception possible par un pod usurpant `pg-rw` | `VerifyFull` avec l'AC de CNPG montée dans les pods |
| Métadonnées OIDC lues en HTTP interne (`RequireHttpsMetadata=false`) | Substitution des clés de signature par un attaquant présent dans le cluster | mTLS (maillage de services) ou Keycloak en HTTPS interne |
| Client `collector-cli` avec *password grant* | Flux déconseillé (OAuth 2.1) | Désactiver hors démonstration ; Authorization Code + PKCE pour le front |
| Flux sortants non restreints | Exfiltration depuis un pod compromis | Politiques *egress* par namespace |
| Le nom du pool Npgsql dans les métriques contient l'hôte, la base et l'utilisateur (pas le mot de passe) | Divulgation d'informations d'infrastructure via Prometheus | Nommer le pool (`Application Name`), restreindre l'accès à Prometheus |
| Pas de limite CPU sur Prometheus (Jaeger corrigé à l'étape CI de sécurité) | Un composant d'observabilité peut priver les autres pods de CPU | `LimitRange` par namespace |
| 3 CVE hautes non corrigées dans l'image Keycloak (OpenJDK, sqlite) | Exploitation si le composant vulnérable est atteignable | Suivi par le scan nocturne ; mise à jour dès publication du correctif (Dependabot) |
| Images non signées, registres non restreints (KSV-0125 ignoré) | Déploiement d'une image altérée | Signature cosign en CI, politique d'admission Kyverno |
