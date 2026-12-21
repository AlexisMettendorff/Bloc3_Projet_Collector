# 5. Architecture technique

> Phase 2 — Développement et déploiement : choix techniques

## 5.1 Principes d'architecture

| Principe | Mise en œuvre | Exigence servie |
|---|---|---|
| **Découpage par contexte métier** (DDD, *bounded contexts*) | Un service par contexte : Catalog, Notifications, puis Orders, Payments, Chat… Chaque service possède ses données | Évolutivité (EF-19), autonomie des équipes |
| **Communication asynchrone par événements** | Les services publient des faits métier (`ItemPriceChanged`) sur un broker ; les consommateurs s'abonnent sans que le producteur les connaisse | Ajout de fonctionnalités sans modifier l'existant (enchères, anti-fraude, analyse des ventes) |
| **Intégration découplée des systèmes tiers** | L'anti-fraude consomme sa propre file ; un adaptateur (*anti-corruption layer*) traduit l'événement vers l'API de l'outil choisi | Outil anti-fraude interne ou acheté (EF-10) |
| **Sécurité en profondeur** | TLS en entrée, jeton OIDC vérifié par chaque service, autorisation par rôle et par propriétaire, isolation réseau, moindre privilège sur les bases | Transactions financières, RGPD |
| **Conçu pour Kubernetes** (*twelve-factor*) | Services sans état, configuration par variables d'environnement (identifiants en fichiers montés), sondes de santé, logs sur la sortie standard | Disponibilité, montée en charge horizontale |
| **Observabilité native** | OpenTelemetry dans chaque service (métriques, traces) | Indicateur 4, diagnostic |

### Pourquoi des microservices plutôt qu'un monolithe modulaire

Un monolithe modulaire serait plus simple à exploiter pour une équipe de 6 personnes. Le découpage en services est retenu pour trois raisons propres au contexte :

1. **Charges très différentes** : le catalogue public (lecture, pics de trafic) doit pouvoir monter en charge indépendamment des notifications ou du paiement.
2. **Intégrations tierces imposées** : anti-fraude, paiement et publicité sont externes ou incertains ; les isoler derrière des événements protège le cœur métier.
3. **Feuille de route** : enchères et ventes en live sont des domaines à fort trafic temps réel, qu'on doit pouvoir ajouter comme nouveaux services.

Garde-fou contre la complexité : **pas de nouveau service sans contexte métier distinct**, et un socle commun (pipeline CI, manifests Kubernetes, `Collector.ServiceDefaults` : OpenTelemetry, authentification, TLS, secrets) réutilisé par tous les services.

## 5.2 Vue d'ensemble (architecture cible)

```mermaid
flowchart LR
    subgraph Clients
        web["Front web<br/>React, i18n, RGAA"]
        partners["Sites partenaires<br/>publicité"]
    end

    gw["Ingress Controller<br/>Traefik, TLS"]
    kc["Keycloak<br/>OIDC"]

    subgraph Services["Services métier .NET 10"]
        catalog["Catalog<br/>articles, catégories,<br/>contrôle automatique"]
        notif["Notifications<br/>abonnements, préférences"]
        orders["Orders<br/>commandes, commission 5 %"]
        pay["Payments"]
        chat["Chat<br/>filtre anti-coordonnées"]
        reco["Recommandations"]
        fraudad["Adaptateur anti-fraude"]
    end

    bus[["RabbitMQ<br/>bus d'événements"]]

    subgraph Externes["Systèmes externes"]
        psp["PSP carte bancaire<br/>PCI-DSS"]
        fraud["Outil anti-fraude<br/>interne ou acheté"]
        mail["Service email"]
    end

    web -- HTTPS --> gw
    partners -- HTTPS --> gw
    gw --> catalog & notif & orders & chat & reco
    web -. "OIDC, PKCE" .-> kc
    catalog & orders & pay & chat -- "événements" --> bus
    bus --> notif & reco & fraudad & orders
    pay --> psp
    fraudad --> fraud
    notif --> mail
```

Dans le POC, seuls **Catalog**, **Notifications**, **RabbitMQ**, **Keycloak** et la **file de l'anti-fraude** sont réalisés (voir 5.3),
avec un **front de démonstration** : pages statiques sans framework, qui remplacent le front React cible pour la démonstration.

