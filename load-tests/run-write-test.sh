#!/usr/bin/env bash
# Test de charge MIXTE de l'indicateur 4 (docs/01) : 80 % de lectures, 20 % d'écritures authentifiées.
#   1. crée des vendeurs temporaires dans Keycloak (API d'administration, mot de passe aléatoire) ;
#   2. lance le Job k6 « catalog-mixed.js » dans le cluster, suit l'HPA et la file de l'outbox toutes les 15 s ;
#   3. après le test, mesure le temps de vidage de l'outbox et vérifie que chaque changement de prix a été publié ;
#   4. supprime les vendeurs, les articles de test et le namespace load-testing (ouverture réseau comprise).
#
# Le nombre de vendeurs est calculé pour rester à 15 écritures par minute et par vendeur au plus, la moitié de
# la limite par utilisateur (R-07) : c'est la latence qui est mesurée, pas la limite.
#
# Usage (bash ou Git Bash, depuis la racine du dépôt) : load-tests/run-write-test.sh [débit max (it/s), défaut 100]
# Prérequis : kubectl (ou variable KUBECTL), curl ; le port local 9443 doit être libre.
set -euo pipefail

KUBECTL=${KUBECTL:-kubectl}
HERE=$(cd "$(dirname "$0")" && pwd)
WORK=$(umask 077; mktemp -d)
if [[ -n "${MSYSTEM:-}" ]]; then # Git Bash : kubectl et curl sont des exécutables Windows
  export MSYS_NO_PATHCONV=1; WORK=$(cygpath -m "$WORK"); HERE=$(cygpath -m "$HERE"); fi
PEAK_RATE=${1:-100}
RUN=$(date +%s)
PREFIX=k6-seller-$RUN
USERS=$(( (PEAK_RATE * 20 * 60 / 100 + 14) / 15 ))   # écritures par minute au pic / 15
(( USERS < 5 )) && USERS=5
PASSWORD=$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 24)
KC=https://keycloak.identity.svc:9443
# Chaîne et nom vérifiés par l'AC interne ; --ssl-no-revoke : le curl de Windows (schannel) exige sinon une liste
# de révocation, que l'AC du bac à sable ne publie pas (option sans effet ailleurs)
C=(-s --ssl-no-revoke --connect-to keycloak.identity.svc:9443:127.0.0.1:9443 --cacert "$WORK/ca.crt")
PRIMARY=$("$KUBECTL" get cluster pg -n data -o jsonpath='{.status.currentPrimary}')
sql() { "$KUBECTL" exec -n data "$PRIMARY" -c postgres -- psql -d catalog -tAc "$1" | tr -d '\r'; }

# --- API d'administration de Keycloak, par un port-forward (la console n'est pas exposée) -------------------
"$KUBECTL" get secret collector-ca -n identity -o jsonpath='{.data.ca\.crt}' | base64 -d >"$WORK/ca.crt"
"$KUBECTL" get secret keycloak-admin -n identity -o jsonpath='{.data.password}' | base64 -d >"$WORK/admin-password"
port_forward() { # rouvert au nettoyage : un nœud saturé pendant le test coupe le port-forward
  [[ -n "${PF:-}" ]] && kill "$PF" 2>/dev/null
  "$KUBECTL" port-forward -n identity svc/keycloak 9443:8443 >/dev/null 2>&1 & PF=$!
  sleep 4
}
port_forward
admin_token() { # mot de passe lu dans un fichier : jamais en argument de commande
  curl "${C[@]}" "$KC/realms/master/protocol/openid-connect/token" -d grant_type=password -d client_id=admin-cli \
    -d username=admin --data-urlencode "password@$WORK/admin-password" | grep -o '"access_token":"[^"]*"' | cut -d'"' -f4
}
kc() { # $1 méthode, $2 chemin, reste : options curl
  local method=$1 path=$2; shift 2
  curl "${C[@]}" -X "$method" "$KC/admin/realms/collector$path" -H "Authorization: Bearer $(admin_token)" "$@"
}

cleanup() {
  set +e
  echo "== Nettoyage"
  port_forward
  ids=$(kc GET "/users?search=$PREFIX&max=1000&briefRepresentation=true" | grep -o '"id":"[^"]*"' | cut -d'"' -f4)
  token=$(admin_token)
  for id in $ids; do curl "${C[@]}" -X DELETE "$KC/admin/realms/collector/users/$id" -H "Authorization: Bearer $token"; done
  echo "  vendeurs supprimés : $(wc -w <<<"$ids" | tr -d ' ')"
  echo "  articles de test supprimés : $(sql "with d as (delete from items where title like '[k6]%' returning 1) select count(*) from d")"
  "$KUBECTL" delete -f "$HERE/k8s/k6-runner.yaml" --ignore-not-found >/dev/null 2>&1
  kill "$PF" 2>/dev/null
  rm -rf "$WORK"
}
trap cleanup EXIT

