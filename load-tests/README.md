# Tests de charge

Scénarios **k6** versionnés avec des seuils *pass/fail* : le test échoue si les objectifs de l'indicateur 4
([docs/01-indicateurs-qualite.md](../docs/01-indicateurs-qualite.md)) ne sont pas tenus.

| Fichier | Rôle |
|---|---|
| `k6/catalog-browse.js` | Navigation anonyme dans le catalogue (US-01) : liste filtrée par catégorie, puis fiche d'un article sur deux. Débit croissant jusqu'à `PEAK_RATE` req/s, palier de 3 min, redescente |
| `k6/catalog-mixed.js` | Scénario mixte de l'indicateur 4 : 80 % de lectures, 20 % d'écritures authentifiées (création d'article, baisse de prix). Connexion des vendeurs par Authorization Code + PKCE, jetons rafraîchis pendant le test |
| `run-write-test.sh` | Crée des vendeurs temporaires, lance le scénario mixte, suit l'HPA et l'outbox, vérifie qu'un événement est publié par changement de prix, puis supprime vendeurs, articles et namespace de test |
| `k8s/k6-runner.yaml` | Namespace `load-testing` et ouverture réseau temporaire vers `catalog-api` |
| `k8s/k6-job.yaml` | Job k6 (non-root, système de fichiers en lecture seule) |
| `run-load-test.ps1` | Lance le Job, affiche l'HPA toutes les 15 s, imprime le rapport k6, puis supprime le namespace de test |

```powershell
./load-tests/run-load-test.ps1 -PeakRate 150    # lecture seule
```

```bash
load-tests/run-write-test.sh 40                 # mixte (bash) ; au-delà, le bac à sable sature (docs/07, D20)
```

k6 tourne **dans le cluster**, contre le Service : la mesure porte sur l'application et son élasticité, sans le
port-forward de la machine hôte comme goulot, et sans la limitation de débit de Traefik (50 req/s par IP source),
qui serait sinon la seule chose mesurée. Résultats : [docs/07-deploiement-montee-en-charge.md](../docs/07-deploiement-montee-en-charge.md).
