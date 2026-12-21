# 2. Cycle de vie DevSecOps, chaîne CI/CD et processus de test

> Phase 1 — Structuration du processus de développement

## 2.1 Cadre méthodologique

| Élément | Choix | Justification |
|---|---|---|
| Méthode | **Scrum**, sprints de 2 semaines | Équipe réduite (lead dev + 2 devs + recrutements), besoin de réagir à l'évolution du marché |
| Product Owner | Un des deux dirigeants (ex-chef de projet IT en ESN) | Il connaît le métier (salons, collectionneurs) et la gestion de projet |
| Branches | **Branches de promotion** : `dev` (développement) → PR vers `main` → `test` (promotion automatique) → PR `test` → `prod`. Détail ci-dessous | `main` reste la seule entrée du code ; `prod` n'est atteignable que par une PR contrôlée, depuis `test` |
| Commits | Conventional Commits (`feat:`, `fix:`, `chore:`…) | Changelog et numéro de version (SemVer) générés automatiquement |
| Revue | 1 approbation obligatoire ; 2 si le code touche à l'authentification, au paiement ou aux données personnelles (fichier `CODEOWNERS`, créé à l'arrivée des développeurs : le POC a été écrit par le lead dev seul, voir § 2.6) | Revue par les pairs = contrôle qualité **et** sécurité |
| Definition of Ready | US rédigée, critères d'acceptation en Gherkin, risques de sécurité identifiés (*abuse cases*), estimée | Les tests d'acceptation sont écrits avant le code |
| Definition of Done | Code revu ; tests (unitaires + acceptation) au vert ; quality gate SonarQube verte ; 0 vulnérabilité critique/haute ; déployé en staging ; documentation (README, docs/) à jour | Lie chaque livraison aux 4 indicateurs de [01-indicateurs-qualite.md](01-indicateurs-qualite.md) |

### Environnements

| Environnement | Plateforme | Usage | Déploiement |
|---|---|---|---|
| Local | Poste Windows 11 + Docker Desktop (docker compose) | Développement, tests d'intégration (Testcontainers) | Manuel |
| CI éphémère | Runner GitHub Actions + **Docker Compose** (images de production, Keycloak, PostgreSQL, RabbitMQ) | Tests d'intégration et d'acceptation (Testcontainers), DAST | Automatique à chaque PR et à chaque push sur `main`, détruit à la fin du job |
| Staging (bac à sable) | **Minikube** (Kubernetes, 1 nœud) | Déploiement complet, tests de bout en bout, sondes de sécurité, tests de charge, démonstration | POC : `deploy.ps1` lancé par le lead dev ; cible : automatique à chaque merge (§ 2.6) |
| Recette (cible) | Kubernetes dimensionné comme la production | Charge de référence, sondes nocturnes, test d'intrusion ([09](09-test-intrusion-cahier-des-charges.md)) | Automatique (runner auto-hébergé) |
| Production (cible) | Kubernetes managé — Azure AKS, région France Central | Exploitation | Approbation manuelle (*environment protection rule*) |

### Modèle de branches

```mermaid
flowchart LR
    dev["dev<br/>développement"] -- "PR + CI complète" --> main["main<br/>version de référence"]
    main -- "promotion automatique<br/>si toute la CI est verte" --> test["test<br/>essais ponctuels permis"]
    essai(["Essai d'un développeur<br/>push direct"]) -.-> test
    test -- "PR + CI complète<br/>+ contrôle de promotion" --> prod["prod<br/>seul accès : PR depuis test"]
```

| Branche | Qui y écrit | Protection |
|---|---|---|
| `dev` | Les développeurs | Aucune |
| `main` | **Uniquement par PR** (depuis `dev`, ou Dependabot), CI verte obligatoire | *Ruleset* : PR et vérifications obligatoires, ni `force push` ni suppression |
| `test` | La CI (promotion de `main`), et les développeurs pour un essai ponctuel | Aucune : c'est son rôle |
| `prod` | **Uniquement par PR depuis `test`**, CI verte et contrôle de promotion obligatoires | *Ruleset* : comme `main`, sans aucune exception, administrateur compris |

**Le contrôle de promotion** (job `promotion-guard`) bloque toute PR vers `prod` qui ne vient pas de `test`, ou dont le
contenu n'est identique à **aucune version de `main`**. Un essai fait directement sur `test` ne peut donc pas partir
en production : il faut l'annuler sur `test`, ou le faire passer par `main`, avant de promouvoir. Seul du code passé
par la PR vers `main` et par sa CI peut atteindre `prod`.

**La promotion `main` → `test`** (job `promote-test`) se fait à la fin de la CI de `main`, si tous les jobs sont
verts : avance rapide si `test` ne porte pas d'essai, fusion sinon. Si un essai entre en conflit avec `main`, le job
échoue et demande de l'annuler. GitHub ne relance pas la CI sur un push fait par la CI elle-même : elle tourne sur la
PR `test` → `prod`, qui est le point de contrôle.

Aujourd'hui, `test` et `prod` ne déclenchent pas de déploiement : il n'existe pas encore d'environnement de recette ni
de production joignable depuis GitHub (§ 2.6). Elles contrôlent ce qui **peut** être livré ; le déploiement s'y
branchera avec ces environnements.

Le choix d'Azure pour la production cible s'appuie sur l'écosystème Microsoft déjà en place (Office 365, Exchange, Entra ID) et sur l'hébergement des données en France (RGPD).

