# Bac à sable

Manifests et scripts de l'expérimentation des plateformes (Minikube + Calico).
Protocole complet, commandes, résultats et décisions : [docs/06-experimentation.md](../docs/06-experimentation.md).

| Dossier | Expérience |
|---|---|
| `01-tls-ingress/` | E1 — Traefik + cert-manager (TLS, en-têtes de sécurité, rate limiting) |
| `02-postgresql/` | E2 — PostgreSQL 18 haute disponibilité (CloudNativePG), test de bascule |
| `03-rabbitmq/` | E3 — RabbitMQ 3 nœuds, topologie déclarative, permissions minimales |
| `04-network-policies/` | E4 — Isolation réseau du namespace `data` |

Les mots de passe présents dans ces fichiers sont réservés au bac à sable.
