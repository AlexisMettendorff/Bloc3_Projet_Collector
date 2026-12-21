# language: fr
Fonctionnalité: US-05 Suivre un article
  En tant qu'acheteur, je veux suivre un article qui m'intéresse,
  afin d'être informé de ses évolutions.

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
