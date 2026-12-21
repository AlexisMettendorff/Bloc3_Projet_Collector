# 1. Indicateurs de qualité logicielle

> Phase 1 — Structuration du processus de développement
> Référentiel : **ISO/IEC 25010:2023** (modèle de qualité produit, 9 caractéristiques)

## 1.1 Objectifs de qualité de Collector.shop

Les exigences du contexte sont traduites en objectifs de qualité, rattachés aux caractéristiques ISO 25010.
Seules les caractéristiques **prioritaires pour la v1** sont instrumentées par un indicateur.

| Caractéristique ISO 25010 | Exigence du contexte | Priorité v1 |
|---|---|---|
| **Adéquation fonctionnelle** (complétude, exactitude) | Parcours achat/vente, validation des articles, notification de changement de prix | Haute |
| **Efficacité de performance** (comportement temporel, capacité) | Catalogue public consulté sans authentification → pics de trafic (campagnes marketing, salons) | Haute |
| **Fiabilité** (disponibilité, tolérance aux pannes) | Transactions financières, commission de 5 % : une indisponibilité = perte de CA | Haute |
| **Sécurité** (confidentialité, intégrité, authenticité, non-répudiation) | Paiement CB, données personnelles (RGPD), interdiction d'échanger email/téléphone | **Critique** |
| **Maintenabilité** (modularité, analysabilité, modifiabilité, testabilité) | « Faciliter la mise à jour et l'ajout rapide de fonctionnalités » (enchères, live, bot…) | Haute |
| **Flexibilité** (adaptabilité, scalabilité) | Montée en charge, outil anti-fraude interne ou acheté (intégration découplée) | Moyenne |
| Capacité d'interaction (accessibilité, i18n) | Internationalisation et accessibilité exigées | Moyenne (POC : front de démonstration seulement, non mesuré) |
| Compatibilité (interopérabilité) | Intégration outil anti-fraude, sites partenaires publicitaires | Moyenne |
| Sûreté | Non applicable (pas de risque physique) | — |

## 1.2 Les quatre indicateurs retenus

