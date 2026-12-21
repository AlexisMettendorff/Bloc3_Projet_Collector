# 9. Cahier des charges du test d'intrusion externe

> Phase 3 — Critère 8 de la grille, action **R-13** du plan de remédiation ([08](08-audit-securite-remediation.md)).
> Destinataires : prestataires consultés, et direction de Collector.shop pour la validation du budget.
> Version du 20/12/2026, à envoyer avec la demande de devis.

## 9.1 Contexte et objectif

Collector.shop est une place de marché d'objets de collection entre particuliers. Le site se rémunère par une
commission de 5 % sur chaque vente. Avant l'ouverture au public, l'équipe a mené son propre audit de sécurité :
13 constats, dont 2 critiques, tous traités ; un 14e, moyen, relevé depuis par l'analyse statique, est planifié ([08](08-audit-securite-remediation.md)). Cet audit a été réalisé par
les personnes qui ont construit le système, il a donc leurs angles morts. Les deux constats critiques en sont
l'illustration : aucun outil automatique ne les avait vus.

**Objectif du test** : obtenir un regard indépendant sur ce qu'un attaquant peut obtenir, avant que de vrais
utilisateurs, de vraies données personnelles et de vrais paiements soient en jeu. Le prestataire doit
**chercher ce que nous n'avons pas vu**, pas refaire notre audit. Ce dernier lui est fourni pour qu'il ne passe
pas de temps sur des constats connus.

## 9.2 Système à tester

| Composant | Technologie | Exposition |
|---|---|---|
| API Catalog (articles, prix) et API Notifications (abonnements, alertes de prix) | .NET 10, ASP.NET Core Minimal APIs | Publiques, via l'Ingress, jetons JWT |
| Fournisseur d'identité | Keycloak 26 (OIDC, Authorization Code + PKCE) | Publiques : connexion et inscription du realm `collector` ; console d'administration non exposée |
| Ingress | Traefik 3 (TLS ≥ 1.2, limitation de débit) | Point d'entrée unique |
| Données et messagerie | PostgreSQL 18 (CloudNativePG), RabbitMQ 4 | Internes au cluster, chiffrées (TLS vérifié) |
| Plateforme | Kubernetes, NetworkPolicies, politique d'admission des images | Interne |
| Chaîne de livraison | GitHub Actions (images signées, analyses de sécurité) | Dépôt GitHub |

Architecture détaillée : [05](05-architecture.md). Déploiement et mesures de sécurité : [07](07-deploiement-montee-en-charge.md).

## 9.3 Périmètre

**Inclus**, par ordre de priorité :

1. **Logique métier et contrôle d'accès** : agir sur l'article d'un autre vendeur, modifier un prix sans en être
   propriétaire, lire les notifications d'un autre acheteur, élever son rôle (acheteur → vendeur, utilisateur →
   administrateur). C'est là que se trouvent les risques propres au site, ceux qu'aucun scanner ne connaît.
2. **Contournement de la règle RG-07** : publier des coordonnées personnelles (téléphone, email, lien externe)
   dans une annonce malgré le détecteur, pour conclure la vente hors du site et éviter la commission. Le corpus
   de nos 12 tentatives est fourni ; on attend des variantes nouvelles.
3. **Authentification et sessions** (Keycloak, realm `collector`) : inscription, connexion, réinitialisation,
   jetons (signature, audience, durée, révocation), redirections, résistance à la force brute.
4. **API** selon l'OWASP API Security Top 10 (2023) : validation des entrées, exposition excessive de données,
   limitation de débit (par IP et par utilisateur), gestion des erreurs.
5. **Scénario « pod compromis »** : depuis un conteneur placé dans le namespace des API (fourni par l'équipe),
   jusqu'où l'attaquant peut-il aller ? Bases de données, broker, Keycloak, secrets, API Kubernetes, Internet.
6. **Configuration de la chaîne de livraison** (revue, sans attaque) : workflows GitHub Actions, permissions,
   gestion des secrets.

**Exclus** :
- déni de service et tests de charge (déjà mesurés par l'équipe, voir [07 § 7.4](07-deploiement-montee-en-charge.md)) ;
- ingénierie sociale, intrusion physique ;
- infrastructure du fournisseur cloud et services Office 365 ;
- paiement et chat : absents de cette version. Ils feront l'objet du test de la release suivante, comme prévu en
  [03](03-competences-formation.md) (un test par release majeure).

## 9.4 Conditions du test

| Sujet | Disposition |
|---|---|
| Approche | **Boîte grise** : comptes de test, documentation d'architecture, rapport d'audit interne et accès en lecture au code source |
| Environnement | **Recette uniquement**, identique à la production, avec des données fictives. Jamais la production |
| Comptes fournis | 2 vendeurs et 2 acheteurs dans le realm `collector`, créés pour le test et supprimés après. Aucun compte administrateur : en obtenir un fait partie du test |
| Fenêtre | Jours ouvrés, 9 h – 18 h ; adresses IP sources communiquées à l'avance |
| Arrêt d'urgence | Contact technique joignable pendant toute la fenêtre (lead dev, suppléant : security champion). Arrêt immédiat sur demande |
| Découverte critique | Signalée **sous 24 h**, sans attendre le rapport, pour une correction immédiate |
| Données | Preuve minimale : pas d'extraction massive. Toute donnée obtenue est détruite à la fin de la mission |
| Détection | L'équipe ne coupe pas ses alertes (Alertmanager). Le rapport indique quelles actions ont été détectées : c'est aussi un test de notre détection (R-08) |

## 9.5 Référentiels et livrables

Référentiels attendus : **OWASP WSTG** (méthode), **OWASP ASVS 5.0 niveau 2** (exigences de vérification),
OWASP API Security Top 10, et matrice MITRE ATT&CK *Containers* pour le scénario « pod compromis ».

Livrables :
1. **Rapport** :
   - une synthèse pour la direction (deux pages) ;
   - le détail technique de chaque constat : preuve, score CVSS 4.0, exploitabilité réelle, recommandation.
2. **Restitution orale** à l'équipe : lead dev, développeurs et security champion.
3. **Contre-test** des corrections, inclus dans la prestation, dans les 2 mois qui suivent le rapport.

## 9.6 Choix du prestataire

- **Qualification PASSI** de l'ANSSI, ou références équivalentes sur des applications web et Kubernetes.
- Expérience vérifiable de Keycloak ou d'OIDC, et d'au moins une place de marché ou un site de paiement.
- Auditeurs nommés dans la proposition, et non remplaçables sans accord.
- Indépendance : aucune participation à la conception ou au développement de Collector.shop.

La comparaison des devis porte d'abord sur la méthode proposée pour les points 1 et 2 du périmètre (logique
métier), ensuite sur le prix.

## 9.7 Calendrier

| Étape | Date |
|---|---|
| Envoi du cahier des charges à 3 prestataires | Sprint 3 (janvier 2027) |
| Choix du prestataire, convention signée (autorisation écrite de test) | Fin janvier 2027 |
| Test (5 jours de test, 2 jours de rapport, durée indicative) | À partir du **15 février 2027** (jalon R-13 de [08](08-audit-securite-remediation.md)) |
| Restitution, puis corrections intégrées au plan de remédiation avec la même cotation | Sous 2 semaines après le rapport |
| Contre-test | Avant l'ouverture au public |

L'ouverture au public est **conditionnée** à l'absence de constat critique ou élevé ouvert après le contre-test.
C'est la même règle que pour l'audit interne.