echo "== $USERS vendeurs temporaires ($PREFIX-1 à $PREFIX-$USERS)"
{
  printf '{"ifResourceExists":"FAIL","users":['
  for i in $(seq 1 "$USERS"); do
    (( i > 1 )) && printf ','
    printf '{"username":"%s-%d","enabled":true,"emailVerified":true,"email":"%s-%d@k6.collector.test",' "$PREFIX" "$i" "$PREFIX" "$i"
    printf '"firstName":"Charge","lastName":"Test","realmRoles":["seller"],'
    printf '"credentials":[{"type":"password","value":"%s","temporary":false}]}' "$PASSWORD"
  done
  printf ']}'
} >"$WORK/users.json"
response=$(kc POST /partialImport -H 'Content-Type: application/json' --data-binary "@$WORK/users.json" || true)
added=$(grep -o '"added":[0-9]*' <<<"$response" | cut -d: -f2 || true)
rm -f "$WORK/users.json"
[[ "$added" == "$USERS" ]] || { echo "  création incomplète : ${added:-0}/$USERS ($(head -c 300 <<<"$response"))" >&2; exit 1; }

echo "== Job k6 (pic : $PEAK_RATE itérations/s, 20 % d'écritures)"
printf '%s' "$PASSWORD" >"$WORK/password"
"$KUBECTL" apply -f "$HERE/k8s/k6-runner.yaml" >/dev/null
"$KUBECTL" delete job k6 -n load-testing --ignore-not-found --wait=true >/dev/null
"$KUBECTL" delete configmap k6-scripts k6-config -n load-testing --ignore-not-found >/dev/null
"$KUBECTL" delete secret k6-credentials -n load-testing --ignore-not-found >/dev/null
"$KUBECTL" create configmap k6-scripts -n load-testing "--from-file=catalog-mixed.js=$HERE/k6/catalog-mixed.js" >/dev/null
"$KUBECTL" create configmap k6-config -n load-testing --from-literal=SCRIPT=catalog-mixed.js \
  --from-literal=BASE_URL=http://catalog-api.collector.svc "--from-literal=PEAK_RATE=$PEAK_RATE" \
  "--from-literal=USER_PREFIX=$PREFIX" "--from-literal=USER_COUNT=$USERS" \
  "--from-literal=TRAEFIK_IP=$("$KUBECTL" get svc traefik -n ingress -o jsonpath='{.spec.clusterIP}')" >/dev/null
"$KUBECTL" create secret generic k6-credentials -n load-testing "--from-file=USER_PASSWORD=$WORK/password" >/dev/null
rm -f "$WORK/password"
START=$(sql "select now()")
"$KUBECTL" apply -f "$HERE/k8s/k6-job.yaml" >/dev/null

echo "   t   HPA catalog-api                    outbox en attente"
t0=$(date +%s)
while :; do
  sleep 15
  hpa=$("$KUBECTL" get hpa catalog-api -n collector -o jsonpath='{.status.currentMetrics[0].resource.current.averageUtilization}% CPU, {.status.currentReplicas} -> {.status.desiredReplicas} réplicas')
  printf '  %4ss  %-34s %s\n' $(( $(date +%s) - t0 )) "$hpa" "$(sql "select count(*) from outbox_messages where published_at is null")"
  state=$("$KUBECTL" get job k6 -n load-testing -o jsonpath='{.status.succeeded}{.status.failed}')
  [[ -n "$state" ]] && break
done
succeeded=$("$KUBECTL" get job k6 -n load-testing -o jsonpath='{.status.succeeded}')
echo; "$KUBECTL" logs job/k6 -n load-testing

echo "== Outbox après le test"
t1=$(date +%s)
for _ in $(seq 60); do
  pending=$(sql "select count(*) from outbox_messages where published_at is null")
  [[ $pending == 0 ]] && break
  sleep 2
done
echo "  vidée en $(( $(date +%s) - t1 )) s après la fin du test (en attente : $pending)"
changes=$(sql "select count(*) from price_changes p join items i on i.id = p.item_id where i.title like '[k6]%' and p.changed_at >= '$START'")
events=$(sql "select count(*) from outbox_messages where type = 'ItemPriceChanged' and occurred_at >= '$START' and published_at is not null")
echo "  changements de prix : $changes ; événements publiés : $events"
echo "  articles créés : $(sql "select count(*) from items where title like '[k6]%'")"

[[ "$succeeded" == 1 && $pending == 0 && $changes == "$events" ]]
