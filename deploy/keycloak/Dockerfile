# Keycloak pré-compilé (pratique recommandée en production) :
# - les options de build (base PostgreSQL, santé, métriques, métriques d'événements) sont figées dans l'image par "kc.sh build" ;
# - le conteneur démarre avec "start --optimized" : plus de recompilation au démarrage, donc plus besoin d'écrire
#   dans /opt/keycloak/lib, ce qui permet un système de fichiers racine en lecture seule (Trivy KSV-0014) ;
# - démarrage plus rapide (pas de phase d'augmentation Quarkus).
# Image de base épinglée par empreinte (R-09), tenue à jour par Dependabot
FROM quay.io/keycloak/keycloak:26.8.3@sha256:d4b6ba7b426d96b94d4b47d631d6eaa435c86a4857785491522aec92c51bc222 AS builder
ENV KC_DB=postgres \
    KC_HEALTH_ENABLED=true \
    KC_METRICS_ENABLED=true \
    # Compteur keycloak_user_events_total (connexions, échecs, verrouillages) pour les alertes (R-08)
    KC_FEATURES=user-event-metrics \
    KC_EVENT_METRICS_USER_ENABLED=true
RUN /opt/keycloak/bin/kc.sh build

FROM quay.io/keycloak/keycloak:26.8.3@sha256:d4b6ba7b426d96b94d4b47d631d6eaa435c86a4857785491522aec92c51bc222
LABEL org.opencontainers.image.source="https://github.com/AlexisMettendorff/Bloc3_Projet_Collector" \
      org.opencontainers.image.description="Keycloak 26.8.3 pré-compilé pour Collector.shop (PostgreSQL, health, metrics, user event metrics)"
COPY --from=builder /opt/keycloak/ /opt/keycloak/
# Utilisateur non-root de l'image officielle, rendu explicite (Trivy DS-0002)
USER 1000
ENTRYPOINT ["/opt/keycloak/bin/kc.sh"]
