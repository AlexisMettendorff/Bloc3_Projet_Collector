#!/usr/bin/env bash
# R-12 (docs/08) : chiffrement au repos des Secrets Kubernetes dans etcd, sur le cluster Minikube.
#
# Sans cette option, etcd stocke les Secrets en clair (base64) : une copie d'etcd ou de ses sauvegardes suffit
# à lire tous les mots de passe. L'API server chiffre ici les Secrets avec secretbox (XSalsa20-Poly1305) avant
# de les écrire.
#
# Étapes, toutes idempotentes :
#   1. génère une clé aléatoire de 32 octets, HORS du dépôt, dans ~/.minikube/files : Minikube recopie ce
#      dossier dans le nœud à chaque démarrage, si bien que la clé survit à « minikube stop/start » ;
#   2. ajoute l'option --encryption-provider-config à l'API server par « minikube start --extra-config » :
#      enregistrée dans le profil, elle n'est pas perdue au prochain démarrage (sinon l'API server ne
#      pourrait plus relire aucun Secret) ;
#   3. réécrit tous les Secrets existants pour qu'ils soient chiffrés ;
#   4. vérifie directement dans etcd qu'aucun Secret n'y reste en clair.
#
# Limite du bac à sable : la clé est sur le même nœud qu'etcd. Elle protège les copies et sauvegardes d'etcd,
# pas un attaquant administrateur du nœud. En production : chiffrement KMS v2, clé dans le coffre du
# fournisseur (Azure Key Vault), natif sur les offres Kubernetes managées.
#
# Usage (bash ou Git Bash) : deploy/k8s/platform/encrypt-secrets.sh
# Variables : PROFILE (collector-sandbox), KUBECTL (kubectl), MINIKUBE_HOME (~/.minikube).
set -euo pipefail

PROFILE=${PROFILE:-collector-sandbox}
KUBECTL=${KUBECTL:-kubectl}
MK_HOME=${MINIKUBE_HOME:-$HOME/.minikube}
NODE_PATH=/var/lib/minikube/certs/encryption/config.yaml   # dossier déjà monté dans le pod de l'API server
HOST_FILE=$MK_HOME/files$NODE_PATH
if [[ -n "${MSYSTEM:-}" ]]; then export MSYS_NO_PATHCONV=1; fi

echo "== 1. Clé de chiffrement"
if [[ -f "$HOST_FILE" ]]; then
  echo "  clé existante conservée ($HOST_FILE)"
else
  mkdir -p "$(dirname "$HOST_FILE")"
  umask 077
  key=$(head -c 32 /dev/urandom | base64 | tr -d '\n')
  # identity en second : l'API server relit les Secrets encore en clair, puis les réécrit chiffrés (étape 3)
  cat >"$HOST_FILE" <<EOF
apiVersion: apiserver.config.k8s.io/v1
kind: EncryptionConfiguration
resources:
  - resources: [secrets]
    providers:
      - secretbox:
          keys:
            - name: key1
              secret: $key
      - identity: {}
EOF
  unset key
  echo "  clé générée ($HOST_FILE)"
fi

echo "== 2. Option de l'API server"
if minikube -p "$PROFILE" ssh -- "sudo grep -q encryption-provider-config /etc/kubernetes/manifests/kube-apiserver.yaml"; then
  echo "  déjà active"
else
  # « minikube start » sur un cluster existant ne redémarre que le plan de contrôle ; les pods continuent
  minikube start -p "$PROFILE" --extra-config="apiserver.encryption-provider-config=$NODE_PATH"
  minikube -p "$PROFILE" ssh -- "sudo grep -q encryption-provider-config /etc/kubernetes/manifests/kube-apiserver.yaml"
  echo "  activée"
fi
# Minikube recopie le fichier en 644 : seul root (l'API server) doit lire la clé
minikube -p "$PROFILE" ssh -- "sudo chmod 600 $NODE_PATH"
for _ in $(seq 60); do "$KUBECTL" get --raw /readyz >/dev/null 2>&1 && break; sleep 5; done

echo "== 3. Réécriture des Secrets existants"
# Une réécriture concurrente (opérateur qui met à jour un Secret) échoue en conflit : on retente
for attempt in 1 2 3; do
  if "$KUBECTL" get secrets -A -o json | "$KUBECTL" replace -f - >/dev/null; then break; fi
  [[ $attempt -eq 3 ]] && { echo "  réécriture incomplète" >&2; exit 1; }
  sleep 5
done
echo "  $("$KUBECTL" get secrets -A --no-headers | wc -l | tr -d ' ') Secrets réécrits"

echo "== 4. Vérification dans etcd"
"$(dirname "$0")/../../audit/etcd-secrets.sh"