## 5.3 Architecture technique du POC sur Kubernetes

Topologie relevée sur le cluster le 21/12/2026 (images `0.2.6`). Toutes les flèches pleines sont chiffrées en TLS
et vérifiées par l'AC interne, sauf Ingress → API (HTTP dans le cluster, voir plus bas). Les flèches en pointillés
(télémétrie OTLP, pilotage par cert-manager et les opérateurs) ne transportent pas de données métier ; la télémétrie
est encore en clair (constat A-14). Chaque flux est ouvert
explicitement par une NetworkPolicy ; tout le reste est refusé, en entrée comme en sortie.

```mermaid
flowchart TB
    user(["Client<br/>navigateur (front), curl, k6"])

    subgraph K8S["Cluster Kubernetes 1.35 : Minikube, CNI Calico, Secrets chiffrés dans etcd"]
        direction TB

        subgraph NSI["ns ingress"]
            traefik["Traefik 3<br/>TLS ≥ 1.2, HSTS, rate limiting<br/>collector.local, auth.collector.local"]
        end

        subgraph NSC["ns cert-manager"]
            cm["cert-manager<br/>AC interne « Collector Sandbox CA »"]
        end

        subgraph NSA["ns collector : PSA restricted, admission des images"]
            catalog["catalog-api<br/>2 à 5 réplicas, HPA, PDB<br/>outbox"]
            notif["notifications-api + consommateur<br/>2 à 4 réplicas, HPA, PDB"]
            web["web : front de démonstration<br/>2 réplicas, PDB<br/>aucun flux sortant"]
            mig["Jobs de migration<br/>EF Core"]
        end

        subgraph NSK["ns identity : PSA restricted"]
            kc["Keycloak 26<br/>HTTPS 8443, realm collector<br/>2 réplicas (1 en bac à sable)"]
        end

        subgraph NSD["ns data"]
            pg[("PostgreSQL 18, CloudNativePG<br/>primaire + réplica synchrone<br/>bases catalog, notifications, keycloak")]
        end

        subgraph NSM["ns messaging"]
            rmq[["RabbitMQ 4.3, 3 nœuds<br/>files quorum, DLX<br/>AMQPS 5671"]]
        end

        subgraph NSB["ns backup"]
            s3[("Versity Gateway (S3)<br/>WAL + sauvegarde quotidienne")]
        end

        subgraph NSO["ns observability"]
            otel["OTel Collector"]
            prom["Prometheus + Alertmanager"]
            graf["Grafana"]
            jaeger["Jaeger"]
        end

        ops["Opérateurs<br/>cnpg-system, rabbitmq-system"]
    end

    user -- "HTTPS 443" --> traefik
    traefik -- "HTTP 8080<br/>/api/items, /api/categories" --> catalog
    traefik -- "HTTP 8080<br/>/api/subscriptions, /api/me" --> notif
    traefik -- "HTTP 8080<br/>/ : pages statiques" --> web
    traefik -- "HTTPS 8443<br/>/realms/collector, /resources" --> kc
    catalog -- "5432 VerifyFull<br/>rôle catalog_app" --> pg
    notif -- "5432 VerifyFull<br/>rôle notifications_app" --> pg
    mig -- "5432 VerifyFull" --> pg
    kc -- "5432 VerifyFull" --> pg
    catalog -- "AMQPS 5671<br/>publie item.price-changed" --> rmq
    rmq -- "AMQPS 5671<br/>notifications.item-price-changed" --> notif
    catalog & notif -- "HTTPS 8443<br/>JWKS" --> kc
    pg -- "HTTPS : archivage WAL" --> s3
    catalog & notif -. "OTLP 4317" .-> otel
    otel -.-> prom & jaeger
    prom -.-> graf
    cm -. "certificats TLS" .-> traefik & kc & pg & rmq & s3
    ops -. "réconcilie" .-> pg & rmq
```

### Zones de confiance et contrôles

