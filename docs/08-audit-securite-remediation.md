# 8. Audit de sécurité et plan de remédiation

> Phase 3 — Critère 8 de la grille : remédiation des risques de sécurité, à partir des tests, des métriques et des
> tests de charge du POC. Audit réalisé le 19/12/2026 sur le commit `7e75397` (images `0.2.2`, Keycloak `26.8.3-1`),
> déployé sur Minikube par [`deploy/k8s/deploy.ps1`](../deploy/k8s/deploy.ps1).

## 8.1 Périmètre et méthode

**Question posée par l'audit :** si l'on mettait en production le POC tel qu'il est déployé, quels risques prendrait
Collector.shop, et dans quel ordre faut-il les traiter ?

| Source | Ce qu'elle apporte | Où la retrouver |
|---|---|---|
| Tests automatisés (153 tests) | Authentification JWT (jeton expiré, falsifié, non signé, autre audience), contrôle d'accès (un vendeur ne modifie pas l'article d'un autre), validation des entrées | `tests/`, [02 § 2.5](02-devsecops-cicd.md) |
| Outils de la CI | Gitleaks, SonarQube, Trivy (dépendances, images, configuration), OWASP ZAP | [01 § 1.5](01-indicateurs-qualite.md), [`ci.yml`](../.github/workflows/ci.yml) |
| **Sondes sur le cluster** (nouveau) | 21 contrôles reproductibles : isolation réseau, vue d'un pod compromis, exposition externe, TLS, authentification, limitation de débit | [`deploy/audit/run-probes.sh`](../deploy/audit/run-probes.sh) |
| **Corpus d'abus RG-07** (nouveau) | 12 tentatives de contournement de la détection de coordonnées, exécutées sur le code réel | `ContactInfoDetectorTests.Detects_obfuscated_contact_information` |
| Métriques et traces | Données personnelles ou jetons dans les traces et les journaux, informations d'infrastructure exposées | Jaeger, Prometheus, journaux des pods |
| Test de charge et rafale | Comportement sous charge (HPA), efficacité de la limitation de débit | [07 § 7.4](07-deploiement-montee-en-charge.md), sonde de rafale (1 500 requêtes) |
| Revue de configuration | Realm Keycloak, NetworkPolicies, manifests, chaînes de connexion | `deploy/` |

Les sondes jouent deux rôles. Le premier est celui d'un **attaquant externe**, qui passe par Traefik. Le second est
celui d'un **conteneur compromis**, simulé par un pod placé dans le namespace `collector` sans les labels des API. Ce
second rôle compte particulièrement : une faille dans une dépendance d'une API donne exactement cette position.
Chaque sonde compare le résultat observé à l'état cible. Le script se relance donc après chaque correction et sert de
test de non-régression.

**Cotation.** Criticité = vraisemblance × impact, chacun noté de 1 à 4 :

| Note | Vraisemblance | Impact pour Collector.shop |
|---|---|---|
| 4 | Exploitable depuis Internet, sans compétence particulière | Prise de contrôle de comptes ou de l'identité, perte de données définitive, atteinte directe au modèle économique |
| 3 | Exploitable depuis Internet avec un savoir-faire courant, ou acteur motivé par un gain | Fuite de données personnelles (RGPD), fraude envers les utilisateurs |
| 2 | Suppose une position préalable dans le cluster (conteneur compromis) | Interruption de service partielle, informations utiles à un attaquant |
| 1 | Suppose un accès à l'infrastructure ou aux nœuds | Effet limité ou théorique |

Seuils : **critique ≥ 12**, **élevé 8 à 11**, **moyen 4 à 7**, **faible ≤ 3**. Les catégories de risque suivent
l'OWASP Top 10:2025.

## 8.2 Synthèse

| Criticité | Nombre | Constats |
|---|---|---|
| **Critique** | 2 | A-01 comptes de démonstration utilisables en production ; A-02 contournement de la règle anti-désintermédiation |
| **Élevé** | 2 | A-03 administration Keycloak atteignable et sans protection contre la force brute ; A-04 aucune sauvegarde de PostgreSQL |
| **Moyen** | 8 | A-05 à A-12 |
| **Faible** | 1 | A-13 |

**Résultat des sondes : 14 contrôles conformes sur 21, 7 écarts.** Les défenses de périmètre tiennent :
- rien d'interne n'est exposé ;
- TLS ≤ 1.1 est refusé ;
- la limite de débit renvoie des 429 ;
- les API sont isolées entre elles ;
- les traces ne contiennent ni données personnelles ni jetons.

Les écarts se concentrent sur deux points :
1. **la configuration de l'identité**, qui a gardé des réglages de démonstration (A-01, A-03, A-12) ;
2. **la confiance accordée à l'intérieur du cluster**, dès qu'un conteneur est compromis (A-03, A-05, A-06, A-07).

Le risque métier le plus probable n'est pas technique. C'est le contournement de RG-07 par les vendeurs pour
échapper à la commission (A-02).

**Matrice des risques** (vraisemblance en colonnes, impact en lignes) :

| Impact \ Vraisemblance | 1 | 2 | 3 | 4 |
|---|---|---|---|---|
| **4** | | A-03, A-04 | | **A-01** |
| **3** | A-13 | A-05, A-06, A-07, A-10 | | **A-02** |
| **2** | | A-12 | A-08, A-09, A-11 | |
| **1** | | | | |

## 8.3 Constats

### Critiques

**A-01 — Comptes de démonstration aux mots de passe publics, utilisables depuis Internet.**
*OWASP A07 Authentication Failures, A02 Security Misconfiguration.* V4 × I4 = **16**.
- **Preuve.** Le realm [`collector-realm.json`](../deploy/keycloak/collector-realm.json) est importé tel quel dans le
  cluster, avec trois comptes (`alice`, `bob`, `claire`) dont les mots de passe sont en clair dans un dépôt
  **public**. Le client `collector-cli` accepte le *password grant* : la sonde obtient un jeton pour `bob`
  depuis l'extérieur, en une seule requête.
- **Pourquoi la CI ne l'a pas vu.** Gitleaks ne signale pas ces mots de passe, dont l'entropie est faible : c'est un
  angle mort connu des détecteurs de secrets.
- **Impact.** `alice` est vendeuse et acheteuse : publication d'annonces et modification de prix au nom d'un compte
  légitime.