## 2.2 Cycle de vie DevSecOps

La sécurité est intégrée **à chaque étape** (*shift-left*), au lieu d'un audit unique en fin de projet.

```mermaid
flowchart LR
    P["1. PLAN<br/>Threat modeling<br/>Abuse cases"] --> C["2. CODE<br/>Pre-commit<br/>Revue de code"]
    C --> B["3. BUILD<br/>SAST, SCA<br/>Secrets"]
    B --> T["4. TEST<br/>Tests auto<br/>DAST"]
    T --> R["5. RELEASE<br/>Scan image<br/>SBOM"]
    R --> D["6. DEPLOY<br/>IaC scannée<br/>Secrets K8s"]
    D --> O["7. OPERATE<br/>TLS, RBAC<br/>NetworkPolicy"]
    O --> M["8. MONITOR<br/>Logs, métriques<br/>Alertes"]
    M -->|"retours, incidents,<br/>nouvelles CVE"| P
```

| Étape | Activités | Mesures de sécurité | Outils | Indicateur alimenté |
|---|---|---|---|---|
| **1. Plan** | Affinage du backlog, rédaction des US et critères d'acceptation | **Modélisation des menaces STRIDE** des nouvelles fonctionnalités ; *abuse cases* rédigés comme critères d'acceptation (ex. : « un message de chat contenant un email est refusé ») ; classification des données (PII, paiement) | Miro/draw.io, OWASP Threat Dragon, GitHub Issues | 3 |
| **2. Code** | Développement, tests unitaires, revue | Hooks **pre-commit** (Gitleaks : secrets ; `dotnet format`) ; analyseurs Roslyn en *warnings as errors* ; revue obligatoire avec checklist OWASP ASVS ; secrets uniquement via `dotnet user-secrets` en local, jamais dans Git ; commits signés | Visual Studio / VS Code, Gitleaks, Roslyn analyzers, GitHub branch protection | 2, 3 |
| **3. Build** | Compilation, analyse statique | **SAST** (SonarQube Cloud, règles sécurité + *security hotspots*) ; **SCA** : audit NuGet bloquant (`NuGetAuditMode=all`), Dependabot ; détection de secrets sur tout l'historique | GitHub Actions, SonarQube Cloud, NuGet Audit, Dependabot, Gitleaks | 2, 3 |
| **4. Test** | Tests unitaires, d'intégration, d'acceptation, E2E | Tests des règles d'autorisation (accès refusé sans rôle `seller`) ; **DAST** OWASP ZAP (scan d'API authentifié) sur l'environnement éphémère ; tests de non-exposition de données personnelles | xUnit, Testcontainers, Reqnroll, OWASP ZAP | 1, 3 |
| **5. Release** | Construction et publication des images | Image de base minimale (*chiseled* Ubuntu .NET, utilisateur non-root) ; **scan d'image** Trivy (bloquant si CVE critique/haute) ; **SBOM** CycloneDX ; image identifiée par son *digest* et le SHA du commit, jamais par `latest` ; **signature cosign sans clé** et attestation du SBOM | Docker, Trivy, cosign, GitHub Container Registry | 3 |
| **6. Deploy** | Déploiement Kubernetes | **Scan IaC** des manifests (Trivy config : pas de conteneur privilégié, `readOnlyRootFilesystem`, *limits* définies) ; Secrets générés au déploiement, chiffrés dans etcd et montés en fichiers (cible : Azure Key Vault + External Secrets) ; **politique d'admission** des images ; déploiement en *rolling update* avec *readiness probes* (pas de coupure) | Helm (socle), manifests appliqués par `deploy.ps1`, Trivy | 3, 4 |
| **7. Operate** | Exploitation | **TLS** sur l'Ingress (cert-manager) ; authentification et autorisation centralisées (**Keycloak**, OIDC, JWT, rôles `buyer`/`seller`/`admin`) ; **NetworkPolicies** (seul l'Ingress atteint l'API, seule l'API atteint PostgreSQL) ; limitation de débit sur l'Ingress ; HPA | Traefik, cert-manager, Keycloak, Kubernetes | 3, 4 |
| **8. Monitor** | Observabilité | Logs structurés **sans données personnelles** (pas d'email, pas de jeton) ; métriques et traces OpenTelemetry ; alertes (taux de 5xx, échecs d'authentification répétés, comptes verrouillés, outbox) ; scan quotidien des CVE ; sondes de sécurité rejouées ; revue de sécurité trimestrielle | OpenTelemetry, Prometheus, Grafana, Jaeger, Alertmanager | 4, 3 |

## 2.3 Chaîne de livraison et de déploiement continus

### Schéma détaillé

Le schéma décrit la chaîne **telle qu'elle est implémentée** dans le dépôt. Les éléments en pointillés sont la
cible : ils attendent un environnement qui n'existe pas encore (recette, production). L'écart et sa raison sont
détaillés au § 2.6.

