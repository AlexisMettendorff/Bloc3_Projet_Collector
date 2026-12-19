# Keycloak pré-compilé (pratique recommandée en production) :
# - les options de build (base PostgreSQL, santé, métriques) sont figées dans l'image par "kc.sh build" ;
# - le conteneur démarre avec "start --optimized" : plus de recompilation au démarrage, donc plus besoin d'écrire
#   dans /opt/keycloak/lib, ce qui permet un système de fichiers racine en lecture seule (Trivy KSV-0014) ;
# - démarrage plus rapide (pas de phase d'augmentation Quarkus).
FROM quay.io/keycloak/keycloak:26.8.3 AS builder
ENV KC_DB=postgres \
    KC_HEALTH_ENABLED=true \
    KC_METRICS_ENABLED=true
RUN /opt/keycloak/bin/kc.sh build

FROM quay.io/keycloak/keycloak:26.8.3
LABEL org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector" \
      org.opencontainers.image.description="Keycloak 26.8.3 pré-compilé pour Collector.shop (PostgreSQL, health, metrics)"
COPY --from=builder /opt/keycloak/ /opt/keycloak/
# Utilisateur non-root de l'image officielle, rendu explicite (Trivy DS-0002)
USER 1000
ENTRYPOINT ["/opt/keycloak/bin/kc.sh"]