**A-02 — La détection de coordonnées (RG-07) se contourne facilement.**
*OWASP A06 Insecure Design.* V4 × I3 = **12**.
- **Preuve.** Le corpus d'abus, exécuté sur le vrai `ContactInfoDetector`, fait passer **11 tentatives sur 12** :
  - `jean.dupont arobase gmail point com`, `[at]`/`[dot]`, espaces autour du `@` ;
  - chiffres espacés, barres obliques, numéro en toutes lettres, numéro étranger (+32), chiffres pleine chasse
    (`０６…`) ;
  - pseudonyme de réseau social, domaine hors liste (`.de`), lien raccourci (`bit.ly`).
- **Impact.** Un vendeur qui veut éviter les 5 % de commission n'a besoin d'aucune compétence technique. C'est le
  modèle économique qui est visé. Les acheteurs y perdent aussi la protection du paiement sur le site : c'est le
  terrain classique des arnaques au paiement hors plateforme.
- **Limite.** Une détection par expressions régulières ne peut pas être exhaustive. La remédiation (R-02) combine donc
  normalisation, revue manuelle et mesure.

### Élevés

**A-03 — L'administration de Keycloak est atteignable depuis les applications et n'est pas protégée contre la force brute.**
*OWASP A07, A02.* V2 × I4 = **8**.
- **Preuve.** Depuis un pod de `collector`, la console d'administration répond **200** sur
  `http://keycloak.identity:8080/admin/…`. Sur le realm `master`, `bruteForceProtected` vaut `false` et aucune
  politique de mot de passe n'est définie : **après 20 échecs, le bon mot de passe administrateur est toujours
  accepté**. Les identifiants circulent en HTTP clair.
- **Atténuations existantes.** La console n'est pas exposée par l'Ingress (sonde : 404). Le mot de passe est
  aléatoire, sur 32 caractères.
- **Impact.** Une compromission de l'administration de Keycloak donne tous les comptes et la signature des jetons :
  c'est le pire scénario possible.

**A-04 — Aucune sauvegarde de PostgreSQL.**
*Disponibilité et intégrité.* V2 × I4 = **8**.
- **Preuve.** `spec.backup` du cluster CNPG est vide. La réplication synchrone (2 instances) protège contre la perte
  d'un nœud, **pas** contre une suppression, une corruption logique ou un rançongiciel : ces opérations sont
  répliquées.
- **Impact.** Perte définitive des annonces, de l'historique des prix (EF-08) et des abonnements.

### Moyens

| ID | Constat | Preuve | OWASP | V × I |
|---|---|---|---|---|
| A-05 | **Confiance au niveau du namespace** : les NetworkPolicies de `data` et `messaging` autorisent tout le namespace `collector`, pas seulement les pods des API | Sonde : un pod inconnu de `collector` atteint PostgreSQL 5432 et RabbitMQ 5672 ; depuis `default`, tout est bloqué | A01 | 2 × 3 = 6 |
| A-06 | **Flux sortants non restreints** : exfiltration ou téléchargement d'outils depuis un conteneur compromis | Sonde : `https://example.com` répond 200 depuis `collector` | A02 | 2 × 3 = 6 |
| A-07 | **Chiffrement interne incomplet** : PostgreSQL en `SSL Mode=Require` (certificat non vérifié) ; AMQP en clair sur 5672 (identifiants et événements) ; métadonnées OIDC et clés JWKS lues en HTTP (`RequireHttpsMetadata=false`) | Chaînes de connexion, [`11-rabbitmq.yaml`](../deploy/k8s/apps/11-rabbitmq.yaml) sans TLS, SonarQube S5332 ×5 | A04 | 2 × 3 = 6 |
| A-08 | **Anti-abus fondé sur l'IP et verrouillage exploitable** : la limite fonctionne (1 358 réponses 429 sur une rafale de 1 500) mais repose sur l'IP source. Derrière un répartiteur qui ne la préserve pas, tous les clients partagent une IP et la limite devient un déni de service global. 5 échecs de connexion bloquent un compte ciblé pendant 60 s (vérifié sur `claire`), et aucune limite par utilisateur ne protège les écritures | Sonde de rafale ; test de verrouillage | A07 | 3 × 2 = 6 |
| A-09 | **Pas de détection** : événements Keycloak (échecs de connexion) non activés, aucune alerte sur les taux de 401/403/429/5xx. Le nom du pool Npgsql expose l'hôte, la base et l'utilisateur dans Prometheus. 77 % des traces Catalog (154 sur 200) sont la scrutation de l'outbox, ce qui noie les traces utiles | Realm sans `eventsEnabled` ; requête de l'API Jaeger | A09 | 3 × 2 = 6 |
| A-10 | **Chaîne d'approvisionnement** : images non signées et registres non restreints (KSV-0125 accepté) ; image d'exécution .NET référencée par un tag mobile (`10.0-noble-chiseled`) et non par empreinte ; 3 CVE hautes non corrigées dans l'image Keycloak (OpenJDK, sqlite) | Trivy, Dockerfiles, `.trivyignore.yaml` | A03, A08 | 2 × 3 = 6 |
| A-11 | **Points uniques de défaillance** : Keycloak (1 réplica, sans PDB) et RabbitMQ (1 nœud). L'outbox absorbe une panne de RabbitMQ sans perte. Une panne de Keycloak bloque les connexions, les jetons existants restant valables 5 min | `kubectl get` (réplicas, PDB) | — | 3 × 2 = 6 |
| A-12 | **Configuration du client web** : l'URL de retour `http://localhost:5261/*` est acceptée par le realm du cluster ; inscription ouverte **sans vérification d'email** (comptes jetables pour la fraude) ; `webOrigins: "+"` | Sonde : Keycloak redirige vers `http://localhost:5261/x` ; une URL inconnue est refusée (400) | A07 | 2 × 2 = 4 |

### Faibles

| ID | Constat | Preuve | V × I |
|---|---|---|---|
| A-13 | Secrets Kubernetes non chiffrés au repos dans etcd et injectés en variables d'environnement | Pas d'option `encryption-provider-config` sur l'API server | 1 × 3 = 3 |

### Constat ajouté après l'audit

