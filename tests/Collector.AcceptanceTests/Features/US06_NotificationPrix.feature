# language: fr
Fonctionnalité: US-06 Être notifié d'un changement de prix
  En tant qu'acheteur, je veux être notifié quand le prix d'un article que je suis change,
  afin de saisir une opportunité d'achat.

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
