# language: fr
Fonctionnalité: US-07 Transmettre les changements de prix à l'anti-fraude
  En tant que responsable de la plateforme, je veux que chaque changement de prix soit transmis
  au composant de détection de fraude, afin de repérer les anomalies.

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
