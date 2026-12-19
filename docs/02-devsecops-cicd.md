# 2. Cycle de vie DevSecOps, chaîne CI/CD et processus de test

> Phase 1 — Structuration du processus de développement

## 2.1 Cadre méthodologique

| Élément | Choix | Justification |
|---|---|---|
| Méthode | **Scrum**, sprints de 2 semaines | Équipe réduite (lead dev + 2 devs + recrutements), besoin de réagir à l'évolution du marché |
| Product Owner | Un des deux dirigeants (ex-chef de projet IT en ESN) | Il connaît le métier (salons, collectionneurs) et la gestion de projet |
| Branches | **Trunk-based** : `main` toujours déployable, branches `feature/*` courtes (< 2 jours), merge par pull request | Limite les conflits et les intégrations « big bang » ; condition de la livraison continue |
| Commits | Conventional Commits (`feat:`, `fix:`, `chore:`…) | Changelog et numéro de version (SemVer) générés automatiquement |
| Revue | 1 approbation obligatoire ; 2 si le code touche à l'authentification, au paiement ou aux données personnelles (fichier `CODEOWNERS`) | Revue par les pairs = contrôle qualité **et** sécurité |
| Definition of Ready | US rédigée, critères d'acceptation en Gherkin, risques de sécurité identifiés (*abuse cases*), estimée | Les tests d'acceptation sont écrits avant le code |
| Definition of Done | Code revu ; tests (unitaires + acceptation) au vert ; quality gate SonarQube verte ; 0 vulnérabilité critique/haute ; déployé en staging ; documentation (README / ADR) à jour | Lie chaque livraison aux 4 indicateurs de [01-indicateurs-qualite.md](01-indicateurs-qualite.md) |

### Environnements

| Environnement | Plateforme | Usage | Déploiement |
|---|---|---|---|
| Local | Poste Windows 11 + Docker Desktop (docker compose) | Développement, tests d'intégration (Testcontainers) | Manuel |
| CI éphémère | Runner GitHub Actions + cluster **kind** | Tests de bout en bout, DAST, smoke test des manifests | Automatique, détruit à la fin du job |
| Staging | **Minikube** (Kubernetes) | Recette, tests de charge, démonstration | Automatique à chaque merge sur `main` |
| Production (cible) | Kubernetes managé — Azure AKS, région France Central | Exploitation | Approbation manuelle (*environment protection rule*) |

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
| **4. Test** | Tests unitaires, d'intégration, d'acceptation, E2E | Tests des règles d'autorisation (accès refusé sans rôle `seller`) ; **DAST** OWASP ZAP baseline sur l'environnement éphémère ; tests de non-exposition de données personnelles | xUnit, Testcontainers, Reqnroll, OWASP ZAP | 1, 3 |
| **5. Release** | Construction et publication des images | Image de base minimale (*chiseled* Ubuntu .NET, utilisateur non-root) ; **scan d'image** Trivy (bloquant si CVE critique/haute) ; **SBOM** CycloneDX ; image identifiée par son *digest* et le SHA du commit, jamais par `latest` | Docker Buildx, Trivy, GitHub Container Registry | 3 |
| **6. Deploy** | Déploiement Kubernetes | **Scan IaC** des manifests (Trivy config : pas de conteneur privilégié, `readOnlyRootFilesystem`, *limits* définies) ; Secrets Kubernetes (cible : Azure Key Vault + External Secrets) ; déploiement en *rolling update* avec *readiness probes* (pas de coupure) | Helm/Kustomize, kubectl, Trivy | 3, 4 |
| **7. Operate** | Exploitation | **TLS** sur l'Ingress (cert-manager) ; authentification et autorisation centralisées (**Keycloak**, OIDC, JWT, rôles `buyer`/`seller`/`admin`) ; **NetworkPolicies** (seul l'Ingress atteint l'API, seule l'API atteint PostgreSQL) ; limitation de débit sur l'Ingress ; HPA | Traefik, cert-manager, Keycloak, Kubernetes | 3, 4 |
| **8. Monitor** | Observabilité | Logs structurés **sans données personnelles** (pas d'email, pas de jeton) ; métriques et traces OpenTelemetry ; alertes (taux de 5xx, latence p95, échecs d'authentification répétés) ; scan quotidien des CVE | OpenTelemetry, Prometheus, Grafana, Loki | 4, 3 |

## 2.3 Chaîne de livraison et de déploiement continus

### Schéma détaillé

