# language: fr
Fonctionnalité: US-02 Mettre un article en vente
  En tant que vendeur, je veux publier un article avec ses photos, sa description, son prix et ses frais de port,
  afin de le proposer à la vente aux collectionneurs.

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
      | champ         | valeur                  |
      | titre         | "Abc"                   |
      | description   | "Trop courte"           |
      | prix          | 0                       |
      | prix          | 60000                   |
      | frais de port | -1                      |
      | photos        | aucune                  |
      | catégorie     | "Catégorie inexistante" |