```mermaid
flowchart TB
    dev(["Développeur"]) --> pre

    subgraph LOCAL["Poste développeur"]
        pre["1. Hooks pre-commit<br/>Gitleaks + dotnet format"]
    end

    pre --> PR(["Pull request dev → main<br/>puis push sur main (fusion)"])

    subgraph CI["CI : ci.yml, à chaque PR et à chaque push sur main"]
        direction TB
        s2["2. Secrets<br/>Gitleaks, historique complet"]
        s38["3 à 8. Build, tests et qualité<br/>audit NuGet, Roslyn (warnings = erreurs),<br/>tests unitaires, d'intégration (Testcontainers)<br/>et d'acceptation (Reqnroll), couverture ≥ 80 %,<br/>SonarQube Cloud"]
        cq["8b. SAST CodeQL<br/>C#, JavaScript, workflows"]
        iac["10a. IaC<br/>Trivy config"]
        img["9 à 11. Images ×4<br/>build, scan Trivy (+ VEX), SBOM CycloneDX"]
        dast["12-13. Environnement éphémère Docker Compose<br/>+ DAST OWASP ZAP (API authentifiée)"]
        s2 --> img
        s38 --> img
        s38 --> dast
    end

    PR --> s2 & s38 & cq & iac
    CI -- "un job en échec" --> fail(["PR bloquée / main rouge<br/>retour au développeur"])

    subgraph MAIN["Même workflow, sur main uniquement"]
        direction TB
        push["11b. Push GHCR<br/>tag = SHA du commit"]
        sign["11c. Signature cosign sans clé<br/>+ attestation SBOM"]
        push --> sign
    end

    img --> push

    subgraph CD["Déploiement : scripts versionnés, lancés par le lead dev (POC)"]
        direction TB
        d14["14. deploy.ps1 → Minikube<br/>idempotent, attend chaque état prêt"]
        d15["15. Vérifications après déploiement<br/>smoke-test.sh (parcours de bout en bout)<br/>run-probes.sh (28 contrôles de sécurité)"]
        d15b["15b. Charge k6 dans le cluster<br/>avant une release ou un changement d'infra"]
        d14 --> d15 --> d15b
    end

    subgraph PROMO["Promotion par branches"]
        direction TB
        pt["P1. Promotion main → test<br/>job promote-test"]
        ess(["Essai ponctuel<br/>push direct sur test"])
        prt(["PR test → prod"])
        pg{"P2. CI complète<br/>+ contrôle de promotion :<br/>source test, contenu = une version de main"}
        pb["Branche prod"]
        ess -.-> pt
        pt --> prt --> pg
        pg -- "OK" --> pb
    end

    sign --> pt
    pg -- "KO" --> fail
    sign --> d14
    pb --> appr{"Approbation<br/>manuelle"}
    d15b --> appr
    appr -. "Oui" .-> prod["16. Production (cible)<br/>AKS, signature vérifiée à l'admission"]
    d14 --> mon["Monitoring<br/>Prometheus, Grafana, Jaeger, Alertmanager"]
    mon -. "incident / régression" .-> dev

    nightly(["nightly.yml, chaque nuit"]) --> n1["Audit NuGet + images reconstruites<br/>sur base à jour, scan Trivy"]
    nightly -.-> n2["Sondes et parcours sur la recette<br/>(inactif tant que la recette n'existe pas)"]
    n1 -. "nouvelle CVE" .-> dev
    trim(["security-review.yml, chaque trimestre"]) --> t1["Issue de revue de sécurité<br/>(liste de contrôle versionnée)"]

    classDef cible stroke-dasharray: 5 5
    class prod,n2 cible
```

### Description des étapes

Colonne **Mise en œuvre** : *CI* = job GitHub Actions automatique ; *Script* = script versionné, lancé à la main
dans le POC ; *Cible* = décrit, non réalisable sans l'environnement correspondant.

