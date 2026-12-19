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
| Capacité d'interaction (accessibilité, i18n) | Internationalisation et accessibilité exigées | Moyenne (front hors POC) |
| Compatibilité (interopérabilité) | Intégration outil anti-fraude, sites partenaires publicitaires | Moyenne |
| Sûreté | Non applicable (pas de risque physique) | — |

## 1.2 Les quatre indicateurs retenus

Chaque indicateur est **mesuré automatiquement dans la chaîne CI/CD**, possède un **seuil bloquant** (quality gate)
et une **tendance suivie à chaque sprint**. Un indicateur sans mesure automatique n'est pas retenu :
il ne serait pas suivi dans la durée.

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
| **Sources** | SAST (SonarQube Cloud), SCA (audit NuGet, Dependabot), scan d'image et d'IaC (Trivy), secrets (Gitleaks), DAST (OWASP ZAP baseline) |
| **Seuils** | **0 vulnérabilité critique ou haute** dans un artefact déployé (bloquant) ; 0 secret détecté (bloquant) ; MTTR **≤ 7 jours** pour une critique ou haute, ≤ 30 jours pour une moyenne ; *security hotspots* 100 % revus |
| **Fréquence** | Chaque PR (SAST, SCA, secrets), chaque build d'image (Trivy), chaque déploiement en staging (ZAP), scan quotidien planifié (nouvelles CVE sur du code inchangé) |

**Effet sur la dette technique** : la **dette de sécurité** (dépendances obsolètes, CVE non corrigées) est la plus coûteuse : elle grossit sans qu'on touche au code, car de nouvelles CVE sont publiées chaque jour. Le scan quotidien et le MTTR obligent à maintenir les dépendances à jour en continu (petites montées de version fréquentes, via Dependabot) plutôt qu'une grosse migration risquée tous les ans.

### Indicateur 4 — Performance et disponibilité sous charge (efficacité de performance, fiabilité, flexibilité/scalabilité)

| | |
|---|---|
| **Définition** | (a) Latence **p95** des endpoints critiques sous une charge de référence ; (b) taux d'erreur HTTP 5xx ; (c) disponibilité du service (SLO) |
| **Charge de référence** | 100 utilisateurs virtuels simultanés, montée progressive sur 2 min, plateau de 5 min : 80 % de lectures (consultation du catalogue), 20 % d'écritures (création d'article, changement de prix) |
| **Outils** | k6 (scénarios versionnés, seuils *pass/fail*), Prometheus + Grafana (métriques OpenTelemetry), Kubernetes HPA |
| **Seuils** | p95 lecture catalogue **< 300 ms** ; p95 écriture **< 500 ms** ; taux d'erreur **< 1 %** ; disponibilité **≥ 99,5 %** par mois (soit environ 3 h 39 d'indisponibilité tolérée) ; l'HPA ajoute des replicas avant la saturation (CPU > 70 %) |
| **Fréquence** | Test de *smoke* de performance à chaque déploiement en staging ; test de charge complet avant chaque release et en démonstration ; disponibilité mesurée en continu |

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

| Indicateur | Mesure | Seuil | Statut | Axe d'amélioration identifié |
|---|---|---|---|---|
| 1. Couverture code nouveau (service Catalog, US-01 à US-04, 19/12/2026) | **96,9 % des lignes, 93,7 % des branches** (104 tests : 63 unitaires, 17 d'intégration, 24 d'acceptation) | ≥ 80 % | ✅ | Branches non couvertes : délai dépassé du détecteur de coordonnées (ReDoS), erreur de concurrence → ajouter un test de texte pathologique. Première mesure brute à **69,6 %** : le code généré (OpenAPI, Regex) faussait l'indicateur → exclu par `tests/coverage.runsettings` |
| 1. Couverture code nouveau (Catalog + Notifications + socle commun, US-01 à US-07, 19/12/2026) | **98,2 % des lignes, 94,3 % des branches** (138 tests : 68 unitaires, 37 d'intégration, 33 d'acceptation de bout en bout) | ≥ 80 % | ✅ | Le socle commun (`Collector.ServiceDefaults`) n'était pas dans le périmètre mesuré au départ : un indicateur de couverture doit suivre l'ajout de nouveaux projets. Les tests de messagerie ont révélé deux défauts avant toute mise en production (tentatives de publication non comptées quand le broker est injoignable, fermeture AMQP bloquant l'arrêt du service pendant 30 s). L'essai manuel de bout en bout avec Keycloak en a révélé un troisième : un corps JSON mal encodé renvoyait 500 au lieu de 400 en environnement Development (corrigé et couvert par un test) |
| 1. Critères d'acceptation au vert | **33/33 scénarios Gherkin** (US-01 à US-07) | 100 % | ✅ | Un scénario ajouté en cours de développement (hausse de prix au-delà du plafond) : faille de contournement du contrôle détectée en écrivant les tests. Les scénarios asynchrones (US-06, US-07) attendent l'état final plutôt qu'une durée fixe, pour rester stables en CI. Seule exception : la seconde livraison d'un doublon ne laisse aucune trace observable, d'où une attente fixe d'une seconde, point de fragilité potentiel à surveiller |
| 2. Note de maintenabilité / ratio de dette | _à mesurer_ | A / ≤ 5 % | | |
| 2. Duplication | _à mesurer_ | < 3 % | | |
| 3. Vulnérabilités critiques/hautes | _à mesurer_ | 0 | | |
| 4. p95 lecture (navigation catalogue, Minikube, 130 req/s pendant 5 min, 19/12/2026) | **3,7 ms** (p99 : 5,1 ms ; 39 063 requêtes) ; l'HPA est passé de 2 à 5 réplicas | < 300 ms | ✅ | La requête CPU (100 m) est sous-dimensionnée : l'HPA atteint son maximum dès 65 req/s par pod, alors que la latence ne se dégrade pas. Calibrer la requête sur la consommation mesurée et ajouter une métrique de débit. Détail : [docs/07 § 7.4](07-deploiement-montee-en-charge.md#74-montée-en-charge-hpa) |
| 4. p95 écriture | _à mesurer_ | < 500 ms | | Le scénario mixte (20 % d'écritures authentifiées) demande de générer des jetons Keycloak pendant le test ; il est prévu avec la campagne de charge complète. Une écriture isolée (première requête après démarrage) a été tracée à 1,1 s, dont l'essentiel en ouvertures de connexions |
| 4. Taux d'erreur sous charge | **0 %** (0 sur 39 063, puis 0 sur 39 121) | < 1 % | ✅ | Aucune erreur pendant l'ajout ni le retrait de pods par l'HPA |

## 1.6 Indicateurs complémentaires de pilotage (non retenus comme indicateurs qualité)

Les métriques **DORA** (fréquence de déploiement, délai de mise en production, taux d'échec des changements, temps de restauration) mesurent la performance **du processus de livraison** plutôt que la qualité du produit. Elles sont suivies à titre de pilotage via GitHub Actions, sans seuil bloquant.
