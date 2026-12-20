#!/usr/bin/env bash
# Contrôle A-13 (docs/08) : les Secrets sont-ils chiffrés dans etcd ?
# Lit les valeurs brutes dans etcd (sans passer par l'API server, qui les déchiffre) et compte celles qui ne
# commencent pas par le préfixe « k8s:enc: » posé par le chiffrement au repos.
# Affiche « <en clair>/<total> » et sort en erreur s'il reste un Secret en clair.
#
# Usage : deploy/audit/etcd-secrets.sh   (variables : KUBECTL, ETCD_POD)
set -uo pipefail

KUBECTL=${KUBECTL:-kubectl}
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; fi
ETCD_POD=${ETCD_POD:-$("$KUBECTL" get pods -n kube-system -l component=etcd -o jsonpath='{.items[0].metadata.name}')}
C=/var/lib/minikube/certs/etcd

# Sortie JSON : clés et valeurs en base64. « k8s:en » s'encode toujours en « azhzOmVu » en tête de valeur
# Plusieurs essais : juste après « minikube start », etcd redémarre encore
for attempt in 1 2 3 4 5 6; do
  json=$("$KUBECTL" exec -n kube-system "$ETCD_POD" -- etcdctl --cacert $C/ca.crt --cert $C/server.crt --key $C/server.key \
    get --prefix /registry/secrets/ -w json 2>/dev/null) && break
  [[ $attempt -eq 6 ]] && { echo "etcd illisible" >&2; exit 2; }
  sleep 10
done
total=$(grep -o '"value":"' <<<"$json" | wc -l | tr -d ' ')
chiffres=$(grep -o '"value":"azhzOmVu' <<<"$json" | wc -l | tr -d ' ')
clair=$((total - chiffres))
echo "  Secrets en clair dans etcd : $clair/$total"
[[ $total -gt 0 && $clair -eq 0 ]]
