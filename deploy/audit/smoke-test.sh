#!/usr/bin/env bash
# Test de bout en bout AUTHENTIFIÉ du cluster (sans compte de démonstration ni mot de passe direct, cf. R-01).
#   1. deux utilisateurs temporaires (vendeur, acheteur) créés par kcadm, mot de passe aléatoire, supprimés à la fin ;
#   2. connexion par le vrai parcours du front : Authorization Code + PKCE (client collector-web), via Traefik ;
#   3. parcours métier : article publié (US-02/03), suivi (US-05), changement de prix (US-04), notification reçue
#      par l'acheteur (US-06) : traverse les deux API, Keycloak (JWKS), PostgreSQL, l'outbox et RabbitMQ.
# Sert de preuve après chaque changement d'infrastructure (NetworkPolicies, TLS interne...).
# L'article de test reste publié, avec le préfixe [smoke] dans son titre.
#
# Usage (bash ou Git Bash, depuis la racine du dépôt) : deploy/audit/smoke-test.sh [--failover]
#   --failover : ajoute le test de bascule de R-10 (suppression de pods Keycloak et RabbitMQ pendant le trafic)
# Prérequis : kubectl (ou variable KUBECTL), curl, openssl ; le port local 8443 doit être libre.
set -euo pipefail

KUBECTL=${KUBECTL:-kubectl}
WORK=$(mktemp -d)
# Git Bash : curl et kubectl sont des exécutables Windows ; les chemins ne sont plus convertis, d'où le chemin mixte
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; WORK=$(cygpath -m "$WORK"); fi
RUN=$(date +%s)
SELLER=smoke-seller-$RUN
BUYER=smoke-buyer-$RUN
PASS=$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 24)
AUTH=https://auth.collector.local
API=https://collector.local
REDIRECT=https://collector.local/
C=(-sk --connect-to auth.collector.local:443:127.0.0.1:8443 --connect-to collector.local:443:127.0.0.1:8443)
failures=0

step() { # $1 = libellé, $2 = résultat (ok / autre)
  if [[ "$2" == ok ]]; then printf '  OK     %s\n' "$1"; else printf '  ÉCHEC  %s (%s)\n' "$1" "$2"; failures=$((failures + 1)); fi
}

# Script bash exécuté dans le pod Keycloak (identifiants d'amorçage lus dans l'environnement du pod)
kc_admin() {
  { cat <<'PRELUDE'
set -euo pipefail
C=$(mktemp /tmp/kc.XXXXXX); trap 'rm -f "$C"' EXIT
K() { /opt/keycloak/bin/kcadm.sh "$@" --config "$C"; }
/opt/keycloak/bin/kcadm.sh config credentials --config "$C" --server http://localhost:8080 --realm master \
  --user "$KC_BOOTSTRAP_ADMIN_USERNAME" --password "$KC_BOOTSTRAP_ADMIN_PASSWORD" >/dev/null 2>&1
PRELUDE
    cat; echo; echo 'exit 0'; } | "$KUBECTL" exec -i -n identity deployment/keycloak -- bash -s -- "$@" 2>/dev/null | tr -d '\r'
}

cleanup() {
  kc_admin "$SELLER" "$BUYER" <<'EOF' >/dev/null || true
for u in "$1" "$2"; do
  id=$(K get users -r collector -q "username=$u" -q exact=true --fields id --format csv --noquotes)
  [[ -n "$id" ]] && K delete "users/$id" -r collector
done
EOF
  [[ -n "${PF:-}" ]] && kill "$PF" 2>/dev/null
  rm -rf "$WORK"
}
trap cleanup EXIT

# kcadm s'exécute dans un pod Keycloak : tous doivent être prêts (par exemple après un test de bascule)
"$KUBECTL" rollout status deployment/keycloak -n identity --timeout=300s >/dev/null

echo "== Utilisateurs temporaires"
kc_admin "$SELLER" "$BUYER" "$PASS" <<'EOF'
for u in "$1" "$2"; do
  K create users -r collector -s "username=$u" -s enabled=true -s emailVerified=true \
    -s "email=$u@smoke.collector.test" -s firstName=Smoke -s lastName=Test >/dev/null
  K set-password -r collector --username "$u" --new-password "$3"