| ID | Constat | Preuve | OWASP | V × I |
|---|---|---|---|---|
| A-14 | **Télémétrie en clair** : les API envoient leurs traces et métriques à l'OTel Collector en OTLP sans TLS (`http://otel-collector.observability.svc:4317`). Les traces ne contiennent ni données personnelles ni jetons (vérifié à l'audit), mais elles décrivent le fonctionnement interne (routes, requêtes SQL sans leurs valeurs), et un pod placé sur le chemin pourrait injecter de fausses traces ou métriques, donc fausser les alertes | Relevé le 20/12/2026 par **SonarQube Cloud** (règle S5332) dans [`30-catalog.yaml`](../deploy/k8s/apps/30-catalog.yaml) et [`31-notifications.yaml`](../deploy/k8s/apps/31-notifications.yaml), à sa première analyse dans la CI. L'audit ne l'avait pas vu : il ne comptait que les flux de données métier | A02, A04 | 2 × 2 = **4** (moyen) |

C'est l'illustration de la règle du § 8.8 : un constat nouveau, remonté par la CI, entre dans le plan avec la même
cotation. Il est traité par l'action R-14.

### Contrôles vérifiés conformes

Ces contrôles forment les **bonnes pratiques de sécurité intégrées au POC**. Le script les revérifie à chaque passage.

| Contrôle | Vérification |
|---|---|
| Refus par défaut des flux entrants (18 NetworkPolicies) | Un pod de `default` n'atteint ni PostgreSQL, ni RabbitMQ, ni Keycloak ; une API n'atteint pas l'autre ; l'API de gestion RabbitMQ et Grafana sont fermées à `collector` |
| Exposition minimale | 404 sur `/admin`, `/realms/master`, `/health/ready`, `/openapi/v1.json`, `/metrics` et sur une traversée de chemin `%2e%2e` |
| TLS en entrée | TLS ≤ 1.1 refusé, TLS 1.2 accepté, HSTS |
| Authentification | JWT vérifiés (signature, expiration, audience) ; pas d'énumération des comptes (même message pour un compte existant ou non) ; verrouillage après 5 échecs sur le realm `collector` |
| Contrôle d'accès | Un vendeur ne modifie pas l'article d'un autre (403) ; un acheteur ne lit que ses notifications |
| Robustesse | `?category=%00` répond 400 (erreur 500 trouvée par ZAP, corrigée) |
| Limitation de débit | 429 au-delà de 50 req/s par IP (rafale de 100) |
| Données personnelles | Aucun jeton ni email dans les journaux ; requêtes SQL paramétrées dans les traces, sans valeurs |
| Pods durcis | PSA `restricted`, lecture seule, non-root, jeton de compte de service non monté (l'API Kubernetes répond 403 au pod de sonde) |
| Dépendances | 0 vulnérabilité NuGet. L'audit l'a confirmé indirectement : un projet hors de la gestion centrale des paquets récupère `Microsoft.Bcl.Cryptography` 10.0.2 (GHSA-jhxf-6qff-p2jg, haute), alors que le dépôt l'épingle en 10.0.16 |

## 8.4 Plan de remédiation

### Règles de priorisation

1. **La criticité d'abord.** Les constats critiques et élevés sont traités au premier sprint : ils bloquent toute
   ouverture au public.
2. **À criticité égale, l'action la moins coûteuse.** R-01 (une demi-journée) passe avant R-02 (deux jours).
3. **Une action qui ferme plusieurs constats est regroupée.** Par exemple, R-05 traite A-05 et A-06 avec le même
   jeu de NetworkPolicies.
4. **Les dépendances sont respectées.** Le maillage de services (mTLS) est en option dans R-06, car il suppose
   l'ingénieur DevOps encore à recruter ([03 § 3.1](03-competences-formation.md)).
5. **Chaque action a une preuve de clôture automatisée** : une sonde qui passe à « OK », un test qui n'est plus
   ignoré ou une alerte qui se déclenche. Une action sans preuve n'est pas close.

### Horizon 1 : sprint 1, bloquant pour toute mise en ligne

| Action | Constat | Mesures | Responsable | Effort | Preuve de clôture |
|---|---|---|---|---|---|
| **R-01** Séparer la démonstration de l'environnement déployé | A-01 | Realm de cluster **sans utilisateurs** ; comptes de démo conservés dans un fichier réservé à Docker Compose et aux tests ; `collector-cli` absent du realm de cluster (comptes de test du scénario de charge en écriture créés par script, avec mots de passe aléatoires) ; règle Gitleaks personnalisée pour les mots de passe d'un export de realm | Lead dev | 0,5 j | Sonde A-01 : « refusé » |
| **R-02** Renforcer RG-07 | A-02 | (1) Normaliser avant détection : forme NFKC (chiffres pleine chasse), retrait des séparateurs entre chiffres, nombres en lettres, mots `arobase`/`at`/`point`/`dot`. (2) Extensions de domaine tirées de la liste publique des suffixes plutôt que d'une liste fixe. (3) Pseudonymes `@…` et raccourcisseurs d'URL. (4) Un **score de suspicion** envoie l'annonce en revue manuelle (déjà prévue par RG-08) au lieu d'un refus sec, ce qui limite l'effet des faux positifs. (5) Signalement par les acheteurs | Dév. back-end + PO | 2 j | Test `Detects_obfuscated_contact_information` réactivé et vert ; corpus de descriptions ordinaires toujours sans faux positif |
| **R-03** Fermer l'administration de Keycloak | A-03 | Protection contre la force brute et politique de mot de passe sur `master` ; administrateur nominatif avec OTP, puis suppression du compte d'amorçage ; Keycloak joignable depuis `collector` par les seuls pods des API (podSelector) ; administration réservée au `kubectl port-forward` d'un opérateur | Lead dev + DevOps | 1 j | Sondes A-03 : console inaccessible depuis `collector`, compte verrouillé après 10 échecs |
| **R-04** Sauvegarder PostgreSQL | A-04 | Sauvegardes CNPG vers un stockage objet chiffré (S3 compatible en bac à sable, stockage objet du fournisseur en production) ; archivage continu des WAL (restauration à un instant donné) ; rétention 30 jours ; **test de restauration mensuel chronométré** | DevOps (lead dev en attendant le recrutement) | 2 j | Restauration réussie, RPO < 5 min et RTO < 1 h mesurés |

### Horizon 2 : sprints 2 et 3, avant la mise en production

| Action | Constat | Mesures | Responsable | Effort | Preuve de clôture |
|---|---|---|---|---|---|
| **R-05** Segmentation par pod et filtrage sortant | A-05, A-06 | `podSelector` sur chaque flux vers les données (catalog → base catalog, etc.) ; *egress* refusé par défaut dans chaque namespace, sauf DNS et les destinations nécessaires | DevOps | 2 j | Sondes A-05 et A-06 : « bloqué » ; parcours fonctionnel inchangé |
| **R-06** Chiffrer et authentifier les flux internes | A-07 | PostgreSQL en `VerifyFull` avec l'AC de CNPG ; AMQPS (5671) avec un certificat émis par cert-manager ; Keycloak en HTTPS interne et `RequireHttpsMetadata=true`. Option : maillage de services (Linkerd) qui apporte le mTLS partout | DevOps + dév. back-end | 3 j | SonarQube S5332 : 0 ; connexion refusée avec un certificat non reconnu |
| **R-07** Anti-abus robuste | A-08 | Préserver l'IP client (`externalTrafficPolicy: Local` ou PROXY protocol, `forwardedHeaders.trustedIPs` dans Traefik) ; limite **par utilisateur** sur les écritures (`RateLimiter` ASP.NET Core partitionné par `sub`) ; verrouillage Keycloak progressif et CAPTCHA après plusieurs échecs | Dév. back-end + DevOps | 1,5 j | Test d'intégration : 429 pour un utilisateur, pas pour son voisin ; campagne k6 en écriture |
| **R-08** Détecter | A-09 | Événements Keycloak activés et exportés ; règles d'alerte Prometheus (pics de 401/403/429/5xx, verrouillages, erreurs de consommation) envoyées vers Teams (Office 365 de l'entreprise) ; pool Npgsql nommé (`Application Name`) ; scrutation de l'outbox exclue de l'échantillonnage | DevOps | 2 j | Alerte reçue lors d'un rejeu de la sonde de force brute |
| **R-09** Sécuriser la chaîne d'approvisionnement | A-10 | Images de base épinglées par empreinte, tenues à jour par Dependabot ; signature cosign sans clé (OIDC GitHub) dans la CI ; politique d'admission Kyverno (registre GHCR et signature obligatoires) ; analyse d'exploitabilité (VEX) des 3 CVE Keycloak, mise à jour dès qu'un correctif paraît | DevOps + security champion | 3 j | Une image non signée est refusée par le cluster |
| **R-10** Supprimer les points uniques de défaillance | A-11 | Keycloak à 2 réplicas avec PDB (possible depuis la politique `allow-keycloak-cluster`) ; RabbitMQ à 3 nœuds avec files *quorum* | DevOps | 1 j | Suppression d'un pod de chaque composant pendant un test de charge : 0 erreur |
| **R-11** Un realm par environnement | A-12 | URL de retour exactes par environnement ; vérification d'email obligatoire ; `webOrigins` explicites ; inscription soumise à une limite de débit | Lead dev | 0,5 j | Sonde A-12 : « refusée » |

