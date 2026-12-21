# 3. Compétences et formation

> Phase 1 — Structuration du processus de développement

## 3.1 Organisation de l'équipe

L'équipe IT actuelle (lead developer + 2 développeurs confirmés, 5 ans d'expérience) ne couvre pas toutes les compétences du projet. Chaque recrutement correspond à un **profil standard du marché** : aucun profil ne cumule des expertises sans lien entre elles.

| Rôle | Effectif | Statut | Responsabilités principales |
|---|---|---|---|
| **Lead developer** | 1 | En poste | Architecture, choix techniques (ADR), revues de code, quality gates, coaching de l'équipe, référent qualité |
| **Développeur back-end .NET confirmé** | 2 | En poste | Services métier (catalogue, commandes, notifications), tests unitaires et d'intégration. L'un des deux est **security champion** (voir 3.4) |
| **Ingénieur DevOps / SRE** | 1 | À recruter | Kubernetes, pipeline CI/CD, observabilité, exploitation, montée en charge |
| **Développeur front-end** | 1 | À recruter | Interface web (React/TypeScript), accessibilité RGAA, internationalisation |
| **Ingénieur QA / automatisation des tests** | 1 | À recruter | Stratégie de test, scénarios Gherkin avec le PO, tests E2E et de charge |
| **Product Owner** | 1 | En poste (dirigeant·e) | Backlog, priorisation, validation des user stories |
| **UX/UI designer** | 1 | Freelance, ponctuel | Maquettes, parcours utilisateur, design accessible |
| **Expert sécurité applicative (pentest)** | — | Prestation externe, 1 audit par release majeure | Tests d'intrusion, revue de l'architecture de sécurité |
| **DPO** | — | DPO externe mutualisé | Conformité RGPD (données personnelles, paiement, chat) |

Les recrutements sont étalés : DevOps et QA dès le démarrage, car la chaîne CI/CD et les tests conditionnent tout le reste ; le développeur front-end au démarrage des écrans (après le socle API).

## 3.2 Cartographie des compétences

Échelle : **0** aucune · **1** notions · **2** autonome avec appui · **3** autonome · **4** expert / référent capable de former.
Les niveaux de l'équipe en poste sont une **estimation initiale** du lead developer, à confirmer par une auto-évaluation suivie d'un entretien individuel.

| Domaine | Compétence | Niveau requis | Lead dev | Dev 1 | Dev 2 | DevOps* | Front* | QA* | Écart |
|---|---|:---:|:---:|:---:|:---:|:---:|:---:|:---:|---|
| **Développement** | C# / .NET 10, ASP.NET Core | 3 | 4 | 3 | 3 | 1 | 1 | 2 | Couvert |
| | EF Core, PostgreSQL, modélisation | 3 | 3 | 3 | 2 | 1 | 0 | 1 | Faible |
| | Architecture événementielle (RabbitMQ, outbox, idempotence) | 3 | 3 | 1 | 1 | 2 | 0 | 1 | **Fort** |
| | Front-end React / TypeScript | 3 | 1 | 1 | 1 | 0 | 4 | 1 | Couvert par recrutement |
| | Accessibilité (RGAA/WCAG) et i18n | 3 | 1 | 0 | 0 | 0 | 3 | 2 | Couvert par recrutement |
| **Qualité / tests** | Tests unitaires et d'intégration (xUnit, Testcontainers) | 3 | 3 | 2 | 2 | 1 | 2 | 3 | Moyen |
| | BDD / tests d'acceptation (Gherkin, Reqnroll) | 3 | 2 | 1 | 1 | 0 | 1 | 4 | Moyen |
| | Tests de performance (k6) | 2 | 2 | 0 | 0 | 3 | 0 | 3 | Couvert par recrutement |
| | Analyse de qualité de code (SonarQube) | 3 | 3 | 2 | 2 | 2 | 2 | 3 | Faible |
| **Sécurité** | Sécurité applicative (OWASP Top 10, ASVS) | 3 | 3 | 1 | 2 | 2 | 1 | 2 | **Fort** |
| | OAuth2 / OIDC, Keycloak | 3 | 2 | 1 | 1 | 2 | 1 | 0 | **Fort** |
| | Modélisation des menaces (STRIDE) | 2 | 2 | 0 | 0 | 1 | 0 | 1 | Moyen |
| | RGPD appliqué au développement | 2 | 2 | 1 | 1 | 1 | 1 | 1 | Moyen (appui DPO) |
| **DevOps / plateforme** | Docker, images sécurisées | 3 | 3 | 2 | 2 | 4 | 1 | 2 | Faible |
| | **Kubernetes** (déploiement, HPA, NetworkPolicy, Helm) | 3 | 2 | 0 | 1 | 4 | 0 | 1 | **Fort** (un seul expert) |
| | CI/CD GitHub Actions | 3 | 3 | 1 | 1 | 4 | 2 | 3 | Moyen |
| | Observabilité (OpenTelemetry, Prometheus, Grafana) | 3 | 2 | 1 | 1 | 4 | 1 | 2 | Moyen |
| **Méthodes** | Scrum, user stories, estimation | 3 | 3 | 3 | 3 | 2 | 3 | 3 | Couvert |

\* Profils à recruter : niveaux attendus à l'embauche (critères de la fiche de poste).

### Écarts prioritaires