Chaque indicateur est **mesuré par un outil versionné dans le dépôt**, possède un **seuil bloquant** (quality gate)
et une **tendance suivie à chaque sprint**. Un indicateur sans mesure outillée n'est pas retenu :
il ne serait pas suivi dans la durée. Les indicateurs 1 à 3 sont mesurés par la CI à chaque push ; l'indicateur 4
l'est par des scripts k6 lancés dans le cluster, à automatiser avec l'environnement de recette
([02 § 2.6](02-devsecops-cicd.md#26-conformité-de-la-chaîne-au-processus-décrit)).

### Indicateur 1 — Couverture et réussite des tests (adéquation fonctionnelle, fiabilité, maintenabilité/testabilité)

| | |
|---|---|
| **Définition** | (a) % de lignes et de branches couvertes par les tests automatisés, mesuré **sur le code nouveau ou modifié** ; (b) % de critères d'acceptation du backlog couverts par un test d'acceptation qui passe |
| **Formule** | (a) lignes couvertes / lignes exécutables (Coverlet, format OpenCover) ; (b) scénarios Gherkin au vert / critères d'acceptation des US du sprint |
| **Outils** | xUnit, Coverlet, ReportGenerator, Reqnroll (BDD), SonarQube Cloud |
| **Seuils** | Couverture du code nouveau **≥ 80 %** (bloquant) ; couverture globale ≥ 70 % (objectif) ; **100 %** des critères d'acceptation automatisés au vert pour qu'une US soit « Done » |
| **Fréquence** | À chaque pull request et à chaque merge sur `main` |

**Effet sur la dette technique** : un code non testé ne peut pas être refactorisé sans risque, donc il ne l'est jamais et la dette s'accumule. Imposer le seuil **sur le code nouveau** (et non sur le global) empêche d'ajouter du code non testé, sans bloquer l'équipe sur l'existant. Le lien critère d'acceptation → test garantit que la non-régression fonctionnelle reste vérifiable quand le code évolue (ajout des enchères, du live…).

### Indicateur 2 — Dette technique et maintenabilité du code (maintenabilité : modularité, analysabilité, modifiabilité)

| | |
|---|---|
| **Définition** | Ratio de dette technique (méthode SQALE) et note de maintenabilité, complétés par le taux de duplication et la complexité cognitive |
| **Formule** | Ratio de dette = temps estimé de correction des *code smells* / temps estimé de développement du code (≈ 30 min par ligne). Note A si ratio ≤ 5 %, B ≤ 10 %, C ≤ 20 %, D ≤ 50 %, sinon E |
| **Outils** | SonarQube Cloud (analyse à chaque PR), analyseurs Roslyn `.NET` (`AnalysisLevel=latest-recommended`, *warnings as errors*), `.editorconfig` |
| **Seuils** | Note de maintenabilité **A sur le code nouveau** (bloquant) ; duplication sur le code nouveau **< 3 %** ; complexité cognitive **≤ 15 par méthode** ; 0 *warning* de compilation |
| **Fréquence** | À chaque PR (bloquant) ; tendance du ratio global revue en rétrospective de sprint |

**Effet sur la dette technique** : c'est la mesure **directe** de la dette. La dette est estimée en temps de correction, donc on peut la planifier comme n'importe quelle tâche du backlog. Règle de pilotage : si le ratio global augmente deux sprints de suite, **20 % de la capacité du sprint suivant** est réservée à son remboursement. Les analyseurs Roslyn bloquent les écarts dès la compilation, sur le poste du développeur, avant même la CI.

### Indicateur 3 — Exposition aux vulnérabilités (sécurité : confidentialité, intégrité)

| | |
|---|---|
| **Définition** | (a) Nombre de vulnérabilités **ouvertes**, par sévérité (CVSS), toutes sources confondues ; (b) délai moyen de correction (*MTTR vulnérabilité*) |
| **Sources** | SAST (SonarQube Cloud), SCA (audit NuGet, Dependabot), scan d'image et d'IaC (Trivy), secrets (Gitleaks), DAST (OWASP ZAP, scan d'API authentifié) ; SAST complémentaire (CodeQL) |
| **Seuils** | **0 vulnérabilité critique ou haute** dans un artefact déployé (bloquant) ; 0 secret détecté (bloquant) ; MTTR **≤ 7 jours** pour une critique ou haute, ≤ 30 jours pour une moyenne ; *security hotspots* 100 % revus |
| **Fréquence** | Chaque PR (SAST, SCA, secrets), chaque build d'image (Trivy), chaque PR sur un environnement éphémère (ZAP), scan quotidien planifié (nouvelles CVE sur du code inchangé) |

**Effet sur la dette technique** : la **dette de sécurité** (dépendances obsolètes, CVE non corrigées) est la plus coûteuse : elle grossit sans qu'on touche au code, car de nouvelles CVE sont publiées chaque jour. Le scan quotidien et le MTTR obligent à maintenir les dépendances à jour en continu (petites montées de version fréquentes, via Dependabot) plutôt qu'une grosse migration risquée tous les ans.

### Indicateur 4 — Performance et disponibilité sous charge (efficacité de performance, fiabilité, flexibilité/scalabilité)

| | |
|---|---|
| **Définition** | (a) Latence **p95** des endpoints critiques sous une charge de référence ; (b) taux d'erreur HTTP 5xx ; (c) disponibilité du service (SLO) |
| **Charge de référence** | 100 utilisateurs virtuels simultanés, montée progressive sur 2 min, plateau de 5 min : 80 % de lectures (consultation du catalogue), 20 % d'écritures (création d'article, changement de prix) |
| **Outils** | k6 (scénarios versionnés, seuils *pass/fail*), Prometheus + Grafana (métriques OpenTelemetry), Kubernetes HPA |
| **Seuils** | p95 lecture catalogue **< 300 ms** ; p95 écriture **< 500 ms** ; taux d'erreur **< 1 %** ; disponibilité **≥ 99,5 %** par mois (soit environ 3 h 39 d'indisponibilité tolérée) ; l'HPA ajoute des replicas avant la saturation (CPU > 70 %) |
| **Fréquence** | Test de charge avant chaque release et après un changement d'infrastructure ; *smoke* de performance à chaque déploiement en recette (cible) ; disponibilité mesurée en continu en production |

**Effet sur la dette technique** : les régressions de performance (requêtes N+1, index manquants, appels synchrones bloquants) restent invisibles en test unitaire et s'accumulent jusqu'à l'incident en production. Des seuils k6 versionnés avec le code et comparés d'une release à l'autre permettent d'identifier **quelle livraison** a dégradé la latence, tant que la correction est encore localisée. C'est aussi le principal intrant de l'analyse de sécurité de la phase 3 (résistance à un déni de service).

## 1.3 Synthèse : couverture des caractéristiques

| Caractéristique ISO 25010 | Ind. 1 Tests | Ind. 2 Dette | Ind. 3 Vulnérabilités | Ind. 4 Perf./dispo. |
|---|:---:|:---:|:---:|:---:|
| Adéquation fonctionnelle | ●●● | | | |
| Efficacité de performance | | | | ●●● |
| Fiabilité | ●● | | | ●●● |
| Sécurité | | ● | ●●● | ● |
| Maintenabilité | ●●● | ●●● | ● | |
| Flexibilité (scalabilité) | | ● | | ●● |

## 1.4 Dispositif anti-dette technique

1. **« Clean as you code »** : les seuils bloquants portent sur le **code nouveau**. L'équipe ne peut pas faire croître la dette, sans pour autant être bloquée par l'historique.
2. **Quality gate dans la pull request** : aucun merge sur `main` si un seuil des indicateurs 1, 2 ou 3 n'est pas respecté (protection de branche GitHub).
3. **Visibilité** : un tableau de bord par sprint (SonarQube Cloud + Grafana) affiche la tendance des 4 indicateurs, revu en rétrospective.
4. **Budget de remboursement** : la dette identifiée est saisie au backlog sous forme de tickets estimés ; 20 % de capacité réservée si la tendance se dégrade.
5. **Definition of Done** : une user story n'est terminée que si ses tests d'acceptation passent et si la quality gate est verte.

## 1.5 Mesures effectuées sur le POC

> Section complétée après exécution de la pipeline et des tests de charge (critère 6 : les mesures doivent mettre en évidence des axes d'amélioration).

### État au 20/12/2026

Une ligne par indicateur, dernière mesure. L'historique complet, avec les mesures corrigées et ce que chacune a
appris, suit ce tableau.

| Indicateur | Dernière mesure | Seuil | Statut | Principal axe d'amélioration |
|---|---|---|---|---|
| 1a. Couverture (200 tests) | **92,4 % des lignes, 85,3 % des branches** | ≥ 80 % | ✅ | `AuthExtensions` (69 %) et `PriceChangedConsumer` (78 %) : chemins propres au cluster et erreurs AMQP, à couvrir par des tests d'intégration ciblés |
| 1b. Critères d'acceptation | **36/36 scénarios** Gherkin (US-01 à US-07) | 100 % | ✅ | Une attente fixe d'une seconde (doublon de message) reste un point de fragilité |
| 2. Dette technique | SonarQube Cloud, dans la CI : maintenabilité **A** (ratio 0,1 %, 238 min pour 5 533 lignes), fiabilité **A** (0 bug), duplication **0,6 %** ; *quality gate* verte | A, < 3 % | ✅ | 46 *code smells* mineurs à résorber au fil des sprints (règle des 20 % de capacité si la tendance monte) |
| 3a. Vulnérabilités | **0** critique ou haute corrigeable (dépendances, images, IaC) ; **0** secret ; **0** alerte ZAP High ; 3 CVE Keycloak sans correctif, classées non exploitables (VEX) | 0 critique/haute | ✅ | Mettre à jour Keycloak dès la publication du correctif |
| 3b. Audit de sécurité | **0 écart sur 28** contrôles ; **0** critique ni élevé ouvert ; **1 moyen** ouvert (A-14 : télémétrie en clair, relevé par SonarQube Cloud) | 0 critique ni élevé | ✅ | Chiffrer la télémétrie (R-14, sprint 1) ; test d'intrusion externe ([09](09-test-intrusion-cahier-des-charges.md)) |
| 3c. MTTR des vulnérabilités | **Non mesuré** : aucune vulnérabilité corrigeable n'est apparue depuis la mise en place du scan | ≤ 7 j (critique, haute) | — | Calculable à partir des alertes de l'onglet *Security* dès la première CVE |
| 4a. p95 lecture | **3,7 ms** à 130 req/s | < 300 ms | ✅ | Requête CPU de l'HPA sous-dimensionnée |
| 4b. p95 écriture | **8,8 à 11,7 ms** à 40 itérations/s | < 500 ms | ✅ | Charge de référence (100 utilisateurs) à mesurer en recette |
| 4c. Taux d'erreur sous charge | **0 %** (lecture et mixte) | < 1 % | ✅ | — |
| 4d. Disponibilité | **Non mesurable** sur un POC sans trafic réel. Indicateur de substitution : 0 erreur sur 36 requêtes pendant la perte d'un Keycloak puis d'un nœud RabbitMQ | ≥ 99,5 % par mois | — | Sonde externe et SLO calculé dans Prometheus en recette |

### Historique des mesures

| Indicateur | Mesure | Seuil | Statut | Axe d'amélioration identifié |
|---|---|---|---|---|
| 1. Couverture code nouveau (service Catalog, US-01 à US-04, 19/12/2026) | **96,9 % des lignes, 93,7 % des branches** ⚠️ *surestimé, voir « mesure corrigée »* (104 tests : 63 unitaires, 17 d'intégration, 24 d'acceptation) | ≥ 80 % | ✅ | Branches non couvertes : délai dépassé du détecteur de coordonnées (ReDoS), erreur de concurrence → ajouter un test de texte pathologique. Première mesure brute à **69,6 %** : le code généré (OpenAPI, Regex) faussait l'indicateur → exclu par `tests/coverage.runsettings` |
| 1. Couverture code nouveau (Catalog + Notifications + socle commun, US-01 à US-07, 19/12/2026) | **98,2 % des lignes, 94,3 % des branches** ⚠️ *surestimé, voir « mesure corrigée »* (138 tests : 68 unitaires, 37 d'intégration, 33 d'acceptation de bout en bout) | ≥ 80 % | ✅ | Le socle commun (`Collector.ServiceDefaults`) n'était pas dans le périmètre mesuré au départ : un indicateur de couverture doit suivre l'ajout de nouveaux projets. Les tests de messagerie ont révélé deux défauts avant toute mise en production (tentatives de publication non comptées quand le broker est injoignable, fermeture AMQP bloquant l'arrêt du service pendant 30 s). L'essai manuel de bout en bout avec Keycloak en a révélé un troisième : un corps JSON mal encodé renvoyait 500 au lieu de 400 en environnement Development (corrigé et couvert par un test) |
| 1. Critères d'acceptation au vert | **33/33 scénarios Gherkin** (US-01 à US-07) | 100 % | ✅ | Un scénario ajouté en cours de développement (hausse de prix au-delà du plafond) : faille de contournement du contrôle détectée en écrivant les tests. Les scénarios asynchrones (US-06, US-07) attendent l'état final plutôt qu'une durée fixe, pour rester stables en CI. Seule exception : la seconde livraison d'un doublon ne laisse aucune trace observable, d'où une attente fixe d'une seconde, point de fragilité potentiel à surveiller |
| 1. Couverture, **mesure corrigée** (19/12/2026, 154 tests) | **94,6 % des lignes, 85,1 % des branches** ; SonarQube concorde (94,5 % / 84,5 %) | ≥ 80 % | ✅ | **Les deux mesures précédentes étaient biaisées.** Les paramètres Coverlet excluaient `CompilerGeneratedAttribute`, que le compilateur appose aux machines à états des méthodes `async` et au `Program` des instructions de niveau supérieur. Une partie du code asynchrone, le plus délicat, échappait donc à la mesure. Le biais a été découvert parce que SonarQube donnait 63 % là où Coverlet donnait 98 %. Enseignement : un indicateur doit être recoupé par un second outil, et ses exclusions relues aussi soigneusement que du code |
| 2. Note de maintenabilité / ratio de dette (SonarQube 26.12, 2 944 lignes, 19/12/2026) | Première analyse : **A**, 40 min de dette (0,0 %), fiabilité **C** (4 bugs), sécurité **C** (12 vulnérabilités). Après correction : **A, 0 min de dette, fiabilité A, 0 point sensible** | A / ≤ 5 % | ✅ | Les 4 « bugs » étaient 3 accusés de réception AMQP sans politique d'annulation explicite (choix désormais documenté dans le code) et 1 faux positif EF Core (supprimé avec justification). Aucun constat dans la logique métier : les analyseurs Roslyn bloquants depuis le premier commit ont joué leur rôle. Les constats C venaient tous des manifests Kubernetes (stockage éphémère non limité), d'où l'intérêt d'analyser aussi l'infrastructure |
| 2. Duplication | **0,0 %** | < 3 % | ✅ | — |
| 3. Secrets (Gitleaks, historique complet : 10 commits) | **0** | 0 | ✅ | Les mots de passe de développement (`dev-only-*`) ne sont pas signalés : leur entropie est faible et ils sont réservés au poste. Contrôle de l'outil : un jeton GitHub factice placé hors dépôt est bien détecté |
| 3. Vulnérabilités critiques/hautes, dépendances .NET (audit NuGet, Trivy) | **0** | 0 | ✅ | — |
| 3. Vulnérabilités des images | catalog-api et notifications-api : **0 critique, 0 haute**, 12 CVE moyennes (Ubuntu 24.04 : glibc, libstdc++, OpenSSL), **aucune corrigeable**. Keycloak : 0 critique et 3 hautes (OpenJDK, SQLite, UBI 9), **aucune corrigeable** ; résultat confirmé par Grype | 0 critique/haute corrigeable | ✅ | Les images *chiseled* ne contiennent que 25 paquets système. Un second scanner (Docker Scout) annonçait 1 critique et 15 hautes pour Keycloak : chaque base de vulnérabilités a son propre périmètre, d'où le choix d'un outil de référence pour la porte (Trivy) et d'un recoupement ponctuel (Grype). Reconstruction nocturne sur base à jour pour intégrer les correctifs dès leur publication |
| 3. Configuration (Trivy config : manifests, Dockerfiles) | Première analyse : **1 haute**, 9 moyennes, 19 basses. Après correction : **0** (4 exceptions basses ou moyennes, 5 depuis l'audit qui a ajouté ses pods de sonde, justifiées dans `.trivyignore.yaml`) | 0 critique/haute | ✅ | Le constat haut (Keycloak sans système de fichiers en lecture seule) a été corrigé par une image pré-compilée. En la déployant, un défaut de l'isolation réseau est apparu : le port de cluster de Keycloak était bloqué, ce qui aurait empêché toute mise à jour progressive ou tout passage à 2 réplicas (voir [07 § 7.5](07-deploiement-montee-en-charge.md)) |
| 3. DAST (OWASP ZAP 2.17, scan d'API authentifié, 120 règles) | Premier scan : **1 erreur 500** déclenchable sans authentification (caractère NUL dans un paramètre), 2 en-têtes de sécurité manquants. Après correction : **0 alerte**, hors informations | 0 High | ✅ | L'erreur 500 était un défaut de validation des entrées : PostgreSQL refuse NUL, l'exception remontait. Le test de non-régression écrit à cette occasion a révélé le même défaut sur la création d'article, que ZAP n'avait pas trouvé. Tous les champs texte refusent désormais les caractères de contrôle. Les en-têtes de sécurité sont posés par les services eux-mêmes, en plus de l'Ingress |
| 3. Audit de sécurité sur le cluster ([08](08-audit-securite-remediation.md), 19/12/2026) | **7 écarts sur 21 contrôles** ; 13 constats : 2 critiques, 2 élevés, 8 moyens, 1 faible ; contournement de RG-07 : **11 tentatives sur 12** passent | Aucun critique ni élevé ouvert avant la mise en production | ❌ | Les outils automatiques n'ont pas vu les deux critiques : des mots de passe de démo à faible entropie (angle mort de Gitleaks) et une faille de conception métier (RG-07). Plan priorisé en 3 horizons ; l'horizon 1 représente 5,5 j au sprint 1 |
| 3. Audit, **après l'horizon 1** du plan (19/12/2026) | **4 écarts sur 22 contrôles** (horizon 2) ; **0 critique ou élevé** ouvert ; RG-07 : **12/12** contournements détectés, 0 faux positif sur 13 textes ordinaires ; restauration : **RPO 11 s, RTO 47 s** | Aucun critique ni élevé ouvert ; RPO < 5 min, RTO < 1 h | ✅ | Écarts restants : segmentation par pod et flux sortants (R-05), URL de retour du client web (R-11) |
| 3. Audit, **après l'horizon 2** du plan (20/12/2026) | **0 écart sur 26 contrôles** ; flux internes **chiffrés et vérifiés** (PostgreSQL `VerifyFull`, AMQPS, Keycloak HTTPS) ; images étrangères **refusées** à l'admission ; force brute rejouée : **2 alertes** ; perte d'un Keycloak puis d'un nœud RabbitMQ sous trafic : **0 erreur sur 36 requêtes** ; restauration : **RPO 0 s, RTO 90 s** | 0 écart ; alerte sur attaque ; 0 erreur en bascule | ✅ | Reste ouvert : console d'administration Keycloak joignable depuis une API compromise (filtrage de couche 7), vérification de signature à l'admission, campagne k6 en écriture. Détail : [08 § 8.6](08-audit-securite-remediation.md#86-mise-en-œuvre-de-lhorizon-2-20122026) |
| 3. Audit, **après l'horizon 3** du plan (20/12/2026) | **0 écart sur 28 contrôles** ; Secrets en clair dans etcd : **74/74 → 0/73** ; identifiants des API montés en fichiers ; rotation d'un mot de passe PostgreSQL et RabbitMQ **sans redémarrage** (connexions fermées de force, 0 redémarrage) ; **aucun constat ouvert** sur les 13 | 0 écart ; aucun critique ni élevé ouvert | ✅ | Test d'intrusion externe préparé ([09](09-test-intrusion-cahier-des-charges.md)), sondes nocturnes prêtes pour la recette, revue trimestrielle automatisée. Détail : [08 § 8.7](08-audit-securite-remediation.md#87-mise-en-œuvre-de-lhorizon-3-20122026) |
| 1. Couverture après l'horizon 1 (19/12/2026, 181 tests) | **94,8 % des lignes, 86,3 % des branches** ; détecteur RG-07 : 100 % des branches | ≥ 80 % | ✅ | — |
| 1. Couverture après l'horizon 2 (20/12/2026, 190 tests) | **94,6 % des lignes, 85,6 % des branches** | ≥ 80 % | ✅ | Légère baisse : les branches de configuration TLS (AMQPS, AC interne absente) ne sont exercées que sur le cluster, par `smoke-test.sh` |
| 1. Couverture après l'horizon 3 (20/12/2026, 200 tests) | **92,4 % des lignes, 85,3 % des branches** ; `SecretFiles` : 100 % | ≥ 80 % | ✅ | **Mesure refaite à l'identique sur le commit de l'horizon 2 : 92,3 % et 84,1 %**, soit une légère hausse. Les valeurs publiées pour les horizons 1 et 2 (94,8 % et 94,6 %) ne sont **pas reproduites** par la commande du README : seules les mesures faites avec la même commande, le même jour, sont comparées. Classes les moins couvertes : `AuthExtensions` (69 %, branches propres au cluster) et `PriceChangedConsumer` (78 %, chemins d'erreur AMQP) |
| 1. Couverture mesurée par **SonarQube Cloud** dans la CI (20/12/2026) | Première analyse : **78,4 %** (lignes 77,9 %, branches 80,1 %). Sans `deploy.ps1`, exclu ensuite : **93,7 % des lignes, 80,1 % des branches** | ≥ 80 % | ✅ | `deploy.ps1` (204 lignes de PowerShell) était compté comme du code à couvrir. Les branches sont comptées autrement que par ReportGenerator (80,1 % contre 85,3 %) : on compare un indicateur à lui-même, jamais deux outils entre eux |
| 2. SonarQube Cloud, première analyse dans la CI (20/12/2026) | Maintenabilité **A** (ratio 0,1 %), fiabilité **A**, duplication **0,6 %**, *quality gate* verte ; sécurité **C** : 8 constats, dont 7 sur l'outillage de test et **1 réel** | A ; 0 critique/haute | ✅ | Le constat réel, la télémétrie OTLP en clair, avait échappé à l'audit et à Trivy : il devient A-14 ([08](08-audit-securite-remediation.md#constat-ajouté-après-laudit)). Un second outil d'analyse a trouvé ce que les autres n'avaient pas vu |
| 4. p95 lecture (navigation catalogue, Minikube, 130 req/s pendant 5 min, 19/12/2026) | **3,7 ms** (p99 : 5,1 ms ; 39 063 requêtes) ; l'HPA est passé de 2 à 5 réplicas | < 300 ms | ✅ | La requête CPU (100 m) est sous-dimensionnée : l'HPA atteint son maximum dès 65 req/s par pod, alors que la latence ne se dégrade pas. Calibrer la requête sur la consommation mesurée et ajouter une métrique de débit. Détail : [docs/07 § 7.4](07-deploiement-montee-en-charge.md#74-montée-en-charge-hpa) |
| 4. p95 écriture (scénario mixte 80/20, vendeurs authentifiés par PKCE, Minikube, 40 itérations/s pendant 5 min, 20/12/2026) | **11,7 ms** puis **8,8 ms** (création d'article : 8,4 ms ; changement de prix : 9,1 ms ; 2 015 puis 2 097 écritures) ; lecture p95 6,6 puis 6,0 ms ; 1 événement publié par changement de prix | < 500 ms | ✅ | À 100 itérations/s, c'est le **nœud du bac à sable** qui a cédé (`NotReady`, 25 % d'erreurs), pas l'application : la mesure à pleine charge (charge de référence) demande la recette. Détail : [docs/07 § 7.4](07-deploiement-montee-en-charge.md#scénario-mixte--écritures-authentifiées-20122026) |
| 4. Taux d'erreur sous charge | **0 %** en lecture (0 sur 39 063, puis 0 sur 39 121) et en mixte (0 sur 11 949, puis 0 sur 11 943) | < 1 % | ✅ | Aucune erreur pendant l'ajout ni le retrait de pods par l'HPA |

## 1.6 Indicateurs complémentaires de pilotage (non retenus comme indicateurs qualité)

Les métriques **DORA** (fréquence de déploiement, délai de mise en production, taux d'échec des changements, temps de restauration) mesurent la performance **du processus de livraison** plutôt que la qualité du produit. Elles sont suivies à titre de pilotage via GitHub Actions, sans seuil bloquant.