### Horizon 3 : amélioration continue

| Action | Constat | Mesures | Responsable |
|---|---|---|---|
| **R-12** Secrets | A-13 | Chiffrement d'etcd (natif chez les fournisseurs Kubernetes managés) ; coffre-fort de secrets avec External Secrets Operator ; secrets montés en fichiers plutôt qu'en variables d'environnement | DevOps |
| **R-13** Vérification indépendante | Toutes | Test d'intrusion externe avant l'ouverture au public (prestation prévue en [03 § 3.1](03-competences-formation.md)) ; `run-probes.sh` exécuté chaque nuit sur l'environnement de recette ; revue trimestrielle de ce document par le security champion | Lead dev, security champion |

### Action ajoutée après l'audit

| Action | Constat | Mesures | Responsable | Effort | Preuve de clôture | Échéance |
|---|---|---|---|---|---|---|
| **R-14** Chiffrer la télémétrie | A-14 | Certificat cert-manager pour l'OTel Collector, récepteur OTLP en TLS ; exportateur des API en `https://`, avec l'AC interne ; NetworkPolicy limitée au port TLS. Alternative : maillage de services (option de R-06) | DevOps (lead dev en attendant) | 0,5 j | Sonde : OTLP en clair refusé depuis une API ; traces toujours reçues dans Jaeger ; S5332 clos dans SonarQube Cloud | Sprint 1 (janvier 2027) |

Le constat est accepté dans SonarQube Cloud jusqu'à cette échéance, avec un renvoi vers R-14 : il reste visible
dans le tableau de bord. La correction n'a pas été faite immédiatement : elle touche à l'observabilité de tout le
cluster, et sa criticité (moyenne) ne justifiait pas ce risque juste avant la démonstration.

### Calendrier

```mermaid
gantt
    title Plan de remédiation (sprints de 2 semaines)
    dateFormat YYYY-MM-DD
    axisFormat %d/%m
    section Horizon 1 (critique, élevé)
    R-01 Comptes de démo          :crit, r01, 2027-01-04, 1d
    R-03 Administration Keycloak  :crit, r03, after r01, 1d
    R-02 Renforcer RG-07          :crit, r02, 2027-01-04, 3d
    R-04 Sauvegardes PostgreSQL   :crit, r04, 2027-01-06, 3d
    section Horizon 2 (moyen)
    R-11 Realm par environnement  :r11, 2027-01-18, 1d
    R-05 Segmentation et egress   :r05, 2027-01-18, 2d
    R-07 Anti-abus                :r07, 2027-01-20, 2d
    R-10 Haute disponibilité      :r10, 2027-01-22, 1d
    R-08 Détection et alertes     :r08, 2027-01-25, 2d
    R-06 Chiffrement interne      :r06, 2027-02-01, 3d
    R-09 Chaîne d'approvisionnement :r09, 2027-02-04, 3d
    section Horizon 3
    R-13 Test d'intrusion externe :milestone, r13, 2027-02-15, 0d
```

