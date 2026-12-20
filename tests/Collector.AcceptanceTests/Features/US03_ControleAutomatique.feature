# language: fr
Fonctionnalité: US-03 Contrôle automatique des articles
  En tant que Collector, je veux contrôler automatiquement chaque article soumis,
  afin de garantir la qualité du catalogue sans intervention humaine dans la majorité des cas.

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
      | coordonnée                   |
      | "contact: jean@mail.fr"      |
      | "appelez le 06 12 34 56 78"  |
      | "voir sur www.autre-site.fr" |

  Plan du scénario: Un article contenant des coordonnées masquées part en revue manuelle
    Quand un vendeur soumet un article dont la description contient <coordonnée masquée>
    Alors l'article a le statut "En revue manuelle"
    Et il n'apparaît pas dans le catalogue public

    Exemples:
      | coordonnée masquée                        |
      | "écrivez à jean arobase gmail point com"  |
      | "appelez le 0 6 1 2 3 4 5 6 7 8"          |
      | "retrouvez-moi sur insta : @jean_collec"  |

  Scénario: Un prix au-dessus du plafond de la catégorie déclenche une revue manuelle
    Étant donné la catégorie "posters" avec un prix plafond de 2 000 €
    Quand un vendeur soumet un poster au prix de 15 000 €
    Alors l'article a le statut "En revue manuelle"
    Et il n'apparaît pas dans le catalogue public