| Frontière | Contrôle | Mise en œuvre POC |
|---|---|---|
| Internet → cluster | Chiffrement TLS, en-têtes de sécurité, limitation de débit | Ingress Traefik + certificat cert-manager (AC interne en bac à sable, Let's Encrypt en production) ; middleware `rateLimit` (par IP) ; HSTS ; seules les routes publiques sont exposées (pas la console d'administration Keycloak) |
| Navigateur → front | Aucun script injectable ; jetons limités à l'onglet | Politique de contenu stricte (scripts et styles du seul site, aucun cadre, appels limités au site et à Keycloak) et **Trusted Types** ; connexion Authorization Code + **PKCE** écrite sans bibliothèque ; jetons en `sessionStorage`, renouvelés toutes les 5 min ; le pod `web` ne détient aucun jeton et ne joint rien |
| Ingress → services | Authentification : jeton JWT signé par Keycloak, vérifié **par chaque service** (signature RS256, émetteur, audience, expiration) | `Microsoft.AspNetCore.Authentication.JwtBearer`, clés publiques lues en HTTPS sur le JWKS de Keycloak (`RequireHttpsMetadata=true`) ; limite d'écritures par utilisateur (429) |
| Dans le service | Autorisation par rôle (`seller`, `buyer`, `admin`) **et** par propriété (seul le vendeur propriétaire modifie son article) | Politiques d'autorisation ASP.NET Core + contrôle métier |
| Service → service | Isolation réseau : chaque flux est explicitement autorisé, en entrée **et** en sortie ; tout le reste est refusé | 32 **NetworkPolicies** (*default deny*, DNS seul autorisé en sortie), filtrées par namespace et par rôle de pod, d'où le CNI **Calico** (le CNI par défaut de Minikube ne les applique pas) |
| Service → données | Chiffrement vérifié et moindre privilège : un utilisateur PostgreSQL et un utilisateur RabbitMQ par service, sans droit d'administration ni `configure` | PostgreSQL en `VerifyFull`, AMQPS 5671 seul joignable, AC interne unique ; rôles gérés par CloudNativePG ; utilisateurs et permissions par le Topology Operator |
| Secrets | Aucun secret dans Git ni dans l'image ; secrets illisibles hors du pod qui les utilise | Mots de passe aléatoires générés par `deploy.ps1` ; Secrets **chiffrés dans etcd** ; identifiants des API **montés en fichiers** et relus à chaque connexion, rotation sans redémarrage (cible : Azure Key Vault + External Secrets Operator) |
| Conteneurs | Surface d'attaque minimale, provenance contrôlée | Images .NET *chiseled* (sans shell ni gestionnaire de paquets), Pod Security Admission `restricted` (non-root, `readOnlyRootFilesystem`, capabilities supprimées), *requests/limits* ; **politique d'admission** : seules les images du projet sont acceptées ; images signées par cosign dans la CI |
| Données → sauvegarde | Récupération après suppression, corruption ou rançongiciel | Archivage continu des WAL et sauvegarde quotidienne vers un stockage S3 isolé (namespace `backup`), restauration testée (RPO 0 s, RTO 90 s) |

Deux flux restent en clair dans le cluster :
- **Ingress → API** (HTTP) : il ne transporte que des requêtes déjà authentifiées par jeton, et seul Traefik peut
  joindre les API (NetworkPolicy) ;
- **API → OTel Collector** (OTLP) : traces et métriques, sans données personnelles ni jetons. Relevé par SonarQube
  Cloud après l'audit (A-14), il sera chiffré au sprint suivant (R-14, [08](08-audit-securite-remediation.md#action-ajoutée-après-laudit)).

Le **mTLS** généralisé (maillage de
services) est l'étape suivante du plan de remédiation ([08 § 8.6](08-audit-securite-remediation.md), R-06).

## 5.4 Choix techniques