**Charge totale : 5,5 jours-homme** pour l'horizon 1, qui tient dans le sprint 1 avec le lead dev et les deux
développeurs back-end, et **13 jours-homme** pour l'horizon 2. Environ 9 de ces 13 jours relèvent de l'ingénieur
DevOps encore à recruter. S'il n'est pas en poste au sprint 2, le lead dev prend R-05 et R-08 ; R-06 et R-09 glissent
d'un sprint. Le module 1 de la formation Kubernetes ([03 § 3.3](03-competences-formation.md)) prépare les
développeurs à prendre ces actions en binôme.

### Risques résiduels acceptés

| Risque | Pourquoi il est accepté | Suivi |
|---|---|---|
| Contournement de RG-07 par un vendeur déterminé (en images, en plusieurs messages) | Aucune détection automatique n'est exhaustive ; ce qui protège vraiment la commission, c'est l'intérêt du paiement sur le site (protection de l'acheteur, avis) | Taux d'annonces signalées puis confirmées, mesuré par la revue manuelle |
| CVE Keycloak sans correctif publié | Aucune version corrigée n'existe ; après R-03, Keycloak n'est plus joignable que par les API et l'administration est protégée contre la force brute | Scan nocturne ; mise à jour sous 7 jours après publication du correctif |
| Console d'administration Keycloak encore joignable depuis un pod d'API compromis (constat après R-03, toujours ouvert après l'horizon 2) | Le filtrage par chemin (`/admin`) relève de la couche 7, hors de portée des NetworkPolicies. R-06 a été livré sans maillage de services, donc sans politique d'autorisation par chemin. Le mot de passe aléatoire de 32 caractères, le verrouillage après 10 échecs et désormais l'alerte `ComptesVerrouilles` (R-08) rendent l'attaque impraticable et visible | Nom d'hôte d'administration dédié (`KC_HOSTNAME_ADMIN`) servi par un port distinct, ou maillage de services : à trancher avant la mise en production |
| Un seul Keycloak dans le bac à sable | La VM Minikube (7,6 Go) et l'hôte (15,3 Go, 2 Go libres) ne tiennent pas 2 Keycloak, 3 RabbitMQ et 3 PostgreSQL redémarrant ensemble (incident D14). La bascule a été **prouvée** avec 2 réplicas, puis le bac à sable est revenu à 1 (`-KeycloakReplicas 1`) | Production : 2 réplicas, valeur par défaut de `deploy.ps1` |
| Sauvegardes sur le même nœud que la base (bac à sable) | Limite propre à Minikube : elles protègent contre l'erreur humaine et la corruption logique, pas contre la perte du nœud | En production : stockage objet managé, autre région, verrouillage d'objets (WORM) |
| Cluster de démonstration sur un seul nœud | Limite propre à Minikube, sans objet en production | — |
| Clé de chiffrement d'etcd sur le nœud d'etcd (bac à sable, après R-12) | La clé protège les copies et sauvegardes d'etcd, pas un administrateur du nœud. Sur Minikube, il n'existe pas de service de gestion de clés | Production : chiffrement KMS v2, clé dans Azure Key Vault (natif sur AKS) |
| Keycloak lit encore ses secrets (base, administrateur d'amorçage) en variables d'environnement (après R-12) | Keycloak ne lit sa configuration qu'en variables ou en options ; ces deux secrets ne sont accessibles qu'au pod Keycloak, sans shell, dans un namespace où l'admission n'accepte que nos images. La rotation du mot de passe de base demande un redémarrage progressif de Keycloak | Source de configuration *keystore* de Keycloak, à évaluer avec le coffre-fort de secrets |
| Rotation : fenêtre de quelques secondes où une **nouvelle** connexion peut être refusée (après R-12) | Le serveur et les fichiers montés ne changent pas au même instant. Les connexions déjà ouvertes des pools masquent cette fenêtre, et aucune erreur n'a été observée | Deux comptes utilisés en alternance, avec le coffre-fort de secrets |

## 8.5 Mise en œuvre de l'horizon 1 (19/12/2026)

L'horizon 1 a été livré dès la fin de l'audit, avant tout autre développement. C'est une application directe de la
règle n° 1 : les constats critiques et élevés bloquent tout le reste.

| Action | Ce qui a été livré | Écart par rapport au plan | Preuve de clôture |
|---|---|---|---|
| **R-01** | Le realm de cluster est **dérivé** de `collector-realm.json` par `deploy.ps1` : comptes de démonstration et clients à mot de passe direct sont retirés, et le script **refuse de déployer** s'il en reste. Les comptes déjà importés ont été supprimés par kcadm ([`configure-cluster.sh`](../deploy/keycloak/configure-cluster.sh), idempotent). Une règle Gitleaks ([`.gitleaks.toml`](../.gitleaks.toml)) détecte tout mot de passe dans un export de realm, sauf les `*-dev-password` du seul fichier de développement | Une dérivation plutôt qu'un second fichier : une seule source de vérité, donc pas de dérive entre les deux realms | Sonde A-01 : **refusé** ; le realm dérivé s'importe dans un Keycloak vierge (2 clients, 0 compte) ; la règle Gitleaks détecte une copie des comptes hors du fichier autorisé, et l'historique reste à 0 fuite |
| **R-02** | Détecteur à deux niveaux : une coordonnée **en clair** est refusée, une coordonnée **masquée** envoie l'article en **revue manuelle**. Normalisation NFKC, retrait des séparateurs entre chiffres, numéros internationaux `+…`, `arobase`/`[at]`/`(dot)`/`point`, pseudonymes `@…`, domaine suivi d'un chemin quelle que soit l'extension, suite de 5 nombres écrits en lettres | Liste élargie d'extensions courantes plutôt que la liste publique des suffixes, qui produirait trop de faux positifs sur les fautes de frappe (« neuf.De plus »). Signalement par les acheteurs reporté : il suppose la fiche article du front, hors POC | Corpus d'abus **12/12** (test réactivé) ; **0 faux positif** sur 13 descriptions ordinaires, dont 8 ajoutées pour l'occasion (ISBN, code-barres EAN, dates, numéro de série, « point de retrait »…) ; 3 scénarios Gherkin ajoutés à US-03 (36 au total) ; 100 % des branches du détecteur couvertes |
| **R-03** | Realm `master` : verrouillage temporaire après 10 échecs (attente croissante jusqu'à 15 min) et politique de mot de passe (16 caractères). Keycloak n'est plus joignable que par les pods des API (`namespaceSelector` **et** `podSelector`) | Administrateur nominatif avec OTP reporté en horizon 2 : kcadm, utilisé par le déploiement, ne gère pas l'OTP. Il faut d'abord un compte de service dédié au déploiement. Console encore joignable depuis une API compromise (risque résiduel ci-dessus) | Sondes A-03 : console **inaccessible** depuis un pod quelconque de `collector` ; depuis une API, après 10 échecs, le bon mot de passe est **refusé** (le test vérifie d'abord que Keycloak est joignable) |
| **R-04** | Plugin Barman Cloud v0.16.0 (l'intégration native disparaît en CNPG 1.32) ; archivage continu des WAL (`archive_timeout` 60 s) ; sauvegarde quotidienne à 02:00 ; rétention 30 jours ; stockage S3 **Versity Gateway 1.12** dans un namespace `backup` isolé, en **HTTPS vérifié** par l'AC interne ; `deploy.ps1` garantit l'archivage et une première sauvegarde réussie ; test de restauration chronométré ([`restore-test.sh`](../deploy/k8s/backup/restore-test.sh)) | Versity Gateway plutôt que MinIO : MinIO ne publie plus d'images communautaires | Restauration complète dans un cluster éphémère : **RPO mesuré 11 s** (cible 300 s), **RTO mesuré 47 s** (cible 3 600 s), nombre d'articles identique ; sonde A-04 : stockage **inaccessible** depuis `collector` |

**Incidents de mise en œuvre**, ajoutés au journal des incidents de [07 § 7.5](07-deploiement-montee-en-charge.md) :
- la sauvegarde « immédiate » de la planification partait avant que le plugin soit actif dans le cluster et échouait ;
- kcadm écrit sur stderr, et Windows PowerShell 5.1 en faisait une erreur fatale ;
- en PowerShell 5.1, `$null -notmatch` vaut faux, donc la sauvegarde initiale n'était jamais créée.

Ces trois incidents ont été vus parce que `deploy.ps1` **vérifie** l'état atteint (sauvegarde réussie) au lieu de
supposer que l'application des manifests suffit.

## 8.6 Mise en œuvre de l'horizon 2 (20/12/2026)

L'horizon 2 a été livré à la suite, dans l'ordre du calendrier sauf R-06, avancé avant R-08 et R-09 : chiffrer les
flux change les ports, donc les NetworkPolicies de R-05, et il valait mieux les écrire une seule fois.

| Action | Ce qui a été livré | Écart par rapport au plan | Preuve de clôture |
|---|---|---|---|
| **R-05** | **Sortie refusée par défaut** dans les 5 namespaces applicatifs (DNS seul autorisé), puis une politique par flux nécessaire. Les flux vers les données sont filtrés par **rôle de pod** : label `app.kubernetes.io/component` (`api`, `migration`) en plus du namespace. L'accès des pods CNPG à l'API Kubernetes est généré par `deploy.ps1` à partir des adresses réelles du cluster. **31 NetworkPolicies** (20 avant), entrée et sortie ([`50-network-policies.yaml`](../deploy/k8s/apps/50-network-policies.yaml)) | La base catalog et la base notifications partagent un cluster CNPG : la segmentation « catalog → base catalog » est assurée par les comptes PostgreSQL, pas par le réseau | Sondes A-05 et A-06 : **bloqué** ; [`smoke-test.sh`](../deploy/audit/smoke-test.sh) (nouveau) : parcours authentifié vendeur → abonnement → baisse de prix → notification **inchangé** ; restauration toujours réussie |
| **R-06** | Une seule AC interne (cert-manager) pour tous les flux, distribuée dans les namespaces par `deploy.ps1`. PostgreSQL : certificat serveur cert-manager, clients en **`VerifyFull`** (API, migrations, Keycloak). RabbitMQ : **AMQPS 5671** seul joignable. Keycloak : **HTTPS 8443** interne, `RequireHttpsMetadata=true`, Traefik vérifie le certificat (`ServersTransport`). Les API valident la chaîne contre l'AC interne seulement (`InternalCertificateAuthority`, 8 tests) | Pas de maillage de services : le mTLS n'authentifie pas encore le client au niveau réseau (les mots de passe le font). Les ports en clair 5672 et 8080 restent ouverts **dans** les pods (sondes de santé, kcadm local), mais aucune NetworkPolicy n'y mène | Sondes R-06 : 5672 et 8080 **bloqués** depuis une API ; certificats de Keycloak et de PostgreSQL émis par « Collector Sandbox CA » ; une AC inconnue est refusée (tests unitaires) ; parcours de bout en bout sur TLS |
| **R-07** | Limite **par utilisateur** (`sub`) sur les écritures : 30 par minute en fenêtre glissante, réponse 429 `problem+json` avec `Retry-After` ([`RateLimitingExtensions.cs`](../src/Collector.ServiceDefaults/Hosting/RateLimitingExtensions.cs)). Inscription Keycloak limitée à 5 par minute par IP (Traefik). Configuration de préservation de l'IP client documentée dans les valeurs Traefik | Pas de CAPTCHA : il suppose le thème de connexion du front, hors POC. Préservation de l'IP sans objet sur Minikube (un seul nœud, pas de répartiteur). Campagne k6 en écriture réalisée ensuite (20/12/2026) : 2 000 écritures par passage, 0 réponse 429 avec 15 écritures par minute et par vendeur | Test d'intégration : la 4e écriture d'Alice reçoit **429**, celle de Bob **201**, les lectures restent servies |
| **R-08** | Événements Keycloak (connexions, administration) activés, conservés 30 jours et exportés en métriques ; **Alertmanager** et 8 règles d'alerte : sécurité (connexions en échec en série, comptes verrouillés, refus d'accès, limite de débit, quota) et exploitation (5xx, outbox en échec, messages rejetés). Pools Npgsql nommés ; scrutation de l'outbox exclue du traçage | Récepteur Teams laissé en commentaire : il faut l'URL du webhook de l'entreprise. Le bac à sable affiche les alertes dans Alertmanager | Rejeu de la sonde de force brute : alertes **`ConnexionsEnEchecEnSerie`** et **`ComptesVerrouilles`** actives dans Alertmanager ; 0 trace de scrutation dans Jaeger (77 % des traces à l'audit) |
| **R-09** | Images de base épinglées par empreinte (API et Keycloak) ; signature **cosign sans clé** et attestation SBOM CycloneDX dans la CI ; **politique d'admission** native (`ValidatingAdmissionPolicy`) qui n'admet dans `collector` et `identity` que les images du projet et l'image de sonde épinglée ; analyse VEX (OpenVEX) des 3 CVE Keycloak, prise en compte par Trivy | Politique native plutôt que Kyverno : aucun composant de plus à exploiter, mais elle contrôle le registre, **pas la signature**. La vérification de signature (Kyverno ou Sigstore policy-controller) est reportée à la production, où les images viennent de GHCR | Images `nginx`, `ghcr.io/attacker/…` et `curl` non épinglé **refusées** à l'admission ; images du projet admises ; Trivy avec VEX : 0 haute, 3 supprimées justifiées. **Signatures vérifiées** le 20/12/2026 (commit `646dd03`, après la correction de l'incident D21) : pour les 3 images publiées sur GHCR, `cosign verify` et `cosign verify-attestation --type cyclonedx` réussissent ; le certificat désigne le workflow `ci.yml` sur `refs/heads/main`, et une vérification qui exige l'identité d'un autre dépôt **échoue** |
| **R-10** | Keycloak à **2 réplicas** avec PDB et mise à jour sans pic de mémoire (`maxSurge 0`) ; RabbitMQ à **3 nœuds**, files *quorum* répliquées sur 3 membres, PDB | Bac à sable ramené à 1 Keycloak faute de mémoire (risque résiduel ci-dessus) | `smoke-test.sh --failover` : suppression d'un Keycloak puis d'un nœud RabbitMQ pendant 90 s de trafic : **0 connexion et 0 écriture en échec sur 18**, **18 notifications sur 18** reçues |
| **R-11** | Realm de cluster : URL de retour **https exactes**, `webOrigins` explicites, vérification d'email obligatoire ; mise à jour du realm à chaque déploiement (et non plus seulement à la création) | — | Sonde A-12 : **refusée** |

**Incidents de mise en œuvre** (détail en [07 § 7.5](07-deploiement-montee-en-charge.md), D13 à D17) :
- le passage de RabbitMQ de 1 à 3 nœuds restait bloqué : les files *quorum* existantes n'avaient qu'un membre ;
- le redémarrage simultané de 2 Keycloak, 3 RabbitMQ et 3 PostgreSQL a saturé l'hôte (sondes en échec, bascule
  PostgreSQL) ;
- `minikube image load` ne remplace pas une image de même tag : le cluster exécutait l'ancien code, d'où des 401
  incompréhensibles ;
- l'opérateur de topologie RabbitMQ passe en HTTPS une fois TLS activé et ne connaissait pas l'AC interne ;
- les deux premières alertes ne se déclenchaient jamais : `increase()` ignore la première valeur d'un compteur nouveau.

Chacun a été vu en **vérifiant** l'état atteint (parcours de bout en bout, alerte réellement reçue) et non en
constatant que les manifests s'appliquaient.

## 8.7 Mise en œuvre de l'horizon 3 (20/12/2026)

L'horizon 3 relève de l'amélioration continue. Ce qui pouvait être livré et **vérifié** sur le bac à sable l'a été ;
le reste est préparé pour être déclenché sans nouvelle conception (recette, prestataire).

| Action | Ce qui a été livré | Écart par rapport au plan | Preuve de clôture |
|---|---|---|---|
| **R-12** Secrets | (1) **Chiffrement au repos des Secrets dans etcd** (secretbox) par [`encrypt-secrets.sh`](../deploy/k8s/platform/encrypt-secrets.sh) : clé générée hors du dépôt, option de l'API server enregistrée dans le profil Minikube pour survivre aux redémarrages, Secrets existants réécrits. (2) Identifiants des API et des migrations **montés en fichiers** (volume projeté, mode 0440, groupe du pod) au lieu de variables d'environnement ; chaînes de connexion sans identifiants ; le mot de passe est **relu à chaque nouvelle connexion** ([`SecretFiles`](../src/Collector.ServiceDefaults/Security/SecretFiles.cs)). (3) **Rotation sans redémarrage** par [`rotate-credentials.sh`](../deploy/k8s/rotate-credentials.sh) : PostgreSQL (rôles gérés par CNPG, propriétaire de la base compris) et RabbitMQ (opérateur de topologie) | Coffre-fort de secrets (External Secrets Operator) **non déployé** : sans coffre réel derrière, il n'ajoutait qu'un composant. Il est prévu avec Azure Key Vault en production, où il apportera aussi les deux comptes en alternance. Keycloak garde ses secrets en variables (risque résiduel) | Avant : **74 Secrets sur 74 en clair** dans etcd, lus directement avec etcdctl ; après : **0 sur 73**. Sondes A-13 : etcd chiffré, aucune variable d'environnement des API issue d'un Secret. Rotation sur le cluster : mot de passe PostgreSQL de catalog et mot de passe AMQP de notifications changés, connexions existantes **fermées de force** côté serveur, pods restés prêts, **0 redémarrage**, parcours de bout en bout validé ensuite. Test d'intégration : la connexion suivante utilise le nouveau mot de passe, et le refus avant la mise à jour du fichier prouve qu'il vient bien du fichier |
| **R-13** Vérification indépendante | (1) **Cahier des charges du test d'intrusion** ([09](09-test-intrusion-cahier-des-charges.md)) : boîte grise, périmètre priorisé sur la logique métier et RG-07, règles d'engagement, contre-test inclus, prestataire qualifié PASSI. (2) `run-probes.sh` renvoie un code d'erreur au premier écart ; job nocturne sur la recette, **inactif** tant que la recette n'existe pas (variable `RECETTE_ENABLED`, runner auto-hébergé, aucun kubeconfig dans GitHub). (3) **Revue trimestrielle** : un workflow ouvre chaque trimestre une issue avec la [liste de contrôle](../.github/security-review-checklist.md) | Le test d'intrusion lui-même et les sondes sur la recette attendent respectivement le prestataire et l'environnement | Sondes : 28 contrôles, 0 écart, code de sortie 0 ; actionlint sans constat sur les deux workflows |

**Incident de mise en œuvre** (D18 en [07 § 7.5](07-deploiement-montee-en-charge.md)) : la première rotation n'a pas
été appliquée par CNPG, qui ne surveille que les Secrets portant le label `cnpg.io/reload`. Les pods lisaient déjà le
nouveau mot de passe et sont passés **non prêts**. Le script l'a détecté (version du Secret appliquée par CNPG
comparée à la version écrite) et s'est arrêté. Avec le label, posé désormais par `deploy.ps1`, CNPG a appliqué le
mot de passe en quelques secondes et les pods sont redevenus prêts **sans redémarrage**. Sans ce contrôle, la
rotation aurait semblé réussir et la panne serait apparue plus tard, à la première reconnexion.

## 8.8 Suivi

| Indicateur | Audit (19/12/2026) | Après l'horizon 1 (19/12/2026) | Après l'horizon 2 (20/12/2026) | Après l'horizon 3 (20/12/2026) | Cible avant mise en production |
|---|---|---|---|---|---|
| Écarts relevés par `run-probes.sh` | **7 / 21** | **4 / 22** (A-05 ×2, A-06, A-12 : horizon 2) | **0 / 26** | **0 / 28** | 0 |
| Constats ouverts : critiques et élevés / moyens / faibles | **4** / 8 / 1 | **0** / 8 / 1 | **0** / 0 / 1 | **0 / 0 / 0** (A-13 clos, part Keycloak acceptée en risque résiduel) ; puis **0 / 1 / 0** avec A-14, relevé par SonarQube Cloud (R-14 planifiée) | 0 critique ni élevé |
| Contournements RG-07 détectés (corpus) | **1 / 12** | **12 / 12**, 0 faux positif sur 13 textes ordinaires | **12 / 12**, 0 faux positif | **12 / 12**, 0 faux positif | 12 / 12, sans faux positif |
| Restauration de sauvegarde testée | Jamais | **RPO 11 s, RTO 47 s** | **RPO 0 s, RTO 90 s** (TLS de bout en bout) | Inchangé | Mensuelle, RPO < 5 min, RTO < 1 h |
| Flux internes chiffrés et vérifiés | 0 / 4 | 1 / 4 (stockage de sauvegarde) | **4 / 4** (PostgreSQL, AMQP, Keycloak, sauvegarde) | 4 / 4 ; **4 / 5** en comptant la télémétrie (A-14) | Tous |
| Alerte sur une attaque rejouée | Aucune | Aucune | **2 alertes** (force brute) | 2 alertes | Reçue par l'équipe sous 5 min |
| Erreurs pendant la perte d'un pod Keycloak ou RabbitMQ | Non mesuré (1 seul pod de chaque : coupure certaine) | Idem | **0 / 36** | 0 / 36 | 0 |
| Secrets en clair dans etcd | 74 / 74 (mesuré à l'horizon 3) | Idem | Idem | **0 / 73** | 0 |
| Rotation d'un mot de passe applicatif | Redémarrage des pods | Idem | Idem | **Sans redémarrage**, vérifiée | Trimestrielle |
| Test d'intrusion externe | — | — | — | Cahier des charges prêt | Fait, contre-test sans critique ni élevé |

Le plan est relu à chaque fin de sprint. Les constats nouveaux remontés par la CI ou les sondes y sont ajoutés avec
la même cotation. Ces indicateurs complètent l'indicateur 3 (sécurité) de [01](01-indicateurs-qualite.md).

**Limites de l'audit.** L'audit n'a pas couvert :
- les résultats de l'analyse statique CodeQL : le job tourne dans la CI depuis, et ses alertes arrivent dans l'onglet
  *Security* du dépôt, où elles sont traitées comme les autres constats ;
- le scénario de charge en écriture, mesuré depuis à 40 itérations/s (p95 écriture : 8,8 à 11,7 ms, voir
  [07 § 7.4](07-deploiement-montee-en-charge.md)) ; la pleine charge attend la recette ;
- les modules absents du POC : paiement, chat ;
- le front de démonstration, ajouté après l'audit (21/12/2026). Ses protections sont décrites en
  [05 § 5.3](05-architecture.md#zones-de-confiance-et-contrôles) (politique de contenu stricte, Trusted Types, PKCE,
  pod sans aucun flux sortant) et ne changent pas le résultat des sondes (0 / 28). Ses comptes de démonstration
  respectent R-01 : absents du realm versionné, mot de passe aléatoire, supprimés après l'enregistrement
  ([`demo-data.sh --delete`](../deploy/k8s/demo-data.sh)).

Le test d'intrusion externe (R-13) reste indispensable : un audit réalisé par l'équipe qui a construit le système a
les angles morts de ses concepteurs.

### Reproduire l'audit

Cluster déployé au préalable par `./deploy/k8s/deploy.ps1` (voir [07](07-deploiement-montee-en-charge.md)), puis :

```bash
deploy/audit/run-probes.sh              # 28 contrôles, code de sortie 1 au premier écart
deploy/audit/smoke-test.sh              # parcours authentifié de bout en bout (comptes temporaires)
deploy/audit/smoke-test.sh --failover   # idem sous trafic, en supprimant un Keycloak puis un nœud RabbitMQ
deploy/k8s/backup/restore-test.sh       # restauration chronométrée : RPO et RTO mesurés
deploy/audit/etcd-secrets.sh            # Secrets en clair dans etcd (lecture directe, sans l'API server)
# R-09 : signature et attestation SBOM d'une image publiée par la CI (empreinte : résumé du job « Image … »)
cosign verify ghcr.io/alexismettendorff/collector-catalog-api@sha256:<empreinte> \
  --certificate-identity-regexp '^https://github.com/AlexisMettendorff/Bloc3_Projet_Collector/' \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com
cosign verify-attestation --type cyclonedx ghcr.io/alexismettendorff/collector-catalog-api@sha256:<empreinte> \
  --certificate-identity-regexp '^https://github.com/AlexisMettendorff/Bloc3_Projet_Collector/' \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com
deploy/k8s/rotate-credentials.sh catalog db --reconnect   # rotation prouvée : connexions fermées, 0 redémarrage
dotnet test tests/Collector.Catalog.UnitTests   # corpus d'abus RG-07 et garde-fous contre les faux positifs
```