done
K add-roles -r collector --uusername "$1" --rolename seller
K add-roles -r collector --uusername "$2" --rolename buyer
echo created
EOF

"$KUBECTL" port-forward -n ingress svc/traefik 8443:443 >/dev/null 2>&1 & PF=$!
sleep 4

# Connexion Authorization Code + PKCE, comme le front ; affiche le jeton d'accès
login() {
  local jar=$WORK/cookies-$1 verifier challenge page action location code
  rm -f "$jar" # nouvelle session à chaque connexion : sinon Keycloak reconnaît la session SSO et saute le formulaire
  verifier=$(head -c 64 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=\n' | head -c 64)
  challenge=$(printf %s "$verifier" | openssl dgst -sha256 -binary | base64 | tr '+/' '-_' | tr -d '=\n')
  page=$(curl "${C[@]}" -c "$jar" -b "$jar" \
    "$AUTH/realms/collector/protocol/openid-connect/auth?client_id=collector-web&response_type=code&scope=openid&state=smoke&redirect_uri=https%3A%2F%2Fcollector.local%2F&code_challenge=$challenge&code_challenge_method=S256")
  action=$(grep -o 'action="[^"]*"' <<<"$page" | head -1 | sed -e 's/^action="//' -e 's/"$//' -e 's/&amp;/\&/g')
  location=$(curl "${C[@]}" -c "$jar" -b "$jar" -o "$WORK/login-$1.html" -w '%{redirect_url}' \
    --data-urlencode "username=$1" --data-urlencode "password=$PASS" --data credentialId= "$action")
  code=$(sed -n 's/.*[?&]code=\([^&]*\).*/\1/p' <<<"$location")
  if [[ -z "$code" ]]; then # diagnostic : titre et message affichés par Keycloak à la place de la redirection
    grep -oE '<title>[^<]*|<h1[^>]*>[^<]*|(kc-feedback-text|input-error)[^>]*>[^<]*' "$WORK/login-$1.html" \
      | sed -e 's/<[^>]*>//' -e 's/^[^>]*>//' -e 's/^/    keycloak : /' >&2 || true
  fi
  curl "${C[@]}" "$AUTH/realms/collector/protocol/openid-connect/token" -d grant_type=authorization_code \
    -d client_id=collector-web --data-urlencode "code=$code" --data-urlencode "redirect_uri=$REDIRECT" \
    -d "code_verifier=$verifier" | grep -o '"access_token":"[^"]*"' | cut -d'"' -f4 || true
}

echo "== Connexion (Authorization Code + PKCE)"
ST=$(login "$SELLER"); step "vendeur connecté" "$([[ -n "$ST" ]] && echo ok || echo 'pas de jeton')"
BT=$(login "$BUYER");  step "acheteur connecté" "$([[ -n "$BT" ]] && echo ok || echo 'pas de jeton')"
[[ -n "$ST" && -n "$BT" ]] || { echo "Connexion impossible : arrêt"; exit 1; }

# Appel d'API : $1 méthode, $2 chemin, $3 jeton, $4 corps JSON (facultatif) ; réponse dans $WORK/resp, affiche le statut.
# Le corps passe par un fichier : en argument, un curl Windows le recoderait dans la page de code ANSI (accents).
api() {
  local body=()
  if [[ -n "${4:-}" ]]; then printf %s "$4" >"$WORK/req.json"; body=(-H 'Content-Type: application/json' --data-binary "@$WORK/req.json"); fi
  curl "${C[@]}" -o "$WORK/resp" -w '%{http_code}' -X "$1" "$API$2" -H "Authorization: Bearer $3" "${body[@]}"
}
expect() { # $1 statut attendu (motif), $2 statut reçu : « ok » ou le statut suivi du début de la réponse
  if [[ $2 == $1 ]]; then echo ok; else echo "$2 $(head -c 300 "$WORK/resp" 2>/dev/null)"; fi
}

echo "== Parcours métier"
code=$(api POST /api/items "$ST" '{"title":"[smoke] Figurine de test","description":"Article créé par le test de bout en bout du déploiement.","price":40,"shippingCost":5,"categorySlug":"figurines","photoUrls":["https://images.collector.test/smoke.jpg"]}')
ITEM=$(grep -o '"id":"[^"]*"' "$WORK/resp" | head -1 | cut -d'"' -f4 || true)
step "article créé et publié (Catalog, PostgreSQL, JWT)" "$(expect 201 "$code")"
[[ -n "$ITEM" ]] || { echo "Pas d'article : arrêt"; exit 1; }

code=$(api PUT "/api/subscriptions/items/$ITEM" "$BT")
step "acheteur suit l'article (Notifications)" "$(expect '2??' "$code")"

code=$(api PATCH "/api/items/$ITEM/price" "$ST" '{"newPrice":35}')
step "prix modifié (outbox)" "$(expect 200 "$code")"

notified=timeout
for _ in $(seq 1 15); do
  if grep -q "$ITEM" <<<"$(curl "${C[@]}" "$API/api/me/notifications" -H "Authorization: Bearer $BT")"; then notified=ok; break; fi
  sleep 2
done
step "notification reçue par l'acheteur (RabbitMQ, consommateur)" "$notified"

# Bascule (R-10) : trafic authentifié continu pendant la suppression d'un pod Keycloak, puis d'un nœud RabbitMQ.
# Attendu : aucune connexion ni écriture en échec, et une notification par changement de prix (aucune perte).
if [[ "${1:-}" == --failover ]]; then
  echo "== Bascule : un pod Keycloak puis un nœud RabbitMQ supprimés pendant le trafic (90 s)"
  notifications() { api GET '/api/me/notifications?pageSize=1' "$BT" >/dev/null; grep -o '"totalCount":[0-9]*' "$WORK/resp" | cut -d: -f2; }
  before=$(notifications)
  victim=$("$KUBECTL" get pods -n identity -l app.kubernetes.io/name=keycloak -o name | head -1)
  { sleep 15; "$KUBECTL" delete -n identity "$victim" --wait=false >/dev/null
    sleep 30; "$KUBECTL" delete pod -n messaging rabbitmq-server-1 --wait=false >/dev/null; } &
  chaos=$!
  logins_ko=0 logins=0 writes_ko=0 writes=0 i=0 errors=""
  end=$((SECONDS + 90))
  while (( SECONDS < end )); do
    i=$((i + 1))
    logins=$((logins + 1)); [[ -n "$(login "$BUYER" 2>/dev/null)" ]] || logins_ko=$((logins_ko + 1))
    # Une écriture toutes les 3 s environ : sous la limite de 30 par minute et par compte (R-07)
    writes=$((writes + 1))
    code=$(api PATCH "/api/items/$ITEM/price" "$ST" "{\"newPrice\":$((30 + i % 2)).$((i % 100))}")
    if [[ $code != 200 ]]; then writes_ko=$((writes_ko + 1)); errors+=" t+$((90 - end + SECONDS))s:$code"; fi
    sleep 2
  done
  wait "$chaos"
  step "connexions pendant la bascule : $logins, en échec : $logins_ko" "$( ((logins_ko == 0)) && echo ok || echo "$logins_ko échecs")"
  step "changements de prix : $writes, en échec : $writes_ko" "$( ((writes_ko == 0)) && echo ok || echo "$writes_ko échecs :$errors")"
  expected=$((before + writes - writes_ko)) received=0
  for _ in $(seq 1 30); do received=$(notifications); (( received >= expected )) && break; sleep 2; done
  step "notifications : $((received - before)) reçues pour $((writes - writes_ko)) changements" \
    "$( ((received == expected)) && echo ok || echo "écart de $((expected - received))")"
fi

echo
if (( failures == 0 )); then echo "Parcours de bout en bout validé"; else echo "Échecs : $failures"; exit 1; fi
