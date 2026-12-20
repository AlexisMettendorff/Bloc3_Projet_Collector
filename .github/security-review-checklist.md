Revue trimestrielle de la sécurité (action R-13 de [docs/08](../docs/08-audit-securite-remediation.md)).
Responsable : security champion, avec le lead dev. Durée visée : une demi-journée. Cocher chaque point et
noter en commentaire ce qui a été constaté. Un constat nouveau rejoint le plan de docs/08 avec sa cotation
(vraisemblance × impact).

### 1. Le système est-il toujours dans l'état cible ?
- [ ] Sondes nocturnes de la recette : toutes vertes depuis la dernière revue (sinon, chaque écart a une action)
- [ ] `deploy/audit/run-probes.sh` relancé : 0 écart
- [ ] `deploy/audit/smoke-test.sh --failover` : 0 erreur
- [ ] Test de restauration mensuel fait les 3 derniers mois (`restore-test.sh`), RPO et RTO dans la cible

### 2. Vulnérabilités et dépendances
- [ ] Scans nocturnes (NuGet, images) : aucune vulnérabilité critique ou haute corrigeable ouverte
- [ ] CVE déclarées non exploitables dans `deploy/keycloak/keycloak.openvex.json` : justification toujours vraie ? Correctif publié ?
- [ ] Exceptions de `.trivyignore.yaml` : chacune toujours justifiée
- [ ] Pull requests Dependabot : aucune en attente depuis plus de 2 semaines

### 3. Accès et secrets
- [ ] Comptes administrateurs Keycloak (realm `master`) : liste à jour, aucun compte inutilisé
- [ ] Rotation des mots de passe applicatifs (`deploy/k8s/rotate-credentials.sh`, PostgreSQL et RabbitMQ)
- [ ] Accès au cluster et aux secrets GitHub : liste des personnes revue, départs retirés
- [ ] Alertes de sécurité reçues ce trimestre (Alertmanager) : chacune a été traitée

### 4. Le plan lui-même
- [ ] Risques résiduels acceptés (docs/08) : toujours acceptables ? Un risque a-t-il changé de cotation ?
- [ ] Actions du plan en retard : nouvelle date ou nouveau responsable
- [ ] Test d'intrusion externe : date du dernier, constats ouverts, date du prochain (docs/09)
- [ ] Tableau « Suivi » de docs/08 mis à jour avec les mesures du trimestre
