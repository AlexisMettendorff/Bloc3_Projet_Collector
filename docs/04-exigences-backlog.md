# 4. Exigences fonctionnelles et backlog du POC

> Phase 2 — Développement et déploiement : analyse des exigences

## 4.1 Acteurs

| Acteur | Authentifié | Description |
|---|:---:|---|
| **Visiteur** | Non | Parcourt le catalogue et consulte les articles |
| **Acheteur** (`buyer`) | Oui | Achète, suit des articles, reçoit des notifications et des recommandations |
| **Vendeur** (`seller`) | Oui | Particulier qui met en vente des articles dans une ou plusieurs boutiques. Un acheteur peut aussi être vendeur |
| **Administrateur** (`admin`) | Oui | Back-office : catégories, modération des articles, des vendeurs et du chat |
| **Outil anti-fraude** | Système | Composant externe ou interne (non encore choisi) qui reçoit les changements de prix et signale les anomalies |
| **Prestataire de paiement** | Système | Encaissement par carte bancaire (PSP certifié PCI-DSS) |

## 4.2 Exigences fonctionnelles reformulées

Priorisation **MoSCoW** pour la v1. La dernière colonne indique le périmètre du prototype.

| ID | Domaine | Exigence | Priorité | Version | POC |
|---|---|---|:---:|:---:|:---:|
| EF-01 | Comptes | Le visiteur crée un compte pour acheter ou vendre ; un même compte peut avoir les rôles acheteur et vendeur | Must | v1 | Partiel (comptes Keycloak) |
| EF-02 | Comptes | Le vendeur est identifié comme **vendeur particulier** sur chacune de ses boutiques | Must | v1 | — |
| EF-03 | Catalogue | Le catalogue se parcourt **sans authentification** (recherche, filtres par catégorie) | Must | v1 | ✅ |
| EF-04 | Catalogue | Seul l'administrateur crée les catégories | Must | v1 | Partiel (catégories initialisées) |
| EF-05 | Vente | Le vendeur crée une ou plusieurs boutiques virtuelles | Should | v1 | — |
| EF-06 | Vente | Le vendeur publie un article avec photos, description précise, prix et frais de port | Must | v1 | ✅ |
| EF-07 | Vente | Un article n'est en vente **qu'après contrôle** par Collector, automatisé au maximum ; les cas douteux vont en revue manuelle | Must | v1 | ✅ |
| EF-08 | Vente | Le vendeur modifie le prix d'un article ; chaque variation est **historisée** | Must | v1 | ✅ |
| EF-09 | Notifications | Les acheteurs qui suivent un article sont notifiés de ses changements de prix | Must | v1 | ✅ |
| EF-10 | Anti-fraude | Les changements de prix sont transmis à un composant de détection de fraude **interchangeable** (interne ou acheté) | Must | v1 | ✅ (point d'intégration) |
| EF-11 | Notifications | L'acheteur est notifié de la mise en ligne d'un article correspondant à ses centres d'intérêt ; il choisit les types de notification et le canal (espace personnel, email) | Must | v1 | — |
| EF-12 | Recommandations | L'acheteur authentifié reçoit des recommandations selon ses centres d'intérêt, paramétrables dans son profil | Should | v1 | — |
| EF-13 | Recommandations | Les recommandations tiennent compte du parcours dans le catalogue | Could | **v2** | — |
| EF-14 | Achat | Le paiement s'effectue uniquement sur la plateforme, par carte bancaire ; Collector prélève une **commission de 5 %** | Must | v1 | Partiel (calcul du net vendeur) |
| EF-15 | Espace personnel | L'utilisateur suit ses achats et ventes en cours, son historique et ses notifications, et note l'autre partie après une transaction | Must | v1 | — |
| EF-16 | Chat | Un chat permet d'échanger entre acheteur et vendeur ; il **bloque l'échange de coordonnées** (email, téléphone) ; l'administrateur peut modérer | Must | v1 | — |
| EF-17 | Back-office | L'administrateur supprime les articles ou les vendeurs qui ne respectent pas la charte | Must | v1 | — |
| EF-18 | Publicité | Les publicités ciblées sur des sites partenaires sont générées automatiquement | Could | v1+ | — |
| EF-19 | Évolutivité | L'architecture permet d'ajouter rapidement des fonctionnalités (enchères, ventes en live, bot avant-vente, analyse des ventes) | Must | v1 | ✅ (architecture événementielle) |

Exigences non fonctionnelles principales : sécurité (paiement, RGPD), internationalisation, accessibilité (RGAA), performance et disponibilité. Elles sont traduites en indicateurs dans [01-indicateurs-qualite.md](01-indicateurs-qualite.md).

## 4.3 Fonctionnalité retenue pour le POC

### Epic « Mettre un article en vente et suivre son prix »

**Pourquoi cette fonctionnalité** :

- **Valeur métier** : c'est le cœur de la marketplace. Sans articles publiés, pas de vente et pas de commission.
- **Exigences explicites de la direction** : contrôle automatisé avant mise en ligne (EF-07), collecte des variations de prix (EF-08), information des acheteurs intéressés (EF-09) et du composant anti-fraude (EF-10).
- **Points clés de l'architecture couverts** (critère 2 de la grille) : découpage en services (Catalog, Notifications), communication asynchrone par messages (un événement, plusieurs consommateurs), authentification et autorisation par rôle (Keycloak), persistance (PostgreSQL), parcours public sans authentification.

### Règles de gestion

| ID | Règle |
|---|---|
| RG-01 | Titre : 5 à 100 caractères |
| RG-02 | Description : 30 à 2 000 caractères |
| RG-03 | Prix : supérieur à 0 et au plus 50 000 €, deux décimales maximum |
| RG-04 | Frais de port : 0 à 100 € |
| RG-05 | 1 à 10 photos par article |
| RG-06 | La catégorie doit exister (catégories créées par l'administrateur uniquement) |
| RG-07 | Le titre et la description ne doivent contenir **ni email, ni numéro de téléphone, ni lien externe** (interdiction des transactions hors plateforme). Une coordonnée **en clair** entraîne le refus ; une coordonnée **masquée** (« arobase », chiffres espacés, nombre en lettres, pseudonyme `@…`, lien raccourci), repérée par heuristique, envoie l'article en **revue manuelle**. Cette distinction a été ajoutée après l'audit ([08](08-audit-securite-remediation.md), action R-02) |
| RG-08 | Chaque catégorie a un **prix plafond** de revue : au-delà, l'article part en revue manuelle (le segment de Collector exclut le luxe ; un prix très élevé est suspect). La règle s'applique aussi à un changement de prix d'un article publié |
| RG-09 | Le montant net du vendeur est égal au prix moins la commission de 5 %, arrondi au centime |
| RG-10 | Seul le vendeur propriétaire modifie le prix d'un article, et seulement si l'article est publié ou en revue manuelle |
| RG-11 | Chaque changement de prix est historisé (ancien prix, nouveau prix, date) et publié sous forme d'événement `ItemPriceChanged` |
| RG-12 | Le catalogue public n'affiche **jamais** de données personnelles du vendeur, seulement son pseudonyme |

### Cycle de vie d'un article

```mermaid
stateDiagram-v2
    [*] --> EnContrôle : le vendeur soumet l'article
    EnContrôle --> Publié : contrôle automatique OK
    EnContrôle --> Refusé : coordonnée en clair (RG-07)
    EnContrôle --> RevueManuelle : coordonnée masquée (RG-07) ou prix > plafond (RG-08)
    RevueManuelle --> Publié : validation admin (hors POC)
    RevueManuelle --> Refusé : refus admin (hors POC)
    Publié --> Publié : changement de prix (RG-11)
    Publié --> RevueManuelle : nouveau prix > plafond (RG-08)
    Refusé --> [*]
```

## 4.4 User stories et critères d'acceptation

Les critères d'acceptation sont rédigés en **Gherkin** (langue française). Ils deviennent tels quels les tests d'acceptation automatisés (Reqnroll), exécutés dans la pipeline : c'est l'indicateur 1 (100 % des critères au vert).

Estimation en points (suite de Fibonacci).

| ID | User story | Priorité | Points |
|---|---|:---:|:---:|
| US-01 | Consulter le catalogue sans compte | Must | 3 |
| US-02 | Mettre un article en vente | Must | 5 |
| US-03 | Contrôle automatique de l'article | Must | 5 |
| US-04 | Modifier le prix d'un article | Must | 3 |
| US-05 | Suivre un article | Should | 2 |
| US-06 | Être notifié d'un changement de prix | Should | 5 |
| US-07 | Transmettre les changements de prix à l'anti-fraude | Should | 3 |

---

### US-01 — Consulter le catalogue sans compte

> **En tant que** visiteur, **je veux** parcourir les articles en vente, sans créer de compte,
> **afin de** découvrir l'offre avant de décider de m'inscrire.

```gherkin
# language: fr
Fonctionnalité: Consulter le catalogue

  Scénario: Un visiteur non authentifié consulte le catalogue
    Étant donné des articles publiés dans le catalogue
    Quand un visiteur non authentifié consulte le catalogue
    Alors il obtient la liste des articles publiés
    Et la réponse est paginée

  Scénario: Seuls les articles publiés sont visibles
    Étant donné un article "Publié" et un article "En revue manuelle"
    Quand un visiteur consulte le catalogue
    Alors seul l'article "Publié" apparaît

  Scénario: Filtrer par catégorie
    Étant donné des articles publiés dans les catégories "Baskets" et "Figurines"
    Quand un visiteur filtre le catalogue sur la catégorie "Figurines"
    Alors seuls les articles de la catégorie "Figurines" apparaissent

  Scénario: Aucune donnée personnelle du vendeur n'est exposée
    Quand un visiteur consulte le détail d'un article publié
    Alors il voit le pseudonyme du vendeur
    Et la réponse ne contient ni l'email ni l'identifiant interne du vendeur
```

### US-02 — Mettre un article en vente

> **En tant que** vendeur, **je veux** publier un article avec ses photos, sa description, son prix et ses frais de port,
> **afin de** le proposer à la vente aux collectionneurs.

```gherkin
# language: fr
Fonctionnalité: Mettre un article en vente

  Scénario: Un vendeur soumet un article valide
    Étant donné un utilisateur authentifié avec le rôle "seller"
    Quand il soumet un article valide au prix de 120,00 € avec 8,50 € de frais de port
    Alors l'article est créé
    Et le montant net vendeur affiché est de 114,00 €

  Scénario: Un visiteur non authentifié ne peut pas vendre
    Étant donné un visiteur non authentifié
    Quand il soumet un article
    Alors la requête est refusée avec le code 401

  Scénario: Un acheteur sans rôle vendeur ne peut pas vendre
    Étant donné un utilisateur authentifié avec le seul rôle "buyer"
    Quand il soumet un article
    Alors la requête est refusée avec le code 403

  Plan du scénario: Un article incomplet ou incohérent est rejeté
    Étant donné un utilisateur authentifié avec le rôle "seller"
    Quand il soumet un article dont <champ> vaut <valeur>
    Alors la requête est refusée avec le code 400
    Et le message d'erreur concerne le champ <champ>

    Exemples:
      | champ          | valeur                 |
      | titre          | "Abc"                  |
      | description    | "Trop courte"          |
      | prix           | 0                      |
      | prix           | 60000                  |
      | frais de port  | -1                     |
      | photos         | aucune                 |
      | catégorie      | "Catégorie inexistante" |
```

### US-03 — Contrôle automatique de l'article

> **En tant que** Collector, **je veux** contrôler automatiquement chaque article soumis,
> **afin de** garantir la qualité du catalogue sans intervention humaine dans la majorité des cas.

```gherkin
# language: fr
Fonctionnalité: Contrôle automatique des articles

  Scénario: Un article conforme est publié automatiquement
    Quand un vendeur soumet un article conforme
    Alors l'article a le statut "Publié"
    Et il apparaît dans le catalogue public

  Plan du scénario: Un article contenant des coordonnées est refusé
    Quand un vendeur soumet un article dont la description contient <coordonnée>
    Alors l'article a le statut "Refusé"
    Et le motif de refus indique "coordonnées interdites"
    Et il n'apparaît pas dans le catalogue public

    Exemples:
      | coordonnée                  |
      | "contact: jean@mail.fr"     |
      | "appelez le 06 12 34 56 78" |
      | "voir sur www.autre-site.fr" |

  # Ajouté après l'audit de sécurité (docs/08, constat A-02)
  Plan du scénario: Un article contenant des coordonnées masquées part en revue manuelle
    Quand un vendeur soumet un article dont la description contient <coordonnée masquée>
    Alors l'article a le statut "En revue manuelle"
    Et il n'apparaît pas dans le catalogue public

    Exemples:
      | coordonnée masquée                       |
      | "écrivez à jean arobase gmail point com" |
      | "appelez le 0 6 1 2 3 4 5 6 7 8"         |
      | "retrouvez-moi sur insta : @jean_collec" |

  Scénario: Un prix au-dessus du plafond de la catégorie déclenche une revue manuelle
    Étant donné la catégorie "Posters" avec un prix plafond de 2 000 €
    Quand un vendeur soumet un poster au prix de 15 000 €
    Alors l'article a le statut "En revue manuelle"
    Et il n'apparaît pas dans le catalogue public
```

### US-04 — Modifier le prix d'un article

> **En tant que** vendeur, **je veux** modifier le prix de mon article,
> **afin d'**ajuster mon offre au marché.

```gherkin
# language: fr
Fonctionnalité: Modifier le prix d'un article

  Scénario: Le vendeur propriétaire baisse son prix
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand "alice" modifie le prix à 95,00 €
    Alors le prix de l'article est de 95,00 €
    Et l'historique des prix contient le passage de 120,00 € à 95,00 €
    Et un événement "ItemPriceChanged" est émis avec l'ancien et le nouveau prix

  Scénario: Un autre vendeur ne peut pas modifier le prix
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand le vendeur "bob" modifie le prix de cet article
    Alors la requête est refusée avec le code 403
    Et le prix de l'article est inchangé
    Et aucun événement n'est émis

  Scénario: Un nouveau prix invalide est rejeté
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand "alice" modifie le prix à 0 €
    Alors la requête est refusée avec le code 400

  Scénario: Le prix d'un article refusé ne peut pas être modifié
    Étant donné un article "Refusé" appartenant au vendeur "alice"
    Quand "alice" modifie le prix
    Alors la requête est refusée avec le code 409

  Scénario: Une hausse au-delà du plafond renvoie l'article en revue manuelle
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand "alice" modifie le prix à 9 000,00 €
    Alors l'article a le statut "En revue manuelle"
    Et il n'apparaît pas dans le catalogue public
```

« Émis » signifie que l'événement est écrit dans l'*outbox*, dans la même transaction que le nouveau prix ; sa publication sur RabbitMQ est asynchrone (voir [05-architecture.md](05-architecture.md), §5.5) et vérifiée par les scénarios des US-06 et US-07.

Le dernier scénario a été ajouté pendant le développement : sans lui, un vendeur pouvait **contourner le contrôle automatique** en publiant un article à bas prix, puis en augmentant fortement son prix.

### US-05 — Suivre un article

> **En tant qu'**acheteur, **je veux** suivre un article qui m'intéresse,
> **afin d'**être informé de ses évolutions.

```gherkin
# language: fr
Fonctionnalité: Suivre un article

  Contexte:
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"

  Scénario: Un acheteur suit un article publié
    Quand "claire" suit l'article
    Alors l'article figure dans la liste des articles suivis par "claire"
    Et l'article ne figure pas dans la liste des articles suivis par "david"

  Scénario: Un acheteur arrête de suivre un article
    Étant donné que l'article est suivi par "claire"
    Quand "claire" ne suit plus l'article
    Alors l'article ne figure pas dans la liste des articles suivis par "claire"

  Scénario: Suivre un article nécessite d'être authentifié
    Étant donné un visiteur non authentifié
    Quand il suit l'article
    Alors la requête est refusée avec le code 401

  Scénario: Suivre un article est réservé aux acheteurs
    Quand "bob" suit l'article
    Alors la requête est refusée avec le code 403
```

Suivre un article est idempotent (le suivre deux fois ne crée pas de doublon) et limité à 200 articles par acheteur, pour éviter les abus. Le service Notifications ne vérifie pas l'existence de l'article auprès de Catalog. Ce serait un appel synchrone entre services, donc un couplage. Suivre un identifiant inconnu est simplement sans effet.

### US-06 — Être notifié d'un changement de prix

> **En tant qu'**acheteur, **je veux** être notifié quand le prix d'un article que je suis change,
> **afin de** saisir une opportunité d'achat.

```gherkin
# language: fr
Fonctionnalité: Notification de changement de prix

  Contexte:
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"

  Scénario: Les acheteurs qui suivent l'article sont notifiés
    Étant donné que l'article est suivi par "claire" et "david"
    Quand "alice" modifie le prix à 95,00 €
    Alors "claire" et "david" reçoivent une notification indiquant le passage de 120,00 € à 95,00 €

  Scénario: Un acheteur qui ne suit pas l'article n'est pas notifié
    Étant donné que l'article est suivi par "claire"
    Quand "alice" modifie le prix à 95,00 €
    Alors "claire" reçoit une notification indiquant le passage de 120,00 € à 95,00 €
    Mais "emma" ne reçoit aucune notification

  Scénario: Un événement reçu deux fois ne produit qu'une notification
    Étant donné que l'article est suivi par "claire"
    Et que "alice" a modifié le prix à 95,00 €
    Quand le même événement est reçu une seconde fois
    Alors "claire" n'a reçu qu'une seule notification
```

Ces scénarios traversent toute la chaîne réelle : API Catalog → *outbox* → RabbitMQ → consommateur Notifications → API Notifications. Le vendeur qui suit son propre article n'est pas notifié de ses propres changements.

### US-07 — Transmettre les changements de prix à l'anti-fraude

> **En tant que** responsable de la plateforme, **je veux** que chaque changement de prix soit transmis au composant de détection de fraude,
> **afin de** repérer les anomalies (prix trop élevé, vendeur suspect), que l'outil soit développé en interne ou acheté.

```gherkin
# language: fr
Fonctionnalité: Transmission des changements de prix à l'anti-fraude

  Scénario: Le composant anti-fraude reçoit chaque changement de prix
    Étant donné un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand "alice" modifie le prix à 95,00 €
    Alors le composant anti-fraude reçoit l'événement sur sa propre file
    Et l'événement contient l'article, le vendeur, l'ancien et le nouveau prix et la date

  Scénario: Une panne de l'anti-fraude n'empêche pas la modification du prix
    Étant donné que le composant anti-fraude est indisponible
    Et un article publié au prix de 120,00 € appartenant au vendeur "alice"
    Quand "alice" modifie le prix à 95,00 €
    Alors le prix de l'article est de 95,00 €
    Et l'événement reste en attente dans la file de l'anti-fraude jusqu'à son retour
```

Le composant anti-fraude n'existe pas encore (développé en interne ou acheté). Il est représenté par sa file durable `fraud.item-price-changed` et par son compte RabbitMQ, qui ne peut lire que cette file. Les tests lisent l'événement avec ce compte.

## 4.5 Contrat d'API (services Catalog et Notifications)

| Service | Méthode | Route | Rôle requis | US |
|---|---|---|---|---|
| Catalog | `GET` | `/api/items?category={slug}&page={n}&pageSize={n}` | Aucun | US-01 |
| Catalog | `GET` | `/api/items/{id}` | Aucun | US-01 |
| Catalog | `GET` | `/api/categories` | Aucun | US-01 |
| Catalog | `POST` | `/api/items` | `seller` | US-02, US-03 |
| Catalog | `PATCH` | `/api/items/{id}/price` | `seller` (propriétaire) | US-04 |
| Catalog | `GET` | `/api/items/{id}/price-history` | `seller` (propriétaire) | US-04 |
| Notifications | `PUT` / `DELETE` | `/api/subscriptions/items/{id}` | `buyer` | US-05 |
| Notifications | `GET` | `/api/me/subscriptions` | `buyer` | US-05 |
| Notifications | `GET` | `/api/me/notifications?page={n}&pageSize={n}` | `buyer` | US-06 |

Les abonnements appartiennent au service Notifications : suivre un article est une préférence de notification, au même titre que les centres d'intérêt (EF-11).

Les erreurs suivent le format **Problem Details (RFC 9457)**.

## 4.6 Hors périmètre du POC

Paiement et commandes (le calcul de la commission est implémenté, l'encaissement ne l'est pas), boutiques multiples, chat, recommandations, back-office de revue manuelle, upload des photos (le POC reçoit des URL ; cible : stockage objet avec antivirus), front-end web, envoi d'emails.

## 4.7 Traçabilité

| US | Règles | Tests d'acceptation | Tests unitaires principaux |
|---|---|---|---|
| US-01 | RG-12 | [`US01_ConsulterCatalogue.feature`](../tests/Collector.AcceptanceTests/Features/US01_ConsulterCatalogue.feature) (4 scénarios) | — |
| US-02 | RG-01 à RG-06, RG-09 | [`US02_MettreEnVente.feature`](../tests/Collector.AcceptanceTests/Features/US02_MettreEnVente.feature) (10) | `CreateItemValidatorTests`, `CommissionTests` |
| US-03 | RG-07, RG-08 | [`US03_ControleAutomatique.feature`](../tests/Collector.AcceptanceTests/Features/US03_ControleAutomatique.feature) (8) | `ContactInfoDetectorTests`, `ItemTests` |
| US-04 | RG-03, RG-08, RG-10, RG-11 | [`US04_ModifierPrix.feature`](../tests/Collector.AcceptanceTests/Features/US04_ModifierPrix.feature) (5) | `ItemTests` (transitions, historique, événement) |
| US-05 | — | [`US05_SuivreArticle.feature`](../tests/Collector.AcceptanceTests/Features/US05_SuivreArticle.feature) (4) | `SubscriptionsApiTests` (intégration : idempotence, limite, rôles) |
| US-06 | RG-11 | [`US06_NotificationPrix.feature`](../tests/Collector.AcceptanceTests/Features/US06_NotificationPrix.feature) (3) | `PriceChangedConsumerTests` (intégration : idempotence, *dead-letter*, compatibilité de schéma) |
| US-07 | RG-11 | [`US07_TransmissionAntiFraude.feature`](../tests/Collector.AcceptanceTests/Features/US07_TransmissionAntiFraude.feature) (2) | `OutboxPublishingTests` (intégration : publication, broker indisponible, droits AMQP) |

Les tests d'acceptation sont exécutés de bout en bout contre les deux services, PostgreSQL et RabbitMQ réels : **36 scénarios** au total (33 au départ, plus 3 issus de l'audit de sécurité).
