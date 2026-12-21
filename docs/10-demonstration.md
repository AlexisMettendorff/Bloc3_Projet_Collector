# 10. Démonstration et soutenance

> Critères 3 et 10 de la grille : démontrer le POC et présenter les livrables.
> Format : 20 min de présentation avec démonstration, puis 15 min d'échange.

## 10.1 Déroulé (20 min)

| Temps | Partie | Support | Critères |
|---|---|---|---|
| 0:00 – 2:00 | Contexte : marketplace, commission de 5 %, règle RG-07 (pas de coordonnées dans les annonces) | [04](04-exigences-backlog.md) | 3 |
| 2:00 – 5:00 | Processus : 4 indicateurs et leur état ; chaîne CI/CD et sa conformité ; types de tests | [01 § 1.5](01-indicateurs-qualite.md#15-mesures-effectuées-sur-le-poc), [02 § 2.3, 2.6](02-devsecops-cicd.md), onglet *Actions* du dépôt | 4, 6, 7 |
| 5:00 – 7:00 | Architecture du POC et résultats de l'expérimentation (bascule PostgreSQL ≈ 2 s sans perte, 0 message perdu) | [05 § 5.3](05-architecture.md#53-architecture-technique-du-poc-sur-kubernetes), [06 § 6.7](06-experimentation.md#67-conclusion--décisions) | 1, 2 |
| 7:00 – 13:00 | **Démonstration en direct** (§ 10.2) | Front dans le navigateur, terminal, Grafana, Jaeger | 3, 5 |
| 13:00 – 17:00 | Audit et remédiation : matrice des risques, 3 horizons, suivi des indicateurs | [08 § 8.2, 8.4, 8.8](08-audit-securite-remediation.md) | 8 |
| 17:00 – 19:00 | Compétences et formation de l'équipe | [03](03-competences-formation.md) | 9 |
| 19:00 – 20:00 | Limites assumées et suite : recette, test d'intrusion, production AKS | [07 § 7.4](07-deploiement-montee-en-charge.md), [09](09-test-intrusion-cahier-des-charges.md) | — |

## 10.2 Démonstration (6 min)

Cluster déployé et vérifié la veille (§ 10.3). Chaque étape a une sortie courte et lisible.

| # | Ce qu'on montre | Commande ou écran | Ce que le jury doit voir |
|---|---|---|---|
| 1 | Le cluster et son découpage | `kubectl get pods -A` | Namespaces `collector`, `identity`, `data`, `messaging`, `backup`, `observability` ; tous les pods prêts |
| 2 | Lancer la charge **dès le début** (elle dure 5 min) | `./load-tests/run-load-test.ps1 -PeakRate 150`, dans un second terminal | Les réplicas de l'HPA, affichés toutes les 15 s |
| 3 | Le parcours métier dans le front, de bout en bout, en TLS | `https://collector.local` : vendeur dans une fenêtre, acheteur dans une fenêtre privée | Connexion Keycloak (PKCE) ; annonce « Conforme » **publiée**, annonce « Coordonnée masquée » **en revue manuelle** ; l'acheteur suit l'article ; le vendeur baisse le prix ; **alerte chez l'acheteur** en quelques secondes |
| 4 | La trace distribuée de ce parcours | Jaeger : service `catalog-api`, opération `PATCH /api/items/{id}/price` | Une seule trace, de la requête HTTP au consommateur Notifications, à travers l'outbox et RabbitMQ |
| 5 | RG-07 : coordonnées masquées détectées | `dotnet test tests/Collector.Catalog.UnitTests --filter "FullyQualifiedName~ContactInfoDetector"` | Corpus d'abus 12/12, aucun faux positif |
| 6 | La sécurité vérifiée sur le cluster | `deploy/audit/run-probes.sh` | 28 contrôles, 0 écart, du point de vue d'un attaquant externe et d'un conteneur compromis |
| 7 | L'élasticité sous charge | Grafana, tableau de bord « Collector.shop – vue d'ensemble », rangées *API* et *Élasticité* ; résultat du test de charge | Réplicas 2 → 5, p95 de quelques millisecondes, 0 erreur |

Si le temps manque, l'étape 5 est sautée (le résultat est dans [08 § 8.5](08-audit-securite-remediation.md)).
Sans navigateur (plan B), l'étape 3 se joue dans le terminal : `deploy/audit/smoke-test.sh` rejoue le même parcours.

## 10.3 Préparation

**La veille** :
1. Démarrer le cluster : `minikube start -p collector-sandbox` (l'option de chiffrement d'etcd est conservée dans
   le profil), puis attendre que tous les pods soient prêts.
2. Redéployer les applications si besoin : `./deploy/k8s/deploy.ps1 -SkipPlatform -KeycloakReplicas 1`.
3. Lancer `smoke-test.sh` et `run-probes.sh`. Les deux doivent finir en code de sortie 0.
4. Préparer le front ([deploy/k8s/README.md](../deploy/k8s/README.md#front-de-démonstration-navigateur)) : fichier
   `hosts`, AC interne importée, `kubectl port-forward -n ingress svc/traefik 443:443`, puis `deploy/k8s/demo-data.sh`
   (comptes `vendeur-demo` et `acheteur-demo`, 6 articles). Le mot de passe ne s'affiche qu'une fois : le noter hors
   de l'écran filmé. Se connecter une fois avec chaque compte pour vérifier.
5. Vérifier que le dernier run de la CI sur `main` est vert. Garder l'onglet *Actions* ouvert.
6. **Enregistrer la vidéo de secours** : la démonstration du § 10.2 en entier, environ 6 min, conservée hors du
   dépôt et sur une clé USB. Faire aussi des captures : run CI vert, onglet *Security*, Grafana pendant la charge,
   trace Jaeger, alertes dans Alertmanager après la sonde de force brute.

**Une heure avant** :
- fermer les autres applications : le bac à sable sature au-delà de 2 Go libres sur l'hôte (incidents D14 et D20) ;
- ouvrir les port-forwards de Traefik (443, pour le front), de Grafana (3000) et de Jaeger (16686), voir [deploy/k8s/README.md](../deploy/k8s/README.md#accéder-aux-services) ;
- lancer une première fois `smoke-test.sh` : la première requête après un démarrage prend environ 1 s
  (ouverture des connexions, [07 § 7.3](07-deploiement-montee-en-charge.md#73-observabilité)) ;
- ne **pas** lancer le test d'écriture au-delà de 40 itérations/s (D20).

## 10.4 Plan B

| Incident | Réponse |
|---|---|
| Nœud Minikube `NotReady`, pods en redémarrage | Passer à la vidéo de secours ; expliquer l'incident D14 (limite du poste, pas de l'application) |
| Test de charge trop lent à monter | Montrer les résultats mesurés ([07 § 7.4](07-deploiement-montee-en-charge.md#74-montée-en-charge-hpa)) et la chronologie de l'HPA |
| Pas de réseau (GitHub inaccessible) | Captures de la CI et de l'onglet *Security* |
| Le front ne s'affiche pas (certificat refusé, nom non résolu) | Vérifier le port-forward 443 et le fichier `hosts` ; sinon jouer l'étape 3 avec `smoke-test.sh` |
| Un script échoue | Lire le message : chaque script s'arrête sur l'écart qu'il a trouvé, c'est aussi une démonstration |

## 10.5 Questions probables

| Question | Réponse courte | Détail |
|---|---|---|
| Pourquoi des microservices pour une petite équipe ? | Charges très différentes, intégrations tierces incertaines, feuille de route temps réel ; garde-fou : pas de service sans contexte métier distinct | [05 § 5.1](05-architecture.md#51-principes-darchitecture) |
| Pourquoi RabbitMQ plutôt que Kafka ? | Routage par topic, acquittements et *dead-letter* suffisent pour la v1 ; Kafka est plus lourd à exploiter | [05 § 5.4](05-architecture.md#54-choix-techniques) |
| La couverture a baissé de 94,8 % à 92,4 % ? | Les anciennes valeurs ne sont pas reproduites par la commande documentée ; mesurées le même jour avec la même commande, les valeurs ont légèrement **augmenté** (92,3 → 92,4 %) | [01 § 1.5](01-indicateurs-qualite.md#15-mesures-effectuées-sur-le-poc) |
| Pourquoi le test d'écriture n'est-il qu'à 40 itérations/s ? | À 100, c'est le nœud du poste qui a cédé, pas l'application ; la charge de référence attend la recette | [07 § 7.4](07-deploiement-montee-en-charge.md#scénario-mixte--écritures-authentifiées-20122026) |
| Le déploiement n'est pas automatique ? | La CI ne peut pas atteindre un Minikube local ; les scripts versionnés font les mêmes vérifications, et le job nocturne de recette est prêt | [02 § 2.6](02-devsecops-cicd.md#26-conformité-de-la-chaîne-au-processus-décrit) |
| Les signatures cosign sont-elles vérifiées par le cluster ? | Pas encore : la politique d'admission contrôle le registre, la vérification de signature est prévue en production avec les images de GHCR | [08 § 8.6](08-audit-securite-remediation.md) (R-09) |
| Des PR Dependabot ne sont pas fusionnées ? | Ce sont des versions majeures : .NET 11 et Npgsql 11 sortent du choix .NET 10 LTS, et coverlet 10 changerait le calcul de la couverture. Les mises à jour correctives, qui portent les correctifs de sécurité, passent automatiquement | [02 § 2.5](02-devsecops-cicd.md#politique-de-mise-à-jour-des-dépendances) |
| Pourquoi peut-on pousser directement sur `test` ? | Pour qu'un développeur essaie une modification sans passer par `main`. Le contrôle de promotion empêche cet essai d'atteindre `prod` : une PR vers `prod` n'est acceptée que si le contenu de `test` est identique à une version de `main` | [02 § 2.1](02-devsecops-cicd.md#modèle-de-branches) |
| Pourquoi un front sans framework ? | C'est un front de démonstration : quelques centaines de lignes, aucune dépendance npm à auditer. Le front cible reste React ; celui-ci applique déjà les protections attendues (PKCE, politique de contenu stricte, Trusted Types) | [05 § 5.3](05-architecture.md#zones-de-confiance-et-contrôles) |
| Où sont les jetons dans le navigateur ? | En `sessionStorage` : limités à l'onglet, effacés à sa fermeture, jamais en `localStorage`. Le vol par XSS est freiné par la politique de contenu et Trusted Types. Pour le front de production, la cible est un *backend for frontend* : les jetons restent côté serveur | [05 § 5.3](05-architecture.md#zones-de-confiance-et-contrôles) |
| Qu'est-ce que l'audit n'a pas vu ? | Ce que ses auteurs ne voient pas : c'est l'objet du test d'intrusion externe | [09](09-test-intrusion-cahier-des-charges.md) |
