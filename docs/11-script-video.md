# Script de la vidéo de démonstration

> Durée cible : **12 min**. Version courte (≈ 8 min) : garder seulement les scènes marquées ★.
> Les phrases entre guillemets sont à dire ; le reste décrit l'écran et les actions.
> Lecture conseillée : dire les phrases avec ses mots, sans les réciter mot à mot.

## Avant d'enregistrer

**La veille**
1. Démarrer le cluster : `minikube start -p collector-sandbox`, puis attendre que tous les pods soient prêts
   (`kubectl get pods -A`).
2. Lancer une fois `deploy/audit/smoke-test.sh` et `deploy/audit/run-probes.sh` : les deux doivent finir sans écart.
   Ce premier passage « chauffe » aussi les connexions (la première requête prend environ 1 s).
3. Préparer le front (une fois : fichier `hosts` et AC interne, voir
   [deploy/k8s/README.md](../deploy/k8s/README.md#front-de-démonstration-navigateur)), puis, dans cet ordre :
   ```bash
   deploy/k8s/demo-data.sh --purge-smoke   # retire les articles « [smoke] » du catalogue
   deploy/k8s/demo-data.sh --delete        # repart de zéro si les comptes existent déjà
   deploy/k8s/demo-data.sh                 # vendeur-demo, acheteur-demo et 6 articles
   ```
   Noter le mot de passe affiché, **hors de l'écran filmé**. Se connecter une fois avec chaque compte, puis se
   déconnecter.
4. Ouvrir une **PR `main → prod`**, sans la fusionner, et attendre la fin de sa CI : le contrôle de promotion doit
   être rouge et la fusion bloquée (scène 11). La fermer après l'enregistrement.
5. Vérifier que **le dernier run de la CI sur `main` est vert**, job *Promotion main → test* compris (scène 11) et que la page SonarQube Cloud montre
   l'analyse de ce run (scène 12). Le constat OTLP (A-14) doit y être marqué *Accepted*, avec un commentaire qui
   renvoie à R-14. Relever les chiffres affichés (notes, couverture) et adapter les phrases de la scène 12 s'ils
   diffèrent de ceux du script.
6. Répéter la vidéo une fois à blanc, chronomètre en main. Elle crée des annonces : refaire ensuite le point 3.

**Juste avant**
- Fermer toutes les applications inutiles : l'hôte sature sous 2 Go de mémoire libre (incidents D14, D20).
- OBS Studio : 1920×1080, 30 i/s, **encodeur NVIDIA NVENC** (pour ne pas prendre de CPU au cluster), micro testé.
- Terminal : police 18 à 20 pt, fond sombre, fenêtre plein écran. Deux onglets : **T1** (bash, Git Bash) et
  **T2** (PowerShell).
- Front (scène 6) : **deux fenêtres** côte à côte, chacune sur une moitié de l'écran, zoom à 90 %, toutes deux sur
  `https://collector.local`, non connectées :
  - **fenêtre V** (vendeur) : fenêtre normale ;
  - **fenêtre A** (acheteur) : fenêtre de navigation privée (sinon la session Keycloak serait partagée).
- Navigateur, un onglet par écran, déjà ouverts et zoomés à 125 % :
  1. dépôt GitHub, `docs/04-exigences-backlog.md` ;
  2. `docs/05-architecture.md`, à la § 5.3 (le schéma s'affiche sur GitHub) ;
  3. Jaeger : http://localhost:16686 ;
  4. Grafana : http://localhost:3000, tableau de bord « Collector.shop – vue d'ensemble » ;
  5. `docs/02-devsecops-cicd.md`, à la § 2.1 *Modèle de branches* ;
  6. GitHub, onglet *Actions*, dernier run vert sur `main` ;
  7. GitHub, la PR `main → prod` ouverte pour la démonstration ;
  8. SonarQube Cloud, page *Summary* du projet `Bloc3_Projet_Collector`, branche `main` ;
  9. `docs/08-audit-securite-remediation.md`, à la § 8.8.
- Port-forwards ouverts dans un troisième terminal, hors champ :
  ```powershell
  kubectl port-forward -n ingress svc/traefik 443:443
  kubectl port-forward -n observability svc/grafana 3000:80
  kubectl port-forward -n observability svc/jaeger 16686:16686
  ```
- Notifications Windows désactivées (mode Ne pas déranger).

**Au montage** : couper les attentes des scripts (sondes, montée de l'HPA) et ajouter si besoin un carton
« 3 minutes plus tard ».

## Minutage

| # | Temps | Scène | Écran |
|---|---|---|---|
| 1 ★ | 0:00 – 0:40 | Introduction | GitHub, README du dépôt |
| 2 ★ | 0:40 – 1:30 | La fonctionnalité réalisée | `docs/04`, user stories |
| 3 | 1:30 – 2:30 | Architecture | `docs/05`, schéma § 5.3 |
| 4 ★ | 2:30 – 3:00 | Le cluster | T1 : `kubectl get pods -A` |
| 5 ★ | 3:00 – 3:30 | Lancement du test de charge | T2 : `run-load-test.ps1` |
| 6 ★ | 3:30 – 5:20 | Parcours métier dans le front | Fenêtres V et A |
| 7 | 5:20 – 6:00 | Trace distribuée | Jaeger |
| 8 | 6:00 – 6:30 | Règle anti-contournement RG-07 | T1 : `dotnet test` |
| 9 ★ | 6:30 – 7:20 | Sondes de sécurité | T1 : `run-probes.sh` |
| 10 ★ | 7:20 – 8:30 | Montée en charge | T2, puis Grafana |
| 11 ★ | 8:30 – 9:40 | Chaîne CI/CD et branches de promotion | `docs/02` § 2.1, GitHub Actions, PR bloquée |
| 12 ★ | 9:40 – 10:50 | Qualité du code : SonarQube Cloud | SonarQube Cloud |
| 13 | 10:50 – 11:30 | Audit et remédiation | `docs/08`, § 8.8 |
| 14 ★ | 11:30 – 12:00 | Conclusion | README ou `docs/README.md` |

La scène 5 lance la charge **avant** les scènes 6 à 9 : le test dure environ 5 minutes et arrive à son palier
pendant la scène 10.

---

## 1 ★ Introduction (0:00 – 0:40)

**Écran** : page d'accueil du dépôt GitHub (README).

> « Bonjour. Je présente le prototype de Collector.shop, une place de marché d'objets de collection entre
> particuliers. Le site se rémunère par une commission de 5 % sur chaque vente.
> En tant que lead developer, j'ai mis en place le processus de développement, réalisé un premier service
> déployé sur Kubernetes, puis audité sa sécurité.
> Dans cette vidéo, je montre le prototype qui fonctionne, de la mise en vente d'un article jusqu'à la
> notification de l'acheteur, puis la façon dont sa qualité et sa sécurité sont vérifiées. »

## 2 ★ La fonctionnalité réalisée (0:40 – 1:30)

**Écran** : `docs/04-exigences-backlog.md`, faire défiler jusqu'aux user stories US-01 à US-07.

> « La fonctionnalité choisie, c'est la mise en vente d'un article et le suivi de son prix.
> Un vendeur publie un article. Un acheteur peut le suivre. Quand le vendeur baisse le prix, l'acheteur est
> prévenu.
> Elle couvre sept user stories, chacune avec ses critères d'acceptation écrits en Gherkin : il y en a 36,
> tous automatisés.
> Une règle métier compte particulièrement : la règle RG-07. Une annonce ne doit pas contenir de téléphone ni
> d'email. Sinon, vendeur et acheteur concluent la vente hors du site, et la commission disparaît. »

## 3 Architecture (1:30 – 2:30)

**Écran** : `docs/05-architecture.md`, schéma de la § 5.3. Suivre avec la souris le chemin client → Traefik →
catalog-api → PostgreSQL et RabbitMQ → notifications-api.

> « Voici l'architecture du prototype, telle qu'elle tourne sur le cluster.
> Les requêtes entrent par Traefik, en HTTPS. Le navigateur y charge un petit front de démonstration ; ses
> appels vont à deux services en .NET 10 : Catalog, pour les articles et les prix, et Notifications.
> Quand un prix change, Catalog enregistre le prix et l'événement dans la même transaction PostgreSQL : c'est
> le pattern outbox. L'événement est ensuite publié sur RabbitMQ, et Notifications le consomme. Aucun
> événement ne peut donc être perdu, même si RabbitMQ est en panne.
> Keycloak gère l'identité, avec OpenID Connect. Chaque service vérifie lui-même le jeton.
> Tous les flux internes sont chiffrés et vérifiés, chaque flux réseau est ouvert explicitement, et tout le
> reste est refusé. »

## 4 ★ Le cluster (2:30 – 3:00)

**Écran** : T1.

```bash
kubectl get pods -A
```

> « Le tout est déployé sur Minikube par un seul script, idempotent.
> On retrouve un namespace par rôle : les API et le front dans collector, Keycloak dans identity, PostgreSQL dans data,
> RabbitMQ et ses trois nœuds dans messaging, les sauvegardes dans backup, et l'observabilité. Tous les pods
> sont prêts. »

## 5 ★ Lancement du test de charge (3:00 – 3:30)

**Écran** : T2.

```powershell
./load-tests/run-load-test.ps1 -PeakRate 150
```

> « Je lance tout de suite un test de charge avec k6, à l'intérieur du cluster. Il simule la navigation dans
> le catalogue et monte jusqu'à 150 itérations par seconde. On regardera le résultat dans quelques minutes.
> Pour l'instant, le service tourne sur deux réplicas. »

## 6 ★ Parcours métier dans le front (3:30 – 5:20)

**Écrans** : fenêtres V (vendeur) et A (acheteur), côte à côte. Actions dans l'ordre :
1. **V** : le catalogue ; cliquer sur le filtre *Figurines*, puis sur *Tout*.
2. **V** : *Connexion* → page Keycloak → `vendeur-demo` et le mot de passe → retour au site, pseudonyme affiché.
3. **V** : *Vendre* → exemple **Conforme** → *Mettre en vente* : statut **Publié**.
4. **V** : *Vendre* → exemple **Coordonnée masquée** → *Mettre en vente* : statut **En revue manuelle**. Montrer
   la phrase « … collec98 arobase mail point com » dans la description.
5. **A** : *Connexion* avec `acheteur-demo` ; ouvrir la figurine publiée à l'étape 3 (première carte du
   catalogue) → *Suivre cet article*.
6. **V** : *Catalogue* → la même figurine → *Espace vendeur* : nouveau prix **119,90** → *Modifier le prix*.
7. **A** : sans rien toucher, l'alerte apparaît en bas à droite (quelques secondes), le badge passe à 1 et le
   prix de la fiche se met à jour. Cliquer sur *Mes alertes*.

> « Voici le front de démonstration, servi par le cluster. C'est un catalogue public, filtrable par catégorie.
> Je me connecte en vendeur. La connexion passe par Keycloak, avec le flux Authorization Code et PKCE : le site
> ne voit jamais mon mot de passe.
> Je mets un objet en vente. Le contrôle automatique est fait par l'API : l'annonce est conforme, elle est
> publiée tout de suite.
> Deuxième annonce : dans la description, une adresse email déguisée, « arobase », « point com ». Elle n'est pas
> refusée, mais envoyée en revue manuelle : c'est la règle RG-07, qui protège la commission du site.
> À droite, je suis un acheteur, dans une autre session. Je trouve la figurine et je la suis.
> Côté vendeur, je baisse son prix à 119,90 euros. L'historique des prix est enregistré.
> Et sans recharger la page, l'acheteur reçoit l'alerte : le changement de prix a traversé Catalog, PostgreSQL,
> l'outbox, RabbitMQ, puis Notifications.
> Ce front n'utilise aucune bibliothèque externe, et sa politique de sécurité interdit tout script injecté. »

Point d'oral : le même parcours est rejoué sans navigateur par `deploy/audit/smoke-test.sh`, après chaque
déploiement (plan B si le front ne s'affiche pas).

## 7 Trace distribuée (5:20 – 6:00)

**Écran** : Jaeger. Service `catalog-api`, opération `PATCH /api/items/{id}/price`, *Find Traces*, ouvrir la
trace la plus récente.

> « Les deux services sont instrumentés avec OpenTelemetry.
> Voici la trace du changement de prix que l'on vient de faire dans le front. Elle commence par la requête HTTP, passe par
> la transaction PostgreSQL, puis par la publication de l'outbox, et se termine dans le service
> Notifications.
> Le contexte de trace est enregistré dans l'outbox, puis transmis dans le message RabbitMQ. Même si la
> publication est asynchrone, on garde une seule trace de bout en bout. C'est précieux pour diagnostiquer un
> incident en production. »

## 8 Règle anti-contournement RG-07 (6:00 – 6:30)

**Écran** : T1.

```bash
dotnet test tests/Collector.Catalog.UnitTests --filter "FullyQualifiedName~ContactInfoDetector"
```

> « On a vu la règle RG-07 dans le front. Derrière, lors de l'audit, j'ai écrit un corpus de douze tentatives
> de contournement : "arobase", chiffres espacés, numéro en toutes lettres…
> Au départ, onze sur douze passaient. Aujourd'hui, le détecteur les arrête toutes, sans bloquer les
> descriptions ordinaires comme un ISBN ou une date. »

## 9 ★ Sondes de sécurité (6:30 – 7:20)

**Écran** : T1.

```bash
deploy/audit/run-probes.sh
```

Au montage, couper l'attente de la rafale. Finir sur la dernière ligne (0 écart).

> « Ce script audite la sécurité du cluster déployé. Il joue deux rôles.
> D'abord, celui d'un attaquant externe, qui passe par Traefik : rien d'interne n'est exposé, les anciennes
> versions de TLS sont refusées, et une rafale de requêtes est limitée.
> Ensuite, celui d'un conteneur compromis dans le namespace des API. Il n'atteint ni la base, ni le broker,
> ni Internet. Les flux en clair sont fermés. Et les secrets sont chiffrés dans etcd.
> Vingt-huit contrôles, zéro écart. Lors de l'audit initial, on en comptait sept. Le script renvoie une erreur
> au premier écart : il sert de test de non-régression. »

## 10 ★ Montée en charge (7:20 – 8:30)

**Écran** : T2 d'abord (lignes de suivi de l'HPA), puis Grafana, rangées *API* et *Élasticité*.

> « Revenons au test de charge. Il est maintenant à son palier de 150 itérations par seconde.
> L'autoscaler a ajouté des réplicas : on est passé de deux à cinq, le maximum configuré.
> Dans Grafana, la latence au 95e centile reste de quelques millisecondes, très loin de l'objectif de 300, et
> aucune requête n'a échoué pendant l'ajout des pods.
> Lors des mesures, j'ai obtenu un p95 de 3,7 millisecondes en lecture. Avec 20 % d'écritures authentifiées,
> le p95 en écriture est de 9 à 12 millisecondes, pour un objectif de 500.
> Ce test fait aussi apparaître un axe d'amélioration : la requête CPU des pods est sous-dimensionnée, et
> l'autoscaler ajoute des pods plus tôt que nécessaire. »

Si le test n'a pas encore fini : laisser T2 visible jusqu'au rapport k6 (seuils tenus), ou couper au montage.

## 11 ★ Chaîne CI/CD et branches de promotion (8:30 – 9:40)

**Écrans**, dans l'ordre :
1. `docs/02-devsecops-cicd.md`, § 2.1 *Modèle de branches* : le schéma `dev → main → test → prod` ;
2. GitHub, onglet *Actions* : le dernier run vert sur `main`, graphe des jobs ouvert, jusqu'au job
   **Promotion main → test** ;
3. la PR `main → prod` préparée pour la démonstration (voir « Avant d'enregistrer ») : le job
   **Contrôle de promotion (test → prod)** en rouge et le bouton *Merge* bloqué.

> « Le code suit quatre branches. On développe sur dev, puis on ouvre une pull request vers main.
> À chaque pull request, la chaîne d'intégration s'exécute. Elle cherche les secrets dans tout l'historique,
> compile avec les avertissements traités comme des erreurs, lance les 214 tests et exige 80 % de couverture : on
> est au-dessus de 90 %. Elle analyse le code avec CodeQL, scanne les images et les manifests avec Trivy, et
> lance OWASP ZAP contre les deux API, sur un environnement éphémère.
> Les branches main et prod sont protégées : on n'y entre que par une pull request, et seulement si tous ces
> contrôles sont verts. Personne ne peut passer outre, pas même moi en administrateur.
> Une fois main validée, ses images sont publiées et signées avec cosign, et le code est promu automatiquement
> sur la branche test.
> Sur test, un développeur peut essayer une modification directement. Mais un essai ne doit jamais partir en
> production. Pour aller en prod, il faut une pull request depuis test, et un contrôle vérifie que le contenu de
> test est identique à une version de main.
> Ici, j'ai ouvert une pull request de main vers prod : elle ne vient pas de test, le contrôle échoue, et la
> fusion est bloquée. Seul du code passé par main et par toute sa chaîne de contrôle peut atteindre la
> production. »

Point d'oral : un essai sur `test` est permis, mais il doit être annulé, ou passer par `main`, avant toute promotion.

## 12 ★ Qualité du code : SonarQube Cloud (9:40 – 10:50)

**Écran** : SonarQube Cloud, page *Summary* du projet, branche `main`. Montrer dans l'ordre :
1. le bandeau **Quality gate : Passed** ;
2. les trois notes **Security**, **Reliability**, **Maintainability** ;
3. **Coverage** et **Duplications** ;
4. *Issues*, filtre *Accepted* : le constat OTLP et son commentaire.

> « Pour la qualité du code, j'utilise SonarQube Cloud. L'analyse est lancée par la CI à chaque push, avec les
> résultats des tests et la couverture. Elle a deux rôles.
> Le premier : mesurer la dette technique, mon deuxième indicateur. La maintenabilité et la fiabilité sont notées
> A, avec un ratio de dette d'environ 0,1 %, et une duplication sous 1 %.
> Le second : bloquer. La quality gate porte sur le code nouveau : au moins 80 % de couverture, note A, aucune
> vulnérabilité. Si elle échoue, la CI échoue, et le code n'est pas livrable.
> Sa première analyse a été instructive. La couverture affichée était de 78 % : un script de déploiement
> PowerShell était compté comme du code applicatif. Une fois exclu, on retrouve plus de 90 %.
> Elle a aussi relevé huit constats de sécurité. Sept portaient sur l'outillage de test : je les ai exclus un par
> un, avec leur justification dans un fichier versionné. Le huitième était réel : la télémétrie OpenTelemetry
> part en clair des API. Ni l'audit ni Trivy ne l'avaient vu.
> Je l'ai ajouté au plan de remédiation, avec la même cotation que les autres : moyen. Il est accepté ici
> jusqu'à sa correction, prévue au prochain sprint, pour rester visible. »

Point d'oral : un constat de l'outillage peut être exclu dans le dépôt, un constat du code livré jamais. On le
corrige, ou on l'accepte dans SonarQube avec un renvoi au plan.

## 13 Audit et remédiation (10:50 – 11:30)

**Écran** : `docs/08-audit-securite-remediation.md`, tableau de la § 8.8.

> « L'audit a relevé treize constats, dont deux critiques. Les outils automatiques n'en avaient vu aucun : des
> comptes de démonstration dans le realm déployé, et le contournement de la règle RG-07.
> Le plan de remédiation les classe par criticité, en trois horizons. Tous ont été traités : zéro écart,
> restauration de sauvegarde testée, alertes déclenchées lors d'une attaque rejouée.
> Le quatorzième, celui de SonarQube, est planifié au prochain sprint.
> Reste un regard extérieur : le cahier des charges du test d'intrusion est prêt. »

## 14 ★ Conclusion (11:30 – 12:00)

**Écran** : `docs/README.md` (tableau des livrables).

> « Pour conclure : le prototype fonctionne de bout en bout, il est mesuré par quatre indicateurs de qualité,
> et sa sécurité est vérifiée à chaque déploiement.
> Les limites sont connues : un cluster d'un seul nœud, et une charge maximale bornée par mon poste. La
> prochaine étape est un environnement de recette, pour la charge de référence et le test d'intrusion.
> Toute la documentation est dans le dossier docs du dépôt. Merci de votre attention. »

---

## Version courte (≈ 7 min)

Scènes 1, 2, 4, 5, 6, 9, 10, 11, 12 et 14. Dans la scène 11, montrer seulement le schéma des branches et la PR bloquée (environ 40 s). Dans la scène 12, garder seulement la quality gate, les notes et le
constat réel (environ 40 s). Dans la scène 6, sauter l'étape 4 (coordonnée masquée, environ 20 s) et ajouter une
phrase pour remplacer l'architecture :

> « Derrière ce parcours : Traefik en entrée, deux services .NET, PostgreSQL, RabbitMQ avec une outbox pour ne
> perdre aucun événement, et Keycloak pour l'identité. »

## Si quelque chose casse pendant l'enregistrement

| Problème | Que faire |
|---|---|
| Une ligne `ÉCHEC` ou `ÉCART` | Arrêter l'enregistrement, relancer le script hors caméra pour comprendre, reprendre la scène |
| Nœud `NotReady`, pods qui redémarrent | Fermer OBS et les autres applications, attendre le retour des pods, ne pas relancer la charge tout de suite |
| Le front : certificat refusé ou site introuvable | Vérifier le port-forward 443, le fichier `hosts` et l'AC importée ; sinon jouer la scène 6 avec `smoke-test.sh` |
| Le front : mot de passe refusé | Relancer `deploy/k8s/demo-data.sh` hors caméra : il génère un nouveau mot de passe |
| Jaeger ne trouve pas la trace | Élargir *Lookback* à 15 min, ou chercher sur le service `notifications-api` |
| Test de charge lent à monter | Enregistrer la scène 10 séparément, plus tard, et la placer au montage |