| # | Étape | Où | Mise en œuvre | Déclencheur | Bloquant | Sortie / artefact | Indicateur |
|---|---|---|---|---|---|---|---|
| 1 | Hooks pre-commit (Gitleaks, `dotnet format`) | [`.pre-commit-config.yaml`](../.pre-commit-config.yaml) | Poste | Chaque commit | Oui (commit refusé) | — | 2, 3 |
| 2 | Détection de secrets, historique complet | job `secrets` | CI | PR, push `main` | Oui | SARIF (onglet *Security*) | 3 |
| 3 | Restore + audit NuGet (directes et transitives) | job `build-test` | CI | PR, push `main` | Oui (CVE) | Log de restore | 3 |
| 4 | Build Release, analyseurs Roslyn | job `build-test` | CI | PR, push `main` | Oui (warning = erreur) | Binaires | 2 |
| 5 à 7 | Tests unitaires, d'intégration (Testcontainers), d'acceptation (Reqnroll) | job `build-test` | CI | PR, push `main` | Oui | TRX, couverture Cobertura | 1 |
| 8 | Porte de couverture ≥ 80 % ; SonarQube Cloud + quality gate | job `build-test` | CI | PR, push `main` | Oui | Rapport de couverture, tableau de bord | 1, 2, 3 |
| 8b | SAST CodeQL (C#, JavaScript du front, workflows) | job `codeql` | CI | PR, push `main` | Alerte dans *Security* | SARIF | 3 |
| 9 | Build des 4 images (2 API, front, Keycloak) | job `images` | CI | PR, push `main` | Oui | Images OCI | — |
| 10 | Scan Trivy des images (avec VEX pour Keycloak) et des manifests | jobs `images`, `iac` | CI | PR, push `main` | Oui (critique/haute corrigeable) | SARIF, SBOM CycloneDX | 3 |
| 11 | Push GHCR, signature cosign sans clé, attestation SBOM | job `images` | CI | Push `main` | Oui | `ghcr.io/…:<sha>`, signature Rekor | 3 |
| P1 | Promotion `main` → `test` | job `promote-test` | CI | Push `main`, tous les jobs verts | Oui (conflit avec un essai) | Branche `test` à jour | — |
| P2 | Contrôle de promotion : PR depuis `test`, contenu identique à une version de `main` | job `promotion-guard` | CI | PR vers `prod` | Oui | Version de `main` promue | 1, 3 |
| 12-13 | Environnement éphémère (Docker Compose, images de production) + DAST ZAP | job `dast` | CI | PR, push `main` | Oui (alerte High) | Rapports ZAP | 3 |
| 14 | Déploiement sur Minikube | [`deploy.ps1`](../deploy/k8s/deploy.ps1) | Script | Après un merge, à la main | Oui (le script s'arrête si un état n'est pas atteint) | Release déployée | 4 |
| 15 | Parcours de bout en bout et sondes de sécurité | [`smoke-test.sh`](../deploy/audit/smoke-test.sh), [`run-probes.sh`](../deploy/audit/run-probes.sh) | Script ; CI nocturne sur la recette (cible) | Après chaque déploiement | Oui (code de sortie) | Rapport des contrôles | 3, 4 |
| 15b | Charge k6 dans le cluster | [`run-load-test.ps1`](../load-tests/run-load-test.ps1), [`run-write-test.sh`](../load-tests/run-write-test.sh) | Script | Avant une release, après un changement d'infrastructure | Oui (seuils k6) | Résumé k6, Grafana | 4 |
| 16 | Production | — | Cible | Approbation manuelle | — | Release en production | 4 |
| N | Scan nocturne : dépendances, images reconstruites | `nightly.yml` | CI | Chaque nuit | Oui (critique/haute corrigeable) | Rapports | 3 |
| T | Revue de sécurité trimestrielle | `security-review.yml` | CI | 1er jour du trimestre | — | Issue avec liste de contrôle | 3 |

L'étape 16 est décrite comme cible : les consignes n'imposent pas de déploiement réel en production.

## 2.4 Processus de test

### Stratégie : pyramide des tests

```mermaid
flowchart TB
    e2e["E2E / smoke sur Kubernetes<br/>peu nombreux, lents"]
    acc["Tests d'acceptation Gherkin<br/>1 scénario par critère d'acceptation"]
    integ["Tests d'intégration<br/>API + vraie base PostgreSQL + RabbitMQ"]
    unit["Tests unitaires<br/>nombreux, rapides, isolés"]
    e2e --- acc --- integ --- unit
```

Tests transverses, hors pyramide : performance (k6), sécurité (SAST, SCA, DAST), conformité (RGPD, accessibilité).

### Types de tests, outils et parties prenantes

| Type de test | Objectif | Outils | Rédigé par | Validé / exploité par | Exécution | Sortie attendue |
|---|---|---|---|---|---|---|
| **Unitaire** | Règles métier isolées (calcul de commission 5 %, validation d'un article, filtre anti-coordonnées du chat) | xUnit, Coverlet (doublures écrites à la main, sans bibliothèque de mock) | Développeurs | Lead dev (revue) | Chaque PR | 100 % de succès, couverture du code nouveau ≥ 80 % |
| **Intégration** | API + persistance + messagerie réelles (pas de mock de la base) | `WebApplicationFactory`, Testcontainers (PostgreSQL, RabbitMQ) | Développeurs | Lead dev | Chaque PR | 100 % de succès |
| **Acceptation (fonctionnel)** | Vérifier les critères d'acceptation des user stories | Reqnroll (Gherkin, en français) | PO + QA (scénarios), développeurs (implémentation des étapes) | **PO** (validation de l'US) | Chaque PR | 100 % des critères d'acceptation au vert |
| **Non-régression** | Garantir qu'une évolution ne casse pas l'existant | Exécution de **toute** la suite automatisée (unitaires, intégration, acceptation) | Toute l'équipe | Lead dev | Chaque PR et chaque merge | Aucun test précédemment vert ne passe au rouge |
| **E2E / smoke** | Valider le déploiement réel (Ingress, TLS, Keycloak, services, messagerie) | [`smoke-test.sh`](../deploy/audit/smoke-test.sh) : comptes temporaires, connexion OIDC, parcours vendeur → abonnement → baisse de prix → notification ; option `--failover` (perte d'un Keycloak puis d'un nœud RabbitMQ sous trafic) | QA / DevOps | DevOps | Après chaque déploiement sur le cluster | Parcours complet, 0 erreur |
| **Performance / charge** | Mesurer latence p95, erreurs et montée en charge (HPA) | **k6** dans le cluster (seuils *pass/fail*), Prometheus/Grafana | QA / DevOps | Lead dev, direction (SLO) | Avant une release et après un changement d'infrastructure | Seuils de l'indicateur 4 respectés |
| **Sécurité — SAST / SCA / secrets** | Failles dans le code et les dépendances | SonarQube Cloud, CodeQL, audit NuGet, Dependabot, Gitleaks | Automatique | Lead dev / référent sécurité | Chaque PR + nuit | 0 critique/haute, 0 secret |
| **Sécurité — DAST** | Failles sur l'application déployée (en-têtes, injections, erreurs…) | OWASP ZAP, scan d'API guidé par OpenAPI et authentifié | Automatique | Référent sécurité | Chaque PR et chaque push sur `main` | 0 alerte de niveau High |
| **Sécurité — sondes sur le cluster** | Vérifier l'isolation réseau, l'exposition, TLS, l'authentification, les secrets, du point de vue d'un attaquant externe et d'un conteneur compromis | [`run-probes.sh`](../deploy/audit/run-probes.sh) (28 contrôles) | Référent sécurité | Lead dev | Après chaque déploiement ; chaque nuit sur la recette (cible) | 0 écart |
| **Conformité réglementaire (RGPD)** | Pas de données personnelles dans les logs ; blocage de l'échange d'emails/téléphones dans le chat ; droit à l'effacement | Tests d'acceptation dédiés + revue | QA + DPO (externe) | DPO | Chaque PR (tests auto) + revue à chaque release | Scénarios de conformité au vert |
| **Accessibilité (RGAA / WCAG 2.1 AA)** | Front accessible (exigence du contexte) | axe-core, Lighthouse CI | Dev front | QA | Chaque PR front (**POC** : front de démonstration seulement, vérifié à la main : contrastes, focus visible, libellés de formulaire, annonces `aria-live`, mouvements réduits ; outillage prévu avec le front React) | Score Lighthouse a11y ≥ 90, 0 violation axe critique |

### Tests appliqués au POC (état au 20/12/2026)

| Type | Effectif | Exemples de ce qui est vérifié | Exécution | Dernier résultat |
|---|---:|---|---|---|
| Unitaires | **118** | Règles d'un article et d'un changement de prix, détecteur de coordonnées RG-07 (corpus d'abus 12/12, 13 textes ordinaires sans faux positif), validation de l'AC interne, lecture des secrets en fichiers | CI | 118/118 |
| Intégration (Catalog) | **31** | JWT expiré, falsifié, non signé ou d'une autre audience ; historique des prix réservé au propriétaire ; changements de prix concurrents ; historique et outbox dans la même transaction ; panne du broker sans blocage ; refus AMQP hors permissions ; limite par utilisateur (429) ; caractère NUL refusé en 400 ; rotation d'un mot de passe PostgreSQL | CI (Testcontainers) | 31/31 |
| Intégration (Notifications) | **15** | Message livré deux fois → une seule notification ; message invalide vers la file d'échec ; abonnements privés à chaque acheteur ; compte `notifications` sans droit de publication ; nombre d'articles suivis plafonné | CI (Testcontainers) | 15/15 |
| Acceptation (Gherkin) | **36** scénarios | Critères d'acceptation des US-01 à US-07, de la consultation du catalogue à la notification de baisse de prix | CI | 36/36 |
| Intégration (front, 21/12) | **14** | En-têtes de sécurité (politique de contenu stricte, Trusted Types, `nosniff`, `DENY`) ; 404 sans repli sur `/health/*`, `/openapi/*` et tout chemin inconnu ; configuration publique ; démarrage refusé si l'émetteur n'est pas en HTTPS | CI | 14/14 |
| Couverture | — | Lignes et branches, tous projets de `src/` | CI (porte ≥ 80 %) | 92,4 % des lignes, 85,3 % des branches |
| Bout en bout | 1 parcours, + variante en panne | Parcours complet sur le cluster, TLS de bout en bout ; perte d'un Keycloak puis d'un nœud RabbitMQ | Script, après déploiement | 0 erreur ; 0 sur 36 en panne |
| Charge | 2 scénarios | Navigation anonyme (130 req/s) ; mixte 80/20 avec écritures authentifiées (40 itérations/s) | Script, dans le cluster | p95 lecture 3,7 ms ; p95 écriture 8,8 à 11,7 ms ; 0 % d'erreur |
| Sécurité : sondes | 28 contrôles | Isolation réseau, pod compromis, exposition, TLS, force brute, secrets dans etcd | Script | 0 écart |
| Sécurité : outils | 6 outils | Gitleaks, audit NuGet, CodeQL, SonarQube, Trivy (images, IaC), OWASP ZAP | CI | 0 secret, 0 critique ou haute corrigeable, 0 alerte ZAP High |
| Restauration | 1 scénario | Restauration complète de PostgreSQL depuis la sauvegarde, chronométrée | Script, mensuel | RPO 0 s, RTO 90 s |

Effectifs relevés par `dotnet test` ; mesures détaillées et historique en [01 § 1.5](01-indicateurs-qualite.md#15-mesures-effectuées-sur-le-poc).

### Lien outils → indicateurs

| Outil | Ce qu'il mesure | Indicateur | Où lire le résultat |
|---|---|---|---|
| Coverlet + ReportGenerator | Couverture lignes/branches | 1 | Artefact CI, SonarQube Cloud |
| Reqnroll | Critères d'acceptation au vert | 1 | Résultats TRX (artefact CI) |
| SonarQube Cloud | Ratio de dette, note A–E, duplication, complexité, hotspots | 2, 3 | Tableau de bord + commentaire automatique sur la PR |
| Analyseurs Roslyn | Règles de qualité .NET à la compilation | 2 | Log de build (échec si warning) |
| Audit NuGet / Dependabot | CVE des dépendances | 3 | Log de restore, alertes GitHub |
| Trivy | CVE de l'image, mauvaise configuration des manifests | 3 | Onglet *Security* GitHub (SARIF) |
| Gitleaks | Secrets commités | 3 | Onglet *Security* GitHub |
| CodeQL | Failles du code C#, du JavaScript du front et des workflows | 3 | Onglet *Security* GitHub |
| OWASP ZAP | Vulnérabilités applicatives à l'exécution | 3 | Rapports HTML et Markdown (artefact CI, résumé du job) |
| `run-probes.sh` | Écarts de sécurité sur le cluster déployé | 3 | Sortie du script, code de sortie |
| k6 | Latence p95, taux d'erreur, débit | 4 | Sortie du Job k6, Grafana |
| Prometheus / Grafana / Alertmanager | Latence, erreurs, nombre de replicas, alertes | 4, 3 | Tableau de bord Grafana, Alertmanager |

### Gestion des échecs

- **Test rouge en PR** : le merge est impossible (protection de branche) ; le développeur corrige dans la même branche.
- **Test instable (*flaky*)** : mis en quarantaine avec un ticket au sprint en cours, pas désactivé silencieusement.
- **Échec après merge sur `main`** (images, signature, ZAP, parcours de bout en bout) : priorité absolue de l'équipe ; correction immédiate ou *revert* du commit fautif. `main` doit rester déployable.
- **Nouvelle CVE (scan de nuit)** : le workflow nocturne échoue et GitHub notifie l'équipe ; la correction suit le MTTR de l'indicateur 3, en général par la PR que Dependabot ouvre.

## 2.5 Mise en œuvre dans le dépôt (POC)

> Réalisé le 19/12/2026. Chaque outil a d'abord été exécuté sur le poste pour calibrer les seuils, corriger les
> constats et obtenir de vraies mesures (§ 1.5 de [01-indicateurs-qualite.md](01-indicateurs-qualite.md)), puis
> intégré à la chaîne.

### Fichiers

| Fichier | Rôle |
|---|---|
| [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) | Chaîne d'intégration : à chaque PR et à chaque merge sur `main` |
| [`.github/workflows/nightly.yml`](../.github/workflows/nightly.yml) | Scan planifié chaque nuit : dépendances NuGet et images reconstruites sur une base à jour ; sondes et parcours sur la recette (job inactif tant que la variable `RECETTE_ENABLED` n'est pas définie) |
| [`.github/workflows/security-review.yml`](../.github/workflows/security-review.yml), [`security-review-checklist.md`](../.github/security-review-checklist.md) | Revue de sécurité trimestrielle : une issue par trimestre, avec la liste de contrôle |
| [`.github/actionlint.yaml`](../.github/actionlint.yaml) | Configuration d'actionlint (vérification des workflows), label du runner de recette |
| [`.github/dependabot.yml`](../.github/dependabot.yml) | Mises à jour hebdomadaires groupées : NuGet, images de base, actions GitHub ; versions majeures de la plateforme .NET ignorées (politique ci-dessous) |
| [`.pre-commit-config.yaml`](../.pre-commit-config.yaml) | Hooks du poste développeur : Gitleaks, `dotnet format` |
| [`SonarQube.Analysis.xml`](../SonarQube.Analysis.xml) | Paramètres d'analyse partagés par la CI et l'analyse locale |
| [`.trivyignore.yaml`](../.trivyignore.yaml) | Exceptions Trivy, chacune justifiée (jamais pour un constat critique ou haut) |
| [`deploy/ci/run-dast.sh`](../deploy/ci/run-dast.sh), [`compose.dast.yaml`](../deploy/ci/compose.dast.yaml) | Environnement éphémère et scan ZAP, utilisables en CI et sur le poste |

### Jobs et portes de qualité

| Job | Étapes (§ 2.3) | Outil (version épinglée) | Porte bloquante |
|---|---|---|---|
| `secrets` | 2 | Gitleaks 8.30.1, historique complet | Au moins un secret détecté |
| `build-test` | 3 à 8 | Audit NuGet, analyseurs Roslyn, xUnit, Testcontainers, Reqnroll, Coverlet, SonarScanner 12.2 | CVE dans une dépendance ; avertissement de compilation ; test rouge ; couverture < 80 % ; quality gate SonarQube Cloud |
| `codeql` | 8b | CodeQL (C#, JavaScript, workflows GitHub Actions), requêtes *security-and-quality* | Alerte publiée dans l'onglet *Security* |
| `iac` | 10a | Trivy 0.77 `config` (manifests, Dockerfiles) | Constat critique ou haut |
| `images` | 9 à 11 | Docker, Trivy 0.77 `image` (+ VEX OpenVEX pour Keycloak), SBOM CycloneDX ; sur `main` : GHCR, cosign (sans clé, OIDC GitHub) | CVE critique ou haute **avec correctif disponible** ; échec du push ou de la signature |
| `dast` | 12-13 | OWASP ZAP 2.17.1, scan d'API guidé par OpenAPI et authentifié | Alerte de risque élevé (High) |
| `promote-test` | P1 | git, jeton `GITHUB_TOKEN` limité à `contents: write` | Conflit entre `main` et un essai présent sur `test` |
| `promotion-guard` | P2 | git | PR vers `prod` qui ne vient pas de `test`, ou dont le contenu n'est pas une version de `main` |

**Règles de protection** (*rulesets* GitHub, *Settings → Rules → Rulesets*) :

| Règle | `main` | `prod` |
|---|---|---|
| *Restrict deletions*, *Block force pushes* | ✅ | ✅ |
| *Require a pull request before merging* (0 approbation : développeur seul, voir § 2.6) | ✅ | ✅ |
| *Require status checks to pass* : `Secrets (Gitleaks)`, `Build, tests et qualité`, `SAST (CodeQL) (csharp)`, `SAST (CodeQL) (actions)`, `SAST (CodeQL) (javascript-typescript)`, `IaC (Trivy config)`, `Image catalog-api`, `Image notifications-api`, `Image web`, `Image keycloak`, `DAST (OWASP ZAP)` | ✅ | ✅ |
| Vérification supplémentaire : `Contrôle de promotion (test → prod)` | — | ✅ |
| *Bypass list* | vide | vide |

Résultats publiés :
- les workflows `nightly.yml` (jobs `dependencies`, `images`, `recette-probes`) et `security-review.yml` (job `issue`) complètent la chaîne (étapes N et T) ;
- tous les constats de sécurité (Gitleaks, CodeQL, Trivy) arrivent au format SARIF dans l'onglet ***Security*** du dépôt (gratuit pour un dépôt public) ;
- la couverture, les SBOM et les rapports ZAP sont des artefacts du job, avec une synthèse dans le résumé du job.

### Choix de mise en œuvre

| Choix | Raison |
|---|---|
| **Actions épinglées par SHA de commit**, outils lancés en **conteneurs à version fixe** plutôt que via leurs actions GitHub | Chaîne d'approvisionnement : un tag d'action peut être déplacé vers du code malveillant, un SHA non. Moins d'actions tierces, c'est moins de code tiers exécuté avec les droits du dépôt. Dependabot propose les mises à jour des SHA. |
| Droits minimaux par job (`permissions`) | `contents: read` par défaut ; `security-events: write` seulement pour publier les SARIF ; `packages: write` seulement pour publier les images |
| Porte des images sur les CVE **corrigeables** (`--ignore-unfixed`) | Une CVE sans correctif publié par la distribution ne peut pas être corrigée par l'équipe : bloquer le pipeline n'apporterait rien. Elle reste visible dans l'onglet *Security*, et l'image est reconstruite chaque nuit sur une base à jour : le correctif est intégré dès sa publication. |
| **CodeQL** ajouté à SonarQube | Gratuit sur un dépôt public. Second moteur de SAST aux règles différentes, qui analyse aussi les workflows (injection de script dans `run:`, droits excessifs). |
| **DAST sur un environnement Docker Compose** éphémère plutôt que sur un cluster kind | Les images testées sont celles de production, en configuration Production. Déployer opérateurs et charts dans kind demanderait, d'après le déploiement Minikube, environ 10 min et 6 Go de mémoire à chaque exécution. Le déploiement Kubernetes est validé séparément sur Minikube ([07](07-deploiement-montee-en-charge.md)). |
| Scan ZAP **d'API authentifié** (description OpenAPI + jeton Keycloak réel) plutôt que *baseline* | Un scan *baseline* explore des pages HTML : sur une API JSON, il ne trouve presque aucune route. La description OpenAPI donne toutes les routes et tous les paramètres ; le jeton permet de tester les routes protégées. |

### Politique de mise à jour des dépendances

| Type de mise à jour | Traitement | Raison |
|---|---|---|
| Corrective ou mineure (ex. 10.0.4 → 10.0.5) | PR Dependabot, fusionnée dès que la CI est verte | C'est par elles qu'arrivent les correctifs de sécurité : de petites montées fréquentes plutôt qu'une migration risquée (indicateur 3) |
| Majeure de la plateforme .NET : SDK, runtime, `Microsoft.*`, `System.*`, `Npgsql*` | **Ignorée** par Dependabot | Le projet reste sur **.NET 10 LTS** (support jusqu'en novembre 2028, [05 § 5.4](05-architecture.md#54-choix-techniques)). Une majeure de ces paquets suit une majeure de .NET |
| Majeure d'un autre outil (tests, actions) | PR Dependabot, **décidée en équipe** | Une CI verte ne suffit pas : il faut lire les notes de version et mesurer l'effet sur les indicateurs |
| Vulnérabilité connue, quelle que soit la version | Détectée par l'audit NuGet et Trivy (CI et nuit), corrigée selon le MTTR de l'indicateur 3 | Ignorer les majeures n'aveugle pas la détection |

Les trois premières PR de Dependabot (20/12/2026) ont été traitées selon cette politique :

| PR | Mise à jour | CI | Décision |
|---|---|---|---|
| #1 | Image `dotnet/sdk` 10.0.404 → **11.0.101** | Rouge | **Refusée** : .NET 11 est une version à support court, écartée en 05 § 5.4 ; le build échoue d'ailleurs, car `global.json` impose le SDK 10. Origine de la règle d'exclusion des majeures |
| #2 | `Npgsql.OpenTelemetry` 10.0.4 → **11.0.0** (et `Microsoft.NET.Test.Sdk` 17 → 18) | Verte | **Refusée** : Npgsql 11 accompagne EF Core 11, alors que le fournisseur EF reste en Npgsql 10. Deux versions majeures d'Npgsql mélangées : les tests passent, mais c'est un risque à l'exécution, sans bénéfice |
| #3 | coverlet 6 → **10**, xunit.runner 3 → **4**, `Microsoft.NET.Test.Sdk` 17 → **18** | Verte | **Reportée** après l'évaluation : outils de test uniquement, mais coverlet 10 change le calcul de la couverture des branches (branches inatteignables exclues). La fusion se fera avec une nouvelle mesure de l'indicateur 1, pour ne pas comparer deux méthodes de calcul |

### SonarQube Cloud

**Activé le 20/12/2026.** L'analyse est écrite dans `ci.yml` et ne s'exécute que si le dépôt a les identifiants ;
sans eux, elle est sautée et signalée, et la porte de couverture locale reste appliquée. Procédure suivie :
1. Sur [sonarcloud.io](https://sonarcloud.io), importer l'organisation GitHub et le dépôt (gratuit pour un dépôt public), puis **désactiver l'analyse automatique**, car l'analyse est faite par la CI.
2. Dans *Settings → Secrets and variables → Actions* du dépôt :
   - créer le secret `SONAR_TOKEN` ;
   - créer les variables `SONAR_ORGANIZATION` et `SONAR_PROJECT_KEY`.
3. Rendre les jobs obligatoires dans la protection de la branche `main` (*Require status checks to pass*).

Les premières mesures de l'indicateur 2 avaient été faites avec la même configuration sur un serveur SonarQube
Community local (`sonarqube:26.12.0-community`). La première analyse dans la CI a donné une *quality gate* verte, mais
deux écarts, corrigés dans [`SonarQube.Analysis.xml`](../SonarQube.Analysis.xml) :
- **couverture à 78,4 %** au lieu de plus de 90 % : `deploy.ps1` (204 lignes) était compté comme du code à tester ;
  les scripts de `deploy/` sont désormais exclus de la couverture, comme `load-tests/`. Ils sont vérifiés sur le
  cluster par `smoke-test.sh` et `run-probes.sh` ;
- **sécurité notée C, 8 constats** (protocole en clair, générateur aléatoire), examinés un par un :
  - 7 portent sur l'outillage de test (k6, sondes qui vérifient justement qu'une URL `http://` est refusée, DAST
    éphémère). Ils sont exclus, règle par règle et dossier par dossier, avec leur justification dans le fichier ;
  - **1 est réel** : la télémétrie OTLP part en clair des deux API. Il devient le constat A-14 du plan de
    remédiation ([08](08-audit-securite-remediation.md#constat-ajouté-après-laudit)). Il est accepté dans
    SonarQube Cloud jusqu'à sa correction (R-14), pour rester visible.

Le **front de démonstration** (21/12/2026) suit la même logique : son JavaScript est analysé (SonarQube, CodeQL) mais
exclu de la couverture, faute de tests unitaires JavaScript ; il est vérifié de bout en bout dans un navigateur sur le
cluster ([10](10-demonstration.md)). Son hôte .NET est couvert par `Collector.Web.Tests` (en-têtes de sécurité, 404
sans repli, configuration refusée si l'émetteur n'est pas en HTTPS).

Règle retenue : un constat sur l'outillage de test peut être exclu dans le fichier versionné ; un constat sur le code
ou les manifests livrés ne l'est jamais. On le corrige, ou on l'accepte dans SonarQube avec un renvoi au plan.

## 2.6 Conformité de la chaîne au processus décrit

Bilan au 21/12/2026, étape par étape (numéros du § 2.3) :

| Étapes | État | Commentaire |
|---|---|---|
| 1 à 13, N, T | **Implémentées** et exécutées sur GitHub Actions | Chaque job est bloquant, *quality gate* SonarQube Cloud comprise (active depuis le 20/12/2026) |
| P1, P2 | **Implémentées** (jobs `promote-test`, `promotion-guard`) | Logique testée sur un dépôt jetable : avance rapide, essai refusé à la promotion, essai annulé puis accepté, conflit détecté. Les *rulesets* rendent `main` et `prod` inaccessibles autrement que par PR |
| 14, 15, 15b | **Scripts versionnés, lancés à la main** | Le cluster du POC est un Minikube sur le poste du lead dev : un runner hébergé par GitHub ne peut pas l'atteindre. Les scripts font les mêmes vérifications qu'une étape de CI (arrêt au premier écart, code de sortie) |
| 15 en nocturne | **Prêt, inactif** | Job `recette-probes` de `nightly.yml`, sur un runner auto-hébergé dans la recette ; s'active en définissant `RECETTE_ENABLED`. Aucun kubeconfig n'est stocké dans GitHub |
| 16 | **Cible** | Production AKS, hors périmètre des consignes |

Écarts de méthode, propres à un POC écrit par une seule personne :
- **pas de revue par un pair** : les PR vers `main` et `prod` sont obligatoires, mais sans approbation exigée, car
  un développeur seul ne peut pas approuver ses propres PR. À l'arrivée de l'équipe : 1 approbation, 2 pour le code
  sensible, et un fichier `CODEOWNERS` ;
- **les commits jusqu'au 21/12/2026** sont arrivés directement sur `main`, avant la mise en place des branches de
  promotion ; la même CI tournait à chaque push ;
- **E2E sur kind remplacé** : la phase 1 prévoyait un cluster kind éphémère dans la CI. Le DAST a été placé sur
  Docker Compose (§ 2.5, *Choix de mise en œuvre*), et le parcours de bout en bout sur Kubernetes est fait par
  `smoke-test.sh` sur Minikube.

La cible reste celle du § 2.3. L'automatisation des étapes 14 et 15 ne demande que l'environnement de recette et
son runner : les scripts existent déjà et renvoient un code d'erreur au premier écart.