```mermaid
flowchart TB
    dev(["Développeur<br/>git push feature/*"]) --> pre

    subgraph LOCAL["Poste développeur"]
        pre["Hooks pre-commit<br/>Gitleaks + dotnet format"]
    end

    pre --> PR(["Pull request vers main"])

    subgraph CI["CI : GitHub Actions, à chaque PR"]
        direction TB
        s1["1. Checkout + setup .NET 10<br/>(global.json)"]
        s2["2. Secrets scan<br/>Gitleaks"]
        s3["3. Restore + audit NuGet<br/>SCA, échec si CVE"]
        s4["4. Build Release<br/>analyseurs Roslyn, warnings = erreurs"]
        s5["5. Tests unitaires<br/>xUnit + Coverlet"]
        s6["6. Tests d'intégration<br/>Testcontainers : PostgreSQL, RabbitMQ"]
        s7["7. Tests d'acceptation<br/>Reqnroll / Gherkin"]
        s8["8. Analyse SonarQube Cloud<br/>couverture, dette, SAST"]
        qg{"Quality gate<br/>couverture ≥ 80 %<br/>note A<br/>0 vuln. critique/haute"}
        s1 --> s2 --> s3 --> s4 --> s5 --> s6 --> s7 --> s8 --> qg
    end

    PR --> s1
    qg -- "KO" --> fail(["PR bloquée<br/>retour au développeur"])
    qg -- "OK + revue approuvée" --> merge(["Merge sur main"])

    subgraph CD["CD : GitHub Actions, à chaque merge sur main"]
        direction TB
        d1["9. Build images Docker<br/>chiseled, non-root"]
        d2["10. Scan Trivy image + IaC<br/>+ SBOM CycloneDX"]
        d3["11. Push GHCR<br/>tag = SHA du commit"]
        d4["12. Déploiement éphémère kind<br/>tests E2E + smoke"]
        d5["13. DAST OWASP ZAP baseline"]
        d6["14. Déploiement staging Minikube<br/>rolling update"]
        d7["15. Smoke test de performance k6<br/>p95, taux d'erreur"]
        d1 --> d2 --> d3 --> d4 --> d5 --> d6 --> d7
    end

    merge --> d1
    d7 --> appr{"Approbation<br/>manuelle"}
    appr -- "Oui" --> prod["16. Production (cible)<br/>AKS, déploiement canary"]
    prod --> mon["Monitoring<br/>Prometheus, Grafana, alertes"]
    d6 --> mon
    mon -. "incident / régression" .-> dev

    nightly(["Planifié chaque nuit"]) --> n1["Scan CVE dépendances + images<br/>Trivy, audit NuGet"]
    n1 -. "nouvelle CVE" .-> dev
```

### Description des étapes

| # | Étape | Déclencheur | Bloquant | Sortie / artefact | Indicateur |
|---|---|---|---|---|---|
| 1 | Checkout + setup .NET (version fixée par `global.json`) | PR, push `main` | Oui | — | — |
| 2 | Détection de secrets (Gitleaks) | PR | Oui | Rapport SARIF | 3 |
| 3 | Restore + audit NuGet | PR | Oui (CVE) | Liste des paquets vulnérables | 3 |
| 4 | Build Release, analyseurs Roslyn | PR | Oui (warning = erreur) | Binaires | 2 |
| 5 | Tests unitaires + couverture | PR | Oui | TRX + couverture OpenCover | 1 |
| 6 | Tests d'intégration (Testcontainers) | PR | Oui | TRX | 1 |
| 7 | Tests d'acceptation (Reqnroll) | PR | Oui | Rapport living documentation | 1 |
| 8 | Analyse SonarQube Cloud + quality gate | PR | Oui | Tableau de bord qualité | 1, 2, 3 |
| 9 | Build des images Docker | Merge `main` | Oui | Images OCI | — |
| 10 | Scan Trivy (image + manifests) + SBOM | Merge `main` | Oui (critique/haute) | Rapport SARIF, SBOM | 3 |
| 11 | Push vers GitHub Container Registry | Merge `main` | Oui | Image `ghcr.io/...:<sha>` | — |
| 12 | Déploiement sur cluster kind éphémère + tests E2E | Merge `main` | Oui | Résultats E2E | 1 |
| 13 | DAST OWASP ZAP baseline | Merge `main` | Oui (alertes High) | Rapport HTML ZAP | 3 |
| 14 | Déploiement staging Minikube | Merge `main` | Oui | Release déployée | 4 |
| 15 | Smoke test de performance k6 | Après staging | Oui (seuils k6) | Résumé k6 (p95, erreurs) | 4 |
| 16 | Production (cible hors POC) | Approbation manuelle | — | Release en production | 4 |

