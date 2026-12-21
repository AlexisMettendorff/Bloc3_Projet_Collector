#!/usr/bin/env bash
# Test de sécurité dynamique (DAST) des deux API avec OWASP ZAP (scan d'API guidé par OpenAPI), authentifié par un
# jeton Keycloak réel. Utilisé par la CI (job « dast ») et lançable sur un poste développeur (Docker requis).
#
# Politique : échec si ZAP remonte au moins une alerte de risque élevé (High). Les alertes moyennes et basses
# sont publiées dans les rapports et traitées dans le plan de remédiation (docs/08).
#
# Usage : deploy/ci/run-dast.sh [dossier_des_rapports]   (défaut : zap-reports)
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
REPORTS="${1:-zap-reports}"
ZAP_IMAGE="zaproxy/zap-stable:2.17.1"
CURL_IMAGE="curlimages/curl:8.24.0"
NETWORK="collector-dast_default"

mkdir -p "$REPORTS"
chmod 777 "$REPORTS"   # ZAP écrit ses rapports sous l'utilisateur zap (UID 1000)
REPORTS="$(cd "$REPORTS" && pwd)"
REPORTS_MOUNT="$REPORTS"
PYTHON="python3"
if [[ -n "${MSYSTEM:-}" ]]; then
  # Git Bash (Windows) : pas de conversion automatique des chemins des conteneurs (/zap/wrk, /opt/...),
  # donc chemins de l'hôte fournis directement au format Windows
  export MSYS_NO_PATHCONV=1
  ROOT="$(cd "$ROOT" && pwd -W)"
  REPORTS_MOUNT="$(cygpath -w "$REPORTS")"
  PYTHON="python"
fi
COMPOSE=(docker compose -f "$ROOT/deploy/local/compose.yaml" -f "$ROOT/deploy/ci/compose.dast.yaml")

cleanup() {
  "${COMPOSE[@]}" logs --no-color catalog-api notifications-api > "$REPORTS/api-logs.txt" 2>&1 || true
  "${COMPOSE[@]}" down -v --remove-orphans > /dev/null 2>&1 || true
}
trap cleanup EXIT

# Commande curl exécutée DANS le réseau du projet (les services ne sont pas exposés sur l'hôte)
net_curl() { docker run --rm --network "$NETWORK" "$CURL_IMAGE" -s "$@"; }

wait_for() {
  local url="$1" name="$2"
  for _ in $(seq 1 90); do
    if net_curl -o /dev/null -f "$url"; then echo "  $name prêt"; return 0; fi
    sleep 2
  done
  echo "  $name ne répond pas : $url" >&2
  return 1
}

echo "==> Démarrage de l'environnement éphémère (images de production des API)"
"${COMPOSE[@]}" up -d --build --wait --wait-timeout 300 --quiet-pull
wait_for "http://keycloak:8080/realms/collector/.well-known/openid-configuration" "Keycloak"
wait_for "http://catalog-api:8080/health/ready" "catalog-api"
wait_for "http://notifications-api:8080/health/ready" "notifications-api"

echo "==> Jetons de test (Keycloak, compte de démonstration alice : vendeuse et acheteuse)"
# Environnement éphémère uniquement : jetons valides 30 min pour couvrir toute la durée du scan
"${COMPOSE[@]}" exec -T keycloak sh -c '
  /opt/keycloak/bin/kcadm.sh config credentials --server http://localhost:8080 --realm master \
    --user admin --password dev-only-admin-pwd > /dev/null &&
  /opt/keycloak/bin/kcadm.sh update realms/collector -s accessTokenLifespan=1800'
TOKEN="$(net_curl -X POST http://keycloak:8080/realms/collector/protocol/openid-connect/token \
  -d grant_type=password -d client_id=collector-cli -d username=alice -d password=alice-dev-password \
  | sed -E 's/.*"access_token":"([^"]+)".*/\1/')"
if [[ "${#TOKEN}" -lt 100 ]]; then echo "Jeton non obtenu" >&2; exit 1; fi

# Quelques données, pour que les routes paramétrées pointent sur des ressources existantes
ITEM_ID="$(net_curl -X POST http://catalog-api:8080/api/items -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"title":"Figurine de démonstration","description":"Article créé pour le test de sécurité dynamique.","categorySlug":"figurines","price":42,"shippingCost":5,"photoUrls":["https://img.example/1.jpg"]}' \
  | sed -E 's/.*"id":"([^"]+)".*/\1/')"
echo "  article de test : $ITEM_ID"

status=0
for api in catalog-api notifications-api; do
  echo "==> ZAP : $api"
  set +e
  docker run --rm --network "$NETWORK" -v "$REPORTS_MOUNT:/zap/wrk:rw" \
    -e ZAP_AUTH_HEADER=Authorization -e ZAP_AUTH_HEADER_VALUE="Bearer $TOKEN" -e ZAP_AUTH_HEADER_SITE="$api" \
    "$ZAP_IMAGE" zap-api-scan.py \
      -t "http://$api:8080/openapi/v1.json" -f openapi \
      -r "$api.html" -J "$api.json" -w "$api.md" \
      -I   # ne pas échouer sur les avertissements : la politique (High) est appliquée ci-dessous
  code=$?
  set -e
  if [[ "$code" -ne 0 && "$code" -ne 2 ]]; then echo "  ZAP a échoué (code $code)" >&2; status=1; fi
done

echo "==> Synthèse des alertes (politique : 0 alerte High)"
"$PYTHON" - "$REPORTS_MOUNT" <<'PY' || status=1
import json, pathlib, sys
reports = pathlib.Path(sys.argv[1])
risk = {"3": "High", "2": "Medium", "1": "Low", "0": "Informational"}
high = 0
files = sorted(reports.glob("*-api.json"))
if len(files) != 2:
    # Jamais de « OK » par défaut : un rapport manquant est un échec
    print(f"ÉCHEC : 2 rapports ZAP attendus dans {reports}, {len(files)} trouvé(s)")
    sys.exit(1)
for f in files:
    data = json.loads(f.read_text(encoding="utf-8"))
    alerts = [a for s in data.get("site", []) for a in s.get("alerts", [])]
    print(f"{f.stem} : {len(alerts)} type(s) d'alerte")
    for a in sorted(alerts, key=lambda a: -int(a["riskcode"])):
        print(f"  [{risk[a['riskcode']]:<13}] {a['pluginid']:>6}  {a['name']}  ({a['count']} occurrence(s))")
        high += a["riskcode"] == "3"
if high:
    print(f"ÉCHEC : {high} alerte(s) de risque élevé")
    sys.exit(1)
print("OK : aucune alerte de risque élevé")
PY
exit $status
