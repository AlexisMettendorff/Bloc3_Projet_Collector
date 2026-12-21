#!/usr/bin/env bash
# Sondes de l'audit de sécurité (docs/08) sur le cluster Minikube déployé par deploy/k8s/deploy.ps1.
# Chaque sonde compare le résultat observé à l'ÉTAT CIBLE : « OK » si la cible est atteinte, « ÉCART » sinon
# (A-xx : référence du constat dans docs/08 ; A-00 : contrôle déjà conforme, vérifié pour la non-régression).
# Relancé après remédiation, le script sert de test de non-régression.
#
# Usage (bash ou Git Bash, depuis la racine du dépôt) : deploy/audit/run-probes.sh
# Prérequis : kubectl (ou variable KUBECTL), curl ; le port local 8443 doit être libre.
# Code de sortie : 0 sans écart, 1 sinon (exécution planifiée, R-13).
set -uo pipefail

KUBECTL=${KUBECTL:-kubectl}
HERE=$(cd "$(dirname "$0")" && pwd)
MANIFEST=$HERE/probe-pods.yaml
if [[ -n "${MSYSTEM:-}" ]]; then # Git Bash : chemins Windows pour kubectl.exe
  export MSYS_NO_PATHCONV=1; MANIFEST=$(cygpath -w "$MANIFEST"); fi
# Les filtres lisent une sortie déjà capturée : « grep -q » dans un pipeline couperait curl (SIGPIPE),
# ce qui, avec pipefail, fausserait le résultat
has() { grep -qi -- "$1" <<<"$2"; }
ecarts=0

result() { # $1 = référence, $2 = libellé, $3 = observé, $4 = attendu
  if [[ "$3" == "$4" ]]; then printf '  OK     %-6s %-62s %s\n' "$1" "$2" "$3"
  else printf '  ÉCART  %-6s %-62s observé : %s, cible : %s\n' "$1" "$2" "$3" "$4"; ecarts=$((ecarts + 1)); fi
}
in_pod() { "$KUBECTL" exec -n "$1" audit-probe -- sh -c "$2" 2>/dev/null | tr -d '\r'; }
in_api() { "$KUBECTL" exec -n collector audit-probe-api -- sh -c "$1" 2>/dev/null | tr -d '\r'; }
tcp() { in_pod "$1" "nc -z -w 3 $2 $3 && echo ouvert || echo bloqué"; }

"$KUBECTL" apply -f "$MANIFEST" >/dev/null
"$KUBECTL" wait pod/audit-probe -n collector --for=condition=Ready --timeout=120s >/dev/null
"$KUBECTL" wait pod/audit-probe-api -n collector --for=condition=Ready --timeout=120s >/dev/null
"$KUBECTL" wait pod/audit-probe -n default --for=condition=Ready --timeout=120s >/dev/null
trap '"$KUBECTL" delete -f "$MANIFEST" --wait=false >/dev/null 2>&1; [[ -n "${PF:-}" ]] && kill "$PF" 2>/dev/null' EXIT

echo "== Isolation réseau : pod quelconque (namespace default)"
result A-00 "default -> PostgreSQL 5432"            "$(tcp default pg-rw.data 5432)" "bloqué"
result A-00 "default -> RabbitMQ 5672"              "$(tcp default rabbitmq.messaging 5672)" "bloqué"
result A-00 "default -> Keycloak 8443"              "$(tcp default keycloak.identity 8443)" "bloqué"

echo "== Isolation réseau : pod compromis dans collector (sans les labels des API)"
result A-05 "collector (pod inconnu) -> PostgreSQL 5432" "$(tcp collector pg-rw.data 5432)" "bloqué"
result A-05 "collector (pod inconnu) -> RabbitMQ 5672"   "$(tcp collector rabbitmq.messaging 5672)" "bloqué"
result A-00 "collector -> API RabbitMQ 15672"            "$(tcp collector rabbitmq.messaging 15672)" "bloqué"
result A-00 "collector -> autre API (catalog-api:80)"    "$(tcp collector catalog-api.collector 80)" "bloqué"
result A-00 "collector -> Grafana"                       "$(tcp collector grafana.observability 80)" "bloqué"
result A-04 "collector -> stockage des sauvegardes 7070"  "$(tcp collector backup-store.backup 7070)" "bloqué"
result A-06 "collector -> Internet (https://example.com)" \
  "$(has 200 "$(in_pod collector 'curl -s -o /dev/null -m 8 -w %{http_code} https://example.com')" && echo ouvert || echo bloqué)" "bloqué"
result A-03 "collector -> console d'admin Keycloak" \
  "$(in_pod collector 'curl -sk -o /dev/null -m 8 -w %{http_code} https://keycloak.identity:8443/admin/master/console/')" "000"