| Composant | Choix | Version | Justification | Alternatives écartées |
|---|---|---|---|---|
| Framework applicatif | **ASP.NET Core** (minimal APIs) | .NET 10 LTS | Support jusqu'en novembre 2028 ; performances ; écosystème Microsoft de l'entreprise ; compétences de l'équipe | Java/Spring Boot (équipe .NET) ; .NET 11 (support court, STS) |
| Base de données | **PostgreSQL** | 18 | Relationnel adapté aux transactions (commandes, paiements) ; JSONB pour les attributs variables selon la catégorie ; open source | SQL Server (licence) ; MongoDB (pas de transactions multi-documents simples pour le financier) |
| Opérateur PostgreSQL | **CloudNativePG** | 1.31 | Opérateur CNCF : réplication, bascule automatique, sauvegardes, gestion des rôles | Charts Bitnami (catalogue d'images devenu payant en 2025) |
| Accès aux données | **EF Core** + Npgsql | 10 | Migrations versionnées, requêtes paramétrées (protection contre l'injection SQL) | Dapper (plus de code manuel, pas de migrations) |
| Broker de messages | **RabbitMQ** (AMQP 0-9-1) | 4.x | Routage par *topic exchange* (un événement, N files) ; acquittements, files durables, *dead-letter* ; opérateur Kubernetes officiel ; adapté au volume de la v1 | Kafka (surdimensionné pour la v1 : exploitation lourde, utile plutôt pour la v2 si analyse de parcours) ; Azure Service Bus (dépendance cloud dès le POC) |
| Client RabbitMQ | **RabbitMQ.Client** + *outbox* transactionnelle développée | 7.x | Garantit qu'un changement de prix enregistré produit toujours son événement (US-07) | MassTransit (licence commerciale depuis la v9) |
| Serveur d'autorisation | **Keycloak** | 26.x | OIDC/OAuth 2, rôles, MFA, fédération (Entra ID possible) ; open source, auto-hébergeable (données en France) | Entra External ID (dépendance cloud, coût par utilisateur actif) ; Duende IdentityServer (licence commerciale) |
| Orchestrateur | **Kubernetes** : Minikube (staging), AKS (cible) | 1.35 | Montée en charge (HPA), auto-réparation, *rolling updates*, portabilité vers tout cloud | Docker Compose (pas d'auto-scaling ni d'auto-réparation) |
| Ingress | **Traefik** | 3.x | Ingress et Gateway API, middlewares de limitation de débit et d'en-têtes de sécurité | **Ingress NGINX** (projet Kubernetes retiré en mars 2026, plus de correctifs de sécurité) |
| Certificats | **cert-manager** | 1.22 | Émission et renouvellement automatiques des certificats TLS | Certificats manuels (expiration, erreurs) |
| Observabilité | **OpenTelemetry** → Collector → **Prometheus** + **Grafana** (métriques), **Jaeger** (traces) | — | Standard ouvert, indépendant du fournisseur ; traces distribuées à travers RabbitMQ | Application Insights (dépendance Azure dès le POC) |
| Documentation d'API | OpenAPI + **Scalar** | — | Contrat d'API testable depuis le navigateur pendant la démonstration | Swashbuckle (n'est plus le choix par défaut depuis .NET 9) |

Les choix structurants (RabbitMQ, CloudNativePG, Traefik + cert-manager) sont validés par l'expérimentation en bac à sable ([06-experimentation.md](06-experimentation.md)).

## 5.5 Flux principal : changement de prix

```mermaid
sequenceDiagram
    autonumber
    actor V as Vendeur
    participant T as Traefik (TLS)
    participant C as Catalog API
    participant DB as PostgreSQL (catalog)
    participant R as RabbitMQ
    participant N as Notifications
    participant F as File anti-fraude

    V->>T: PATCH /api/items/{id}/price (Bearer JWT)
    T->>C: requête (TLS terminé)
    C->>C: valide le JWT (JWKS Keycloak), rôle seller, propriétaire
    C->>DB: BEGIN : maj prix + historique + message outbox
    DB-->>C: COMMIT (une seule transaction)
    C-->>V: 200 OK (nouveau prix)
    loop Publication de l'outbox (tâche de fond)
        C->>DB: lit les messages non publiés
        C->>R: publie item.price-changed (persistant, publisher confirm)
        C->>DB: marque le message comme publié
    end
    R->>N: file notifications.item-price-changed
    N->>N: déjà traité ? (idempotence par MessageId)
    N->>N: crée une notification par abonné
    N-->>R: ack
    R->>F: file fraud.item-price-changed (attend l'outil anti-fraude)
```

**Garanties** :

- **Pas d'événement perdu** : l'événement est écrit dans la même transaction que le prix (*transactional outbox*) ; si RabbitMQ est indisponible, il est publié plus tard.
- **Pas de doublon visible** : la livraison étant *at-least-once*, le consommateur Notifications enregistre les `MessageId` traités (US-06).
- **Pas de couplage** : une panne de l'anti-fraude ou de Notifications n'affecte pas la modification de prix ; les messages restent dans leur file durable (US-07).
- Les messages qui échouent après plusieurs tentatives vont dans une *dead-letter queue* pour analyse.

**Mise en œuvre dans le POC** (US-04 à US-07) :

| Point | Choix | Pourquoi |
|---|---|---|
| Lecture de l'*outbox* | `SELECT … FOR UPDATE SKIP LOCKED`, par lots de 50, toutes les secondes | Plusieurs réplicas de Catalog (autoscaling) publient en parallèle sans jamais publier le même message en même temps |
| Publication | *Publisher confirms* et `mandatory` : le message n'est marqué publié qu'après la confirmation du broker et s'il a atteint au moins une file | Un message confirmé est stocké durablement (files quorum répliquées) ; un message sans destination est une erreur, pas une perte silencieuse |
| Broker indisponible | Le lot s'arrête, la tentative est comptée (`attempts`) et la publication reprend avec une attente exponentielle plafonnée à 30 s | Le changement de prix reste possible ; RabbitMQ ne fait pas partie de la sonde de disponibilité de Catalog |
| Idempotence | Table `processed_messages` (clé : `MessageId` + consommateur), écrite dans la même transaction que les notifications | La livraison est « au moins une fois » ; deux livraisons simultanées sur deux réplicas sont sérialisées par la clé primaire |
| Messages invalides | Rejet sans remise en file, donc routage vers `catalog.events.dead-letters` ; erreur transitoire : remise en file, puis *dead-letter* après 5 livraisons (`x-delivery-limit`) | Un message illisible ne bloque pas la file et reste analysable |
| Évolution du contrat | Ajout de champs uniquement (ex. titre de l'article ajouté à `ItemPriceChanged`) ; le consommateur tolère un champ absent | Déploiement indépendant des services, sans version coordonnée |
| Topologie et droits | Déclarés par l'infrastructure, jamais par les services : fichier de définitions en développement et en test ([`deploy/rabbitmq`](../deploy/rabbitmq/definitions.json)), Messaging Topology Operator en Kubernetes. Aucun service n'a le droit `configure` ; Catalog peut seulement écrire sur `catalog.events`, Notifications et l'anti-fraude peuvent seulement lire leur file | Moindre privilège, vérifié par des tests (un accès interdit est refusé avec le code AMQP 403) |

**Mesure** (poste de développement, 19/12/2026) : entre la réponse au changement de prix et l'apparition de la notification dans l'espace de l'acheteur, il s'écoule de **0,1 à 1 s**. Ce délai est borné par l'intervalle de lecture de l'*outbox*. La première publication prend environ 2,5 s, le temps d'ouvrir la connexion AMQP.

## 5.6 Données

Chaque service a sa propre base logique dans le cluster PostgreSQL, avec son propre utilisateur. Aucun service ne lit la base d'un autre.

| Service | Tables |
|---|---|
| Catalog | `categories` (avec prix plafond de revue), `items` (statut, prix, frais de port, vendeur, motif de refus, URL des photos en `text[]`, jeton de concurrence `xmin`), `price_changes`, `outbox_messages` (charge utile `jsonb`, index partiel sur les messages non publiés) |
| Notifications | `subscriptions` (clé acheteur + article, index sur l'article), `notifications` (index unique message source + destinataire, filet de sécurité contre les doublons), `processed_messages` (clé `MessageId` + consommateur : idempotence) |
| Keycloak | Schéma géré par Keycloak |

Montants stockés en `numeric(10,2)` (jamais en flottant) ; identifiants en UUID v7 (non devinables, triables).

## 5.7 Correspondance avec la solution

| Élément d'architecture | Emplacement dans le dépôt |
|---|---|
| Événements partagés | `src/Collector.Contracts` |
| Service Catalog | `src/Collector.Catalog.Api` |
| Service Notifications | `src/Collector.Notifications.Api` |
| Manifests Kubernetes, script de déploiement | `deploy/k8s` |
| Sondes de sécurité, parcours de bout en bout | `deploy/audit` |
| Tests de charge | `load-tests` |
