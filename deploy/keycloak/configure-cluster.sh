#!/usr/bin/env bash
# Configuration idempotente de Keycloak dans le cluster (actions R-01 et R-03 de docs/08).
# Execute DANS le pod Keycloak par deploy.ps1 (kubectl exec -i ... bash -s -- <users> <clients>) :
# les identifiants d'amorcage sont lus dans l'environnement du pod, jamais passes en argument.
#   $1 : comptes de demonstration a supprimer du realm collector (separes par des virgules)
#   $2 : clients de demonstration a supprimer (mot de passe direct), separes par des virgules
# --import-realm n'importe pas un realm deja present : les corrections d'un realm existant passent par kcadm.
# Script en ASCII uniquement (transmis par un pipe Windows PowerShell 5.1).
set -euo pipefail

DEMO_USERS=${1:-}
DEMO_CLIENTS=${2:-}
KCADM=/opt/keycloak/bin/kcadm.sh
CFG=$(mktemp /tmp/kcadm.XXXXXX)
trap 'rm -f "$CFG"' EXIT

kc() { "$KCADM" "$@" --config "$CFG"; }

"$KCADM" config credentials --config "$CFG" --server http://localhost:8080 --realm master \
  --user "$KC_BOOTSTRAP_ADMIN_USERNAME" --password "$KC_BOOTSTRAP_ADMIN_PASSWORD" >/dev/null

# R-03 : realm d'administration protege contre la force brute (verrouillage temporaire apres 10 echecs,
# attente croissante jusqu'a 15 min) et politique de mot de passe pour les futurs administrateurs
kc update realms/master \
  -s bruteForceProtected=true -s permanentLockout=false -s failureFactor=10 \
  -s waitIncrementSeconds=60 -s maxFailureWaitSeconds=900 -s maxDeltaTimeSeconds=43200 \
  -s 'passwordPolicy=length(16) and notUsername and notEmail'
echo "realm master : protection contre la force brute et politique de mot de passe actives"

# R-01 : aucun compte ni client de demonstration dans le realm deploye
IFS=',' read -r -a users <<<"$DEMO_USERS"
for u in "${users[@]}"; do
  [[ -z "$u" ]] && continue
  id=$(kc get users -r collector -q "username=$u" -q exact=true --fields id --format csv --noquotes)
  if [[ -n "$id" ]]; then kc delete "users/$id" -r collector; echo "compte de demonstration supprime : $u"; fi
done

IFS=',' read -r -a clients <<<"$DEMO_CLIENTS"
for c in "${clients[@]}"; do
  [[ -z "$c" ]] && continue
  id=$(kc get clients -r collector -q "clientId=$c" --fields id --format csv --noquotes)
  if [[ -n "$id" ]]; then kc delete "clients/$id" -r collector; echo "client de demonstration supprime : $c"; fi
done

echo "configuration Keycloak terminee"
# Termine explicitement : PowerShell ajoute une fin de ligne CRLF apres le contenu transmis
exit 0