Pour le POC, le déploiement en staging (étape 14) s'exécute sur un **runner GitHub Actions auto-hébergé** installé sur le poste qui héberge Minikube, car un runner GitHub (cloud) ne peut pas joindre un cluster local. L'étape 16 est décrite comme cible : les consignes n'imposent pas un déploiement réel en production.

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
| **Unitaire** | Règles métier isolées (calcul de commission 5 %, validation d'un article, filtre anti-coordonnées du chat) | xUnit, NSubstitute, Coverlet | Développeurs | Lead dev (revue) | Chaque PR | 100 % de succès, couverture du code nouveau ≥ 80 % |
| **Intégration** | API + persistance + messagerie réelles (pas de mock de la base) | `WebApplicationFactory`, Testcontainers (PostgreSQL, RabbitMQ) | Développeurs | Lead dev | Chaque PR | 100 % de succès |
| **Acceptation (fonctionnel)** | Vérifier les critères d'acceptation des user stories | Reqnroll (Gherkin, en français) | PO + QA (scénarios), développeurs (implémentation des étapes) | **PO** (validation de l'US) | Chaque PR | 100 % des critères d'acceptation au vert |
| **Non-régression** | Garantir qu'une évolution ne casse pas l'existant | Exécution de **toute** la suite automatisée (unitaires, intégration, acceptation) | Toute l'équipe | Lead dev | Chaque PR et chaque merge | Aucun test précédemment vert ne passe au rouge |
| **E2E / smoke** | Valider le déploiement réel (Ingress, TLS, Keycloak, services) | Scripts HTTP (k6 en mode fonctionnel), kind | QA / DevOps | DevOps | Chaque merge | Endpoints critiques répondent, jeton OIDC accepté |
| **Performance / charge** | Mesurer latence p95, erreurs et montée en charge (HPA) | **k6** (seuils *pass/fail*), Prometheus/Grafana | QA / DevOps | Lead dev, direction (SLO) | Smoke à chaque déploiement staging ; charge complète avant release | Seuils de l'indicateur 4 respectés |
| **Sécurité — SAST / SCA / secrets** | Failles dans le code et les dépendances | SonarQube Cloud, audit NuGet, Dependabot, Gitleaks | Automatique | Lead dev / référent sécurité | Chaque PR + nuit | 0 critique/haute, 0 secret |
| **Sécurité — DAST** | Failles sur l'application déployée (en-têtes, cookies, injections…) | OWASP ZAP baseline | Automatique | Référent sécurité | Chaque merge | 0 alerte de niveau High |
| **Conformité réglementaire (RGPD)** | Pas de données personnelles dans les logs ; blocage de l'échange d'emails/téléphones dans le chat ; droit à l'effacement | Tests d'acceptation dédiés + revue | QA + DPO (externe) | DPO | Chaque PR (tests auto) + revue à chaque release | Scénarios de conformité au vert |
| **Accessibilité (RGAA / WCAG 2.1 AA)** | Front accessible (exigence du contexte) | axe-core, Lighthouse CI | Dev front | QA | Chaque PR front (**hors POC** : pas de front dans le prototype) | Score Lighthouse a11y ≥ 90, 0 violation axe critique |

### Lien outils → indicateurs

| Outil | Ce qu'il mesure | Indicateur | Où lire le résultat |
|---|---|---|---|
| Coverlet + ReportGenerator | Couverture lignes/branches | 1 | Artefact CI, SonarQube Cloud |
| Reqnroll | Critères d'acceptation au vert | 1 | Rapport *living documentation* (artefact CI) |
| SonarQube Cloud | Ratio de dette, note A–E, duplication, complexité, hotspots | 2, 3 | Tableau de bord + commentaire automatique sur la PR |
| Analyseurs Roslyn | Règles de qualité .NET à la compilation | 2 | Log de build (échec si warning) |
| Audit NuGet / Dependabot | CVE des dépendances | 3 | Log de restore, alertes GitHub |
| Trivy | CVE de l'image, mauvaise configuration des manifests | 3 | Onglet *Security* GitHub (SARIF) |
| Gitleaks | Secrets commités | 3 | Onglet *Security* GitHub |
| OWASP ZAP | Vulnérabilités applicatives à l'exécution | 3 | Rapport HTML (artefact CI) |
| k6 | Latence p95, taux d'erreur, débit | 4 | Résumé k6 (artefact CI), Grafana |
| Prometheus / Grafana | Disponibilité, latence, nombre de replicas | 4 | Tableaux de bord Grafana |

