#!/usr/bin/env bash
# Comptes et articles de démonstration pour le front (vidéo, soutenance), sur le bac à sable Minikube uniquement.
#
# R-01 (docs/08) : le realm déployé ne contient aucun compte de démonstration versionné. Ces deux comptes sont créés
# à la demande, avec un mot de passe aléatoire affiché une seule fois, et se suppriment après l'enregistrement.
#   vendeur-demo  (rôle seller) : publie 6 articles à sa création
#   acheteur-demo (rôle buyer)
#
# Usage (bash ou Git Bash, depuis la racine du dépôt) :
#   deploy/k8s/demo-data.sh                crée les comptes (ou réinitialise leur mot de passe) et publie les articles
#   deploy/k8s/demo-data.sh --delete       supprime les deux comptes et leurs données (articles du vendeur,
#                                          abonnements et alertes de l'acheteur) : prochain passage à partir de zéro
#   deploy/k8s/demo-data.sh --purge-smoke  retire du catalogue les articles « [smoke] » laissés par smoke-test.sh
# Les deux options de nettoyage écrivent directement dans PostgreSQL (l'API n'offre pas de suppression) :
# bac à sable uniquement, jamais sur un environnement partagé.
# Prérequis : kubectl (ou variable KUBECTL), curl, openssl ; le port local 8443 doit être libre.
set -euo pipefail

KUBECTL=${KUBECTL:-kubectl}
WORK=$(mktemp -d)
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; WORK=$(cygpath -m "$WORK"); fi
SELLER=vendeur-demo
BUYER=acheteur-demo
AUTH=https://auth.collector.local
API=https://collector.local
C=(-sk --connect-to auth.collector.local:443:127.0.0.1:8443 --connect-to collector.local:443:127.0.0.1:8443)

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
  [[ -n "${PF:-}" ]] && kill "$PF" 2>/dev/null
  rm -rf "$WORK"
}
trap cleanup EXIT

# SQL exécuté dans le pod PostgreSQL primaire (connexion locale du superutilisateur, rien ne sort du pod)
psql_in() { # $1 base ; requête sur l'entrée standard ; sortie brute, une valeur par ligne
  local pod
  pod=$("$KUBECTL" get pod -n data -l cnpg.io/cluster=pg,cnpg.io/instanceRole=primary -o name)
  "$KUBECTL" exec -i -n data "$pod" -c postgres -- psql -X -q -t -A -v ON_ERROR_STOP=1 -d "$1" | tr -d '\r'
}
is_uuid() { [[ "$1" =~ ^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$ ]]; }

# Supprime des articles (historique des prix en cascade), puis les abonnements et alertes qui les visent
purge_items() { # $1 condition SQL sur la table items (valeurs déjà validées)
  local ids list
  ids=$(psql_in catalog <<<"DELETE FROM items WHERE $1 RETURNING id;")
  [[ -z "$ids" ]] && { echo "  aucun article"; return; }
  list=$(sed "s/.*/'&'/" <<<"$ids" | paste -sd, -)
  psql_in notifications <<<"DELETE FROM subscriptions WHERE item_id IN ($list); DELETE FROM notifications WHERE item_id IN ($list);"
  echo "  $(wc -l <<<"$ids") article(s) supprimé(s), avec leurs abonnements et alertes"
}

"$KUBECTL" rollout status deployment/keycloak -n identity --timeout=300s >/dev/null

if [[ "${1:-}" == --purge-smoke ]]; then
  echo "== Articles laissés par smoke-test.sh"
  purge_items "title LIKE '[smoke] %'"
  exit 0
fi

if [[ "${1:-}" == --delete ]]; then
  echo "== Comptes de démonstration et leurs données"
  ids=$(kc_admin "$SELLER" "$BUYER" <<'EOF'
for u in "$1" "$2"; do
  id=$(K get users -r collector -q "username=$u" -q exact=true --fields id --format csv --noquotes)
  echo "$u ${id:--}"
done
EOF
)
  seller_id=$(awk -v u="$SELLER" '$1 == u { print $2 }' <<<"$ids")
  buyer_id=$(awk -v u="$BUYER" '$1 == u { print $2 }' <<<"$ids")
  if is_uuid "$seller_id"; then purge_items "seller_id = '$seller_id'"; fi
  if is_uuid "$buyer_id"; then
    psql_in notifications <<<"DELETE FROM subscriptions WHERE buyer_id = '$buyer_id'; DELETE FROM notifications WHERE recipient_id = '$buyer_id';"
    echo "  abonnements et alertes de $BUYER supprimés"
  fi
  kc_admin "$SELLER" "$BUYER" <<'EOF'
for u in "$1" "$2"; do
  id=$(K get users -r collector -q "username=$u" -q exact=true --fields id --format csv --noquotes)
  if [[ -n "$id" ]]; then K delete "users/$id" -r collector; echo "  compte supprimé : $u"; else echo "  absent : $u"; fi
done
EOF
  exit 0
fi

# Politique du realm : 12 caractères minimum, différent du nom d'utilisateur et de l'email
PASS=$(head -c 48 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 20)