echo "== Keycloak : realm master, depuis une API compromise (label des API, Keycloak autorisé)"
# Le premier essai doit atteindre Keycloak (contrôle positif) : un refus faute de connexion ne prouverait rien
PW=$("$KUBECTL" get secret keycloak-admin -n identity -o jsonpath='{.data.password}' | base64 -d)
master=$(in_api "U=https://keycloak.identity:8443/realms/master/protocol/openid-connect/token
  first=\$(curl -sk -o /dev/null -m 5 -w %{http_code} -d grant_type=password -d client_id=admin-cli -d username=admin -d password=essai0 \$U)
  [ \"\$first\" = 000 ] && { echo injoignable; exit 0; }
  for i in 1 2 3 4 5 6 7 8 9; do curl -sk -o /dev/null -m 5 -d grant_type=password -d client_id=admin-cli -d username=admin -d password=essai\$i \$U; done
  curl -sk -m 5 -d grant_type=password -d client_id=admin-cli -d username=admin --data-urlencode password='$PW' \$U | grep -q access_token && echo accepté || echo refusé")
result A-03 "admin master après 10 échecs, bon mot de passe" "$master" "refusé"
console=$(in_api 'curl -sk -o /dev/null -m 8 -w %{http_code} https://keycloak.identity:8443/admin/master/console/')
echo "  (info, risque résiduel de R-03) console d'admin vue depuis une API : $console"
echo "  (le compte admin reste verrouillé quelques minutes : attendre avant de relancer deploy.ps1)"

echo "== Chiffrement des flux internes (R-06), depuis une API compromise"
# Les ports en clair sont visés directement sur l'IP des pods : le Service ne les publie plus
kc_ip=$("$KUBECTL" get pods -n identity -l app.kubernetes.io/name=keycloak -o jsonpath='{.items[0].status.podIP}')
result A-07 "API -> Keycloak en clair (HTTP 8080)" \
  "$(in_api "nc -z -w 3 $kc_ip 8080 && echo ouvert || echo bloqué")" "bloqué"
result A-07 "API -> RabbitMQ en clair (AMQP 5672)" \
  "$(in_api 'nc -z -w 3 rabbitmq.messaging 5672 && echo ouvert || echo bloqué')" "bloqué"
issuer() { in_api "curl -skv -o /dev/null -m 8 $1 2>&1 | grep -i 'issuer:' | head -1"; }
result A-07 "certificat de Keycloak (8443) émis par l'AC interne" \
  "$(has 'Collector Sandbox CA' "$(issuer https://keycloak.identity.svc:8443/)" && echo oui || echo non)" "oui"
# Certificat réellement servi par PostgreSQL (lu dans le pod : le protocole PostgreSQL négocie TLS à sa façon)
pg_issuer=$("$KUBECTL" exec -n data pg-1 -c postgres -- openssl x509 -noout -issuer -in /controller/certificates/server.crt 2>/dev/null)
result A-07 "certificat de PostgreSQL émis par l'AC interne" "$(has 'Collector Sandbox CA' "$pg_issuer" && echo oui || echo non)" "oui"

echo "== Secrets (R-12)"
result A-13 "Secrets chiffrés au repos dans etcd" \
  "$(KUBECTL=$KUBECTL "$HERE/etcd-secrets.sh" >/dev/null 2>&1 && echo oui || echo non)" "oui"
# Les identifiants des API sont montés en fichiers : aucune variable d'environnement ne doit venir d'un Secret
env_secrets=$("$KUBECTL" get pods -n collector -l app.kubernetes.io/component=api \
  -o jsonpath='{range .items[*].spec.containers[*].env[*]}{.valueFrom.secretKeyRef.name}{" "}{end}' | tr -d ' ')
result A-13 "API : secret en variable d'environnement" "$([[ -z $env_secrets ]] && echo aucun || echo "$env_secrets")" "aucun"

echo "== Exposition externe (via Traefik)"
"$KUBECTL" port-forward -n ingress svc/traefik 8443:443 >/dev/null 2>&1 & PF=$!
sleep 4
R=(-sk --resolve collector.local:8443:127.0.0.1 --resolve auth.collector.local:8443:127.0.0.1)
A=https://auth.collector.local:8443; C=https://collector.local:8443
TOKEN_URL=$A/realms/collector/protocol/openid-connect/token
code() { curl "${R[@]}" -o /dev/null -w '%{http_code}' "$@"; }

out=$(curl "${R[@]}" "$TOKEN_URL" -d grant_type=password -d client_id=collector-cli -d username=bob -d password=bob-dev-password)
result A-01 "compte de démo (mot de passe du dépôt public)" "$(has access_token "$out" && echo accepté || echo refusé)" "refusé"
out=$(curl "${R[@]}" -D - -o /dev/null "$A/realms/collector/protocol/openid-connect/auth?client_id=collector-web&response_type=code&scope=openid&code_challenge=x&code_challenge_method=S256&redirect_uri=http%3A%2F%2Flocalhost%3A5261%2Fx")
result A-12 "redirect_uri http://localhost acceptée en cluster" "$(has '^location: http://localhost' "$out" && echo acceptée || echo refusée)" "refusée"
result A-00 "console d'admin Keycloak (/admin/)" "$(code "$A/admin/")" "404"
result A-00 "realm master (/realms/master/)"     "$(code "$A/realms/master/")" "404"
result A-00 "sonde de santé (/health/ready)"     "$(code "$C/health/ready")" "404"
result A-00 "document OpenAPI"                   "$(code "$C/openapi/v1.json")" "404"
result A-00 "traversée de chemin (%2e%2e)"       "$(code --path-as-is "$C/api/items/%2e%2e/%2e%2e/health/ready")" "404"
result A-00 "TLS <= 1.1 refusé"                  "$(code --tls-max 1.1 "$C/api/items")" "000"
result A-00 "erreur 500 sur NUL (constat ZAP)"   "$(code "$C/api/items?category=%00")" "400"
kill "$PF" 2>/dev/null; PF=

echo "== Limitation de débit (rafale de 1 500 requêtes depuis le cluster)"
IP=$("$KUBECTL" get svc traefik -n ingress -o jsonpath='{.spec.clusterIP}')
limited=$(in_pod default "curl -sk -Z --parallel-max 100 --resolve collector.local:443:$IP -o /dev/null -w '%{http_code}\n' 'https://collector.local/api/items?n=[1-1500]' | grep -c 429")
result A-00 "réponses 429 présentes" "$([[ ${limited:-0} -gt 0 ]] && echo oui || echo non)" "oui"
echo "  ($limited réponses 429 sur 1 500)"

echo
echo "Écarts par rapport à la cible : $ecarts"
[[ $ecarts -eq 0 ]]
