#!/bin/bash
# Boucle d'écriture pendant le test de bascule.
# Une ligne par tentative : <horodatage ms> OK|KO <id inséré ou erreur>
# Usage (dans un pod disposant de psql) : PGPASSWORD=... ./failover-writer.sh <durée_s>
DURATION=${1:-60}
END=$(( $(date +%s) + DURATION ))
psql -h pg-rw -U catalog_app -d catalog -qtAc \
  "create table if not exists failover_probe(id bigserial primary key, ts timestamptz default now());" >/dev/null
while [ "$(date +%s)" -lt "$END" ]; do
  NOW=$(date +%s%3N)
  if R=$(PGCONNECT_TIMEOUT=1 psql -h pg-rw -U catalog_app -d catalog -qtAc \
      "insert into failover_probe default values returning id;" 2>&1); then
    echo "$NOW OK $R"
  else
    echo "$NOW KO $(echo "$R" | head -1)"
  fi
  sleep 0.2
done