echo "== Comptes de démonstration"
created=$(kc_admin "$SELLER" "$BUYER" "$PASS" <<'EOF'
new=""
for u in "$1" "$2"; do
  id=$(K get users -r collector -q "username=$u" -q exact=true --fields id --format csv --noquotes)
  if [[ -z "$id" ]]; then
    K create users -r collector -s "username=$u" -s enabled=true -s emailVerified=true \
      -s "email=$u@demo.collector.test" -s firstName=Demo -s "lastName=$u" >/dev/null
    new+=" $u"
  fi
  K set-password -r collector --username "$u" --new-password "$3"
done
K add-roles -r collector --uusername "$1" --rolename seller
K add-roles -r collector --uusername "$2" --rolename buyer
echo "$new"
EOF
)
created=$(tail -1 <<<"$created")
echo "  comptes prêts (nouveaux :${created:- aucun})"

# Articles : publiés une seule fois, à la création du compte vendeur (ils lui appartiennent ensuite)
if [[ " $created " == *" $SELLER "* ]]; then
  "$KUBECTL" port-forward -n ingress svc/traefik 8443:443 >/dev/null 2>&1 & PF=$!
  sleep 4

  # Connexion Authorization Code + PKCE, comme le front (même parcours que deploy/audit/smoke-test.sh)
  jar=$WORK/cookies
  verifier=$(head -c 64 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=\n' | head -c 64)
  challenge=$(printf %s "$verifier" | openssl dgst -sha256 -binary | base64 | tr '+/' '-_' | tr -d '=\n')
  page=$(curl "${C[@]}" -c "$jar" -b "$jar" \
    "$AUTH/realms/collector/protocol/openid-connect/auth?client_id=collector-web&response_type=code&scope=openid&state=demo&redirect_uri=https%3A%2F%2Fcollector.local%2F&code_challenge=$challenge&code_challenge_method=S256")
  action=$(grep -o 'action="[^"]*"' <<<"$page" | head -1 | sed -e 's/^action="//' -e 's/"$//' -e 's/&amp;/\&/g')
  # Sortie dans un fichier de travail : sous Git Bash, le curl Windows ne sait pas écrire dans /dev/null
  location=$(curl "${C[@]}" -c "$jar" -b "$jar" -o "$WORK/login.html" -w '%{redirect_url}' \
    --data-urlencode "username=$SELLER" --data-urlencode "password=$PASS" --data credentialId= "$action")
  code=$(sed -n 's/.*[?&]code=\([^&]*\).*/\1/p' <<<"$location")
  TOKEN=$(curl "${C[@]}" "$AUTH/realms/collector/protocol/openid-connect/token" -d grant_type=authorization_code \
    -d client_id=collector-web --data-urlencode "code=$code" --data-urlencode "redirect_uri=https://collector.local/" \
    -d "code_verifier=$verifier" | grep -o '"access_token":"[^"]*"' | cut -d'"' -f4 || true)
  [[ -n "$TOKEN" ]] || { echo "Connexion du vendeur impossible : arrêt"; exit 1; }

  echo "== Articles de démonstration"
  # Le corps passe par un fichier : en argument, un curl Windows le recoderait dans la page de code ANSI (accents)
  publish() { # $1 titre, $2 catégorie, $3 prix, $4 port, $5 photo, $6 description
    printf '{"title":"%s","categorySlug":"%s","price":%s,"shippingCost":%s,"photoUrls":["https://images.collector.test/demo/%s.jpg"],"description":"%s"}' \
      "$1" "$2" "$3" "$4" "$5" "$6" >"$WORK/item.json"
    status=$(curl "${C[@]}" -o "$WORK/resp" -w '%{http_code}' -X POST "$API/api/items" \
      -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' --data-binary "@$WORK/item.json")
    printf '  %s  %s\n' "$status" "$1"
  }
  publish "Baskets montantes édition limitée 2019" baskets 280 12 baskets-2019 \
    "Paire neuve jamais portée, pointure 43, boîte et étiquettes d'origine. Numéro de série visible sous la languette."
  publish "Figurine samouraï néon, série numérotée" figurines 210 9 samourai \
    "Résine peinte à la main, hauteur 30 cm, exemplaire 112 sur 500 avec certificat. Socle lumineux fonctionnel."
  publish "Poster de film rétro-futuriste dédicacé" posters 120 7 poster-film \
    "Affiche format 40 x 60 cm signée par le réalisateur lors d'une avant-première. Conservée roulée, sans pliure."
  publish "Cassette vidéo d'un classique de science-fiction" cassettes-video 35 4 cassette-sf \
    "Édition française de 1991, boîtier d'origine et jaquette intacte. Bande testée, image et son sans défaut."
  publish "Robot jouet mécanique à remontoir, années 80" figurines 95 9 robot-jouet \
    "Mécanisme fonctionnel, clé d'origine fournie. Quelques micro-rayures sur la peinture, aucune pièce manquante."
  publish "Baskets rétro running, coloris néon" baskets 160 12 running-neon \
    "Réédition limitée, pointure 42, portées deux fois en intérieur. Semelle impeccable, boîte d'origine."
fi

cat <<EOF

Comptes de démonstration (mot de passe valable jusqu'au prochain passage du script) :
  vendeur  : $SELLER
  acheteur : $BUYER
  mot de passe : $PASS
Ne pas filmer ce terminal. Après l'enregistrement : deploy/k8s/demo-data.sh --delete
EOF
