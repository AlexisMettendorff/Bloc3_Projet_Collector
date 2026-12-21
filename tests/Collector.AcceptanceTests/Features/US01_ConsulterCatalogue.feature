# language: fr
Fonctionnalité: US-01 Consulter le catalogue sans compte
  En tant que visiteur, je veux parcourir les articles en vente sans créer de compte,
  afin de découvrir l'offre avant de décider de m'inscrire.

  Scénario: Un visiteur non authentifié consulte le catalogue
    Étant donné des articles publiés dans le catalogue
    Quand un visiteur non authentifié consulte le catalogue
    Alors il obtient la liste des articles publiés
    Et la réponse est paginée

  Scénario: Seuls les articles publiés sont visibles
    Étant donné un article "Publié" et un article "En revue manuelle"
    Quand un visiteur non authentifié consulte le catalogue
    Alors seul l'article "Publié" apparaît

  Scénario: Filtrer par catégorie
    Étant donné des articles publiés dans les catégories "baskets" et "figurines"
    Quand un visiteur filtre le catalogue sur la catégorie "figurines"
    Alors seuls les articles de la catégorie "figurines" apparaissent

  Scénario: Aucune donnée personnelle du vendeur n'est exposée
    Étant donné un article publié par le vendeur "alice"
    Quand un visiteur consulte le détail de cet article
    Alors il voit le pseudonyme du vendeur "alice"
    Et la réponse ne contient ni l'email ni l'identifiant interne du vendeur
