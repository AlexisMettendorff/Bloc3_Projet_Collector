#!/usr/bin/env bash
# R-12 (docs/08) : rotation d'un mot de passe applicatif SANS redémarrer les pods.
#
#   1. un nouveau mot de passe aléatoire est écrit dans les deux copies du Secret :
#      côté serveur (data/<service>-db-credentials ou messaging/<service>-amqp-credentials) et côté application
#      (collector/<service>-db ou collector/<service>-amqp) ;
#   2. le serveur l'applique : CNPG modifie le rôle PostgreSQL (rôles gérés de 10-postgres.yaml), l'opérateur
#      de topologie modifie l'utilisateur RabbitMQ ;
#   3. le kubelet met à jour les fichiers montés dans les pods ; les API relisent le mot de passe à chaque
#      nouvelle connexion (SecretFiles), les connexions déjà ouvertes restent valides ;
#   4. avec --reconnect, les connexions existantes sont fermées côté serveur pour prouver que les nouvelles
#      s'ouvrent avec le nouveau mot de passe ; les pods doivent rester prêts, sans redémarrage.
#
# Limite : entre les étapes 2 et 3 (quelques secondes), une NOUVELLE connexion peut être refusée. Les pools
# gardent leurs connexions ouvertes, ce qui masque cette fenêtre en pratique. Rotation strictement sans
# coupure : deux comptes utilisés en alternance (prévu avec le coffre-fort de secrets, voir docs/08).
#
# Usage : deploy/k8s/rotate-credentials.sh <catalog|notifications> <db|amqp> [--reconnect]
set -euo pipefail

KUBECTL=${KUBECTL:-kubectl}
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; fi
service=${1:?service : catalog ou notifications}
kind=${2:?type : db ou amqp}
reconnect=${3:-}
[[ $service =~ ^(catalog|notifications)$ && $kind =~ ^(db|amqp)$ ]] || { echo "arguments invalides" >&2; exit 2; }

if [[ $kind == db ]]; then
  server_ns=data; server_secret=$service-db-credentials; user=${service}_app
else
  server_ns=messaging; server_secret=$service-amqp-credentials; user=$service
fi
app_secret=$service-$kind

# Remplace la valeur « password » d'un Secret par l'entrée standard (aucun mot de passe en argument de commande)
set_password() { # $1 = namespace, $2 = Secret
  "$KUBECTL" get secret "$2" -n "$1" -o json |
    sed -E "s|(\"password\": \")[^\"]*|\1$b64|" |
    "$KUBECTL" replace -f - >/dev/null
}

restarts() { "$KUBECTL" get pods -n collector -l "app.kubernetes.io/name=$service-api" \
  -o jsonpath='{range .items[*]}{.metadata.name}={.status.containerStatuses[0].restartCount} {end}'; }
before=$(restarts)

echo "== 1. Nouveau mot de passe pour $user ($kind)"
password=$(LC_ALL=C tr -dc 'A-HJ-NP-Za-km-z2-9' </dev/urandom | head -c 32 || true)
b64=$(printf '%s' "$password" | base64 | tr -d '\n')
unset password
set_password "$server_ns" "$server_secret"
set_password collector "$app_secret"
unset b64

echo "== 2. Application par le serveur"
if [[ $kind == db ]]; then
  # CNPG note la version du Secret qu'il a appliquée à chaque rôle géré
  version=$("$KUBECTL" get secret "$server_secret" -n data -o jsonpath='{.metadata.resourceVersion}')
  for _ in $(seq 30); do
    applied=$("$KUBECTL" get cluster pg -n data -o jsonpath="{.status.managedRolesStatus.passwordStatus.$user.resourceVersion}")
    [[ $applied == "$version" ]] && break
    sleep 2
  done
  [[ $applied == "$version" ]] || { echo "  CNPG n'a pas appliqué le mot de passe" >&2; exit 1; }
  echo "  rôle $user mis à jour par CNPG"
else
  # L'opérateur de topologie réconcilie l'utilisateur dès que le Secret change
  for _ in $(seq 30); do
    ready=$("$KUBECTL" get user.rabbitmq.com "$service" -n messaging -o jsonpath='{.status.conditions[?(@.type=="Ready")].status}')
    [[ $ready == True ]] && break
    sleep 2
  done
  echo "  utilisateur $user réconcilié par l'opérateur de topologie"
fi

if [[ $reconnect == --reconnect ]]; then
  echo "== 3. Propagation des fichiers montés (kubelet), puis fermeture des connexions existantes"
  sleep 75
  if [[ $kind == db ]]; then
    primary=$("$KUBECTL" get cluster pg -n data -o jsonpath='{.status.currentPrimary}')
    closed=$("$KUBECTL" exec -n data "$primary" -c postgres -- psql -tAc \
      "select count(pg_terminate_backend(pid)) from pg_stat_activity where usename = '$user'" | tr -d '\r')
  else
    "$KUBECTL" exec -n messaging rabbitmq-server-0 -c rabbitmq -- \
      rabbitmqctl close_all_user_connections "$user" "rotation R-12" >/dev/null
    closed="toutes"
  fi
  echo "  connexions fermées : $closed"
  sleep 30 # au moins deux sondes de disponibilité, qui ouvrent de nouvelles connexions
  "$KUBECTL" wait pods -n collector -l "app.kubernetes.io/name=$service-api" --for=condition=Ready --timeout=60s >/dev/null
  after=$(restarts)
  echo "  pods (nom=redémarrages) avant : $before"
  echo "  pods (nom=redémarrages) après : $after"
  [[ $before == "$after" ]] || { echo "  un pod a redémarré" >&2; exit 1; }
  echo "  OK : pods prêts, aucun redémarrage"
fi