### Gestion des échecs

- **Test rouge en PR** : le merge est impossible (protection de branche) ; le développeur corrige dans la même branche.
- **Test instable (*flaky*)** : mis en quarantaine avec un ticket au sprint en cours, pas désactivé silencieusement.
- **Échec après merge sur `main`** (E2E, ZAP, k6) : priorité absolue de l'équipe ; correction immédiate ou *revert* du commit fautif. `main` doit rester déployable.
- **Nouvelle CVE (scan de nuit)** : ticket créé automatiquement, à traiter selon le MTTR de l'indicateur 3.

## 2.5 Mise en œuvre dans le dépôt (POC)

> Réalisé le 19/12/2026. Chaque outil a d'abord été exécuté sur le poste pour calibrer les seuils, corriger les
> constats et obtenir de vraies mesures (§ 1.5 de [01-indicateurs-qualite.md](01-indicateurs-qualite.md)), puis
> intégré à la chaîne.

### Fichiers

| Fichier | Rôle |
|---|---|
| [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) | Chaîne d'intégration : à chaque PR et à chaque merge sur `main` |
| [`.github/workflows/nightly.yml`](../.github/workflows/nightly.yml) | Scan planifié chaque nuit : dépendances NuGet et images reconstruites sur une base à jour |
| [`.github/dependabot.yml`](../.github/dependabot.yml) | Mises à jour hebdomadaires groupées : NuGet, images de base, actions GitHub |
| [`.pre-commit-config.yaml`](../.pre-commit-config.yaml) | Hooks du poste développeur : Gitleaks, `dotnet format` |
| [`SonarQube.Analysis.xml`](../SonarQube.Analysis.xml) | Paramètres d'analyse partagés par la CI et l'analyse locale |
| [`.trivyignore.yaml`](../.trivyignore.yaml) | Exceptions Trivy, chacune justifiée (jamais pour un constat critique ou haut) |
| [`deploy/ci/run-dast.sh`](../deploy/ci/run-dast.sh), [`compose.dast.yaml`](../deploy/ci/compose.dast.yaml) | Environnement éphémère et scan ZAP, utilisables en CI et sur le poste |

### Jobs et portes de qualité

| Job | Étapes (§ 2.3) | Outil (version épinglée) | Porte bloquante |
|---|---|---|---|
| `secrets` | 2 | Gitleaks 8.30.1, historique complet | Au moins un secret détecté |
| `build-test` | 3 à 8 | Audit NuGet, analyseurs Roslyn, xUnit, Testcontainers, Reqnroll, Coverlet, SonarScanner 12.2 | CVE dans une dépendance ; avertissement de compilation ; test rouge ; couverture < 80 % ; quality gate SonarQube Cloud |
| `codeql` | 8 (complément) | CodeQL (C#, workflows GitHub Actions), requêtes *security-and-quality* | Alerte publiée dans l'onglet *Security* |
| `iac` | 10 | Trivy 0.77 `config` (manifests, Dockerfiles) | Constat critique ou haut |
| `images` | 9 à 11 | Docker, Trivy 0.77 `image`, SBOM CycloneDX, GHCR | CVE critique ou haute **avec correctif disponible** |
| `dast` | 13 | OWASP ZAP 2.17.1, scan d'API guidé par OpenAPI et authentifié | Alerte de risque élevé (High) |

Résultats publiés :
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

### Activer SonarQube Cloud (action du propriétaire du dépôt)

L'analyse SonarQube Cloud est déjà écrite dans `ci.yml`, mais elle ne s'exécute que si le dépôt a les identifiants. Sans eux, elle est sautée et signalée, et la porte de couverture locale reste appliquée.
1. Sur [sonarcloud.io](https://sonarcloud.io), importer l'organisation GitHub et le dépôt (gratuit pour un dépôt public), puis **désactiver l'analyse automatique**, car l'analyse est faite par la CI.
2. Dans *Settings → Secrets and variables → Actions* du dépôt :
   - créer le secret `SONAR_TOKEN` ;
   - créer les variables `SONAR_ORGANIZATION` et `SONAR_PROJECT_KEY`.
3. Rendre les jobs obligatoires dans la protection de la branche `main` (*Require status checks to pass*).

Les mesures de l'indicateur 2 ont été obtenues avec la même configuration sur un serveur SonarQube Community local (`sonarqube:26.12.0-community`).
