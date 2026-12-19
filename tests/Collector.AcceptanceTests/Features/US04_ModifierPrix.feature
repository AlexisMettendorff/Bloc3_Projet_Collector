# language: fr
Fonctionnalité: US-04 Modifier le prix d'un article
  En tant que vendeur, je veux modifier le prix de mon article,
  afin d'ajuster mon offre au marché.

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
