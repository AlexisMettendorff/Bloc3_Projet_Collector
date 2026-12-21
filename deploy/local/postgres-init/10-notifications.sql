-- Base du service Notifications, avec son propre utilisateur : aucun service ne lit la base d'un autre.
-- Exécuté une seule fois, à la création du volume PostgreSQL (docker-entrypoint-initdb.d).
CREATE ROLE notifications_app LOGIN PASSWORD 'dev-only-notifications-pwd';
CREATE DATABASE notifications OWNER notifications_app;