1. **Kubernetes et déploiement** : seul le futur DevOps sera autonome. Si cette personne est absente, plus aucune mise en production n'est possible : c'est un risque de **bus factor = 1**. Les développeurs doivent être capables de diagnostiquer leurs propres services en staging.
2. **Sécurité applicative et OIDC** : l'application traite des paiements et des données personnelles. La sécurité ne peut pas reposer sur le lead dev et un audit externe annuel.
3. **Architecture événementielle** : la notification de changement de prix (vers les acheteurs et l'anti-fraude) et l'évolutivité (enchères, live) reposent sur la messagerie asynchrone, que les développeurs maîtrisent peu.

## 3.3 Action de formation : parcours « Kubernetes et DevSecOps pour développeurs .NET »

L'action cible les écarts 1 et 2. L'écart 3 est traité par le compagnonnage pendant les sprints (voir 3.4).

| | |
|---|---|
| **Public** | Les 2 développeurs back-end, le développeur front-end et le QA. Le lead dev suit le module 2 pour passer au niveau 3 sur OIDC |
| **Prérequis** | Docker de base (niveau 2), Git, C# |
| **Objectifs pédagogiques** | À l'issue du parcours, chaque participant sait : (1) déployer, mettre à l'échelle et diagnostiquer un service .NET sur Kubernetes (Deployment, Service, Ingress, probes, HPA, logs, `kubectl describe`) ; (2) sécuriser une API avec Keycloak (OIDC, JWT, rôles, politiques d'autorisation) ; (3) identifier et corriger les vulnérabilités OWASP Top 10 détectées par la pipeline (SonarQube, Trivy, ZAP) |
| **Niveau visé** | Kubernetes : 0–1 → **2** ; OIDC/Keycloak : 1 → **3** ; sécurité applicative : 1–2 → **3** pour le security champion, **2** pour les autres |
| **Durée totale** | 5 jours de formation + 4 semaines de mise en pratique encadrée |

### Déroulé

| Phase | Format | Durée | Contenu | Animateur |
|---|---|---|---|---|
| **Module 1 — Kubernetes pour développeurs** | Formation inter-entreprises, organisme certifié Qualiopi (prise en charge OPCO possible) | 3 jours | Architecture d'un cluster, Pods/Deployments/Services, ConfigMaps/Secrets, Ingress, probes, HPA, Helm, diagnostic. Programme aligné sur la certification **CKAD** | Formateur certifié |
| **Module 2 — Sécuriser une application .NET** | Atelier interne sur le code du projet | 2 jours | J1 : OWASP Top 10 appliqué à ASP.NET Core, lecture des rapports SonarQube/Trivy/ZAP de **notre** pipeline. J2 : OAuth2/OIDC, configuration du realm Keycloak de Collector, politiques d'autorisation `buyer`/`seller`/`admin` | Lead dev + DevOps |
| **Mise en pratique** | Dojo hebdomadaire (2 h) + binômage | 4 semaines | Chaque participant déploie lui-même une évolution en staging et corrige au moins une vulnérabilité remontée par la pipeline, en binôme avec le DevOps | DevOps (Kubernetes), lead dev (sécurité) |
| **Certification (optionnelle)** | Examen en ligne | — | CKAD (Linux Foundation) pour les volontaires | — |

### Évaluation de l'efficacité (modèle de Kirkpatrick)

| Niveau | Question | Mesure | Cible |
|---|---|---|---|
| 1. Réaction | La formation était-elle utile ? | Questionnaire à chaud | Satisfaction ≥ 4/5 |
| 2. Apprentissage | Les connaissances sont-elles acquises ? | Exercice pratique en fin de module : déployer le service Catalog sur Minikube, protégé par Keycloak | 100 % des participants réussissent |
| 3. Comportement | Les pratiques changent-elles ? | Nouvelle auto-évaluation de la matrice à M+2 ; nombre de déploiements en staging réalisés par d'autres personnes que le DevOps | Niveaux visés atteints ; ≥ 50 % des déploiements par les développeurs |
| 4. Résultats | Le projet en bénéficie-t-il ? | Indicateur 3 (MTTR des vulnérabilités) et délai de résolution des incidents de staging | MTTR critique/haute ≤ 7 jours ; incidents de staging résolus sans escalade vers le DevOps |

### Planning

Module 1 pendant le **sprint 1** (le cluster de staging est monté en parallèle par le DevOps) ; module 2 au **sprint 2**, dès que Keycloak et la pipeline de sécurité sont en place, pour travailler sur des résultats réels ; mise en pratique pendant les sprints 2 et 3.

## 3.4 Dispositifs continus de montée en compétences

| Dispositif | Fonctionnement | Écart traité |
|---|---|---|
| **Security champion** | Un développeur volontaire, référent sécurité de l'équipe : participe aux modélisations de menaces, revoit les PR sensibles, assure la veille CVE. 10 % de son temps y est consacré | Sécurité |
| **Binômage et revues de code** | Rotation des binômes sur les sujets mal maîtrisés (messagerie, Kubernetes) ; les revues servent aussi à transmettre les connaissances | Architecture événementielle, Kubernetes |
| **ADR** (*Architecture Decision Records*) | Chaque choix technique est documenté avec son contexte, les options écartées et la décision : [05 § 5.4](05-architecture.md#54-choix-techniques) pour le POC, [06 § 6.7](06-experimentation.md#67-conclusion--décisions) pour l'expérimentation. Avec l'équipe complète : un fichier par décision dans `docs/adr/` | Partage de l'architecture, onboarding |
| **Guide d'onboarding** | README + scripts permettant de lancer l'environnement complet en moins d'une heure | Intégration des nouveaux arrivants |
| **Veille et bac à sable** | Une demi-journée par sprint pour expérimenter une technologie en bac à sable (voir le protocole d'expérimentation) | Anticipation des évolutions (streaming, bot, enchères) |
