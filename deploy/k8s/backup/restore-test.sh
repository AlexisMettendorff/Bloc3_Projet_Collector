#!/usr/bin/env bash
# Test de restauration chronométré des sauvegardes PostgreSQL (action R-04, docs/08), à exécuter chaque mois.
#
#   RPO mesuré : des marqueurs horodatés sont écrits toutes les 5 s dans le cluster "pg" (base postgres, table
#                restore_marker), puis la restauration démarre aussitôt. Perte de données = écart entre le dernier
#                marqueur écrit et le dernier marqueur présent dans le cluster restauré.
#   RTO mesuré : du lancement de la restauration au cluster restauré prêt et vérifié (nombre d'articles identique).
#
# Usage (bash ou Git Bash, depuis la racine du dépôt) : deploy/k8s/backup/restore-test.sh
# Cibles : RPO < 5 min, RTO < 1 h.
set -euo pipefail

KUBECTL=${KUBECTL:-kubectl}
HERE=$(cd "$(dirname "$0")" && pwd)
MANIFEST=$HERE/restore-test-cluster.yaml
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; MANIFEST=$(cygpath -w "$MANIFEST"); fi
MARKERS=${MARKERS:-18}   # 18 marqueurs x 5 s = 90 s d'écritures

k() { "$KUBECTL" "$@"; }
psql_in() { # $1 = cluster, $2 = base, $3 = requête ; sortie brute sans en-tête
  local pod; pod=$(k get pod -n data -l "cnpg.io/cluster=$1,cnpg.io/instanceRole=primary" -o jsonpath='{.items[0].metadata.name}')
  k exec -n data "$pod" -c postgres -- psql -d "$2" -Atq -c "$3" | tr -d '\r'
}
cleanup() { k delete -f "$MANIFEST" --ignore-not-found --wait=false >/dev/null 2>&1 || true; }
trap cleanup EXIT

echo "== Préalables"
k get backup.postgresql.cnpg.io -n data -o custom-columns=SAUVEGARDE:.metadata.name,PHASE:.status.phase,FIN:.status.stoppedAt --no-headers | tail -3
k get cluster.postgresql.cnpg.io pg -n data -o jsonpath='{range .status.conditions[?(@.type=="ContinuousArchiving")]}archivage continu : {.status} ({.message}){"\n"}{end}'

echo "== Écriture de $MARKERS marqueurs (un toutes les 5 s)"
psql_in pg postgres "create table if not exists restore_marker (id bigserial primary key, written_at timestamptz not null default clock_timestamp())" >/dev/null
for _ in $(seq "$MARKERS"); do psql_in pg postgres "insert into restore_marker default values" >/dev/null; sleep 5; done
last_written=$(psql_in pg postgres "select max(written_at) from restore_marker")
items_source=$(psql_in pg catalog "select count(*) from items")
echo "dernier marqueur écrit : $last_written ; articles dans la source : $items_source"

echo "== Restauration (sauvegarde de base + WAL archivés)"
start=$(date +%s)
k apply -f "$MANIFEST" >/dev/null
k wait cluster.postgresql.cnpg.io/pg-restore-test -n data --for=condition=Ready --timeout=1800s >/dev/null
last_restored=$(psql_in pg-restore-test postgres "select max(written_at) from restore_marker")
items_restored=$(psql_in pg-restore-test catalog "select count(*) from items")
rto=$(( $(date +%s) - start ))
rpo=$(psql_in pg postgres "select extract(epoch from (timestamptz '$last_written' - timestamptz '$last_restored'))::int")

echo
echo "dernier marqueur restauré : $last_restored ; articles restaurés : $items_restored"
echo "RPO mesuré : ${rpo} s (cible < 300 s)"
echo "RTO mesuré : ${rto} s (cible < 3600 s)"
ok=true
[[ "$items_restored" == "$items_source" ]] || { echo "ÉCHEC : nombre d'articles différent"; ok=false; }
(( rpo < 300 )) || { echo "ÉCHEC : RPO hors cible"; ok=false; }
(( rto < 3600 )) || { echo "ÉCHEC : RTO hors cible"; ok=false; }
$ok && echo "Restauration validée" || exit 1
