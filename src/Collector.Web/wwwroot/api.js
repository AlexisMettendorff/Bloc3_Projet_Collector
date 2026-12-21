// Appels aux API Catalog et Notifications, servies par le même Ingress (même origine : aucun CORS à ouvrir).
import { accessToken, forget } from "./auth.js";

export class ApiError extends Error {
  constructor(status, message, fieldErrors = {}) {
    super(message);
    this.status = status;
    this.fieldErrors = fieldErrors;
  }
}

const MESSAGES = {
  401: "Session expirée : reconnectez-vous.",
  403: "Action réservée à un autre profil (vendeur, acheteur ou propriétaire de l'article).",
  404: "Élément introuvable.",
  429: "Trop de requêtes : réessayez dans quelques secondes.",
};

async function errorFrom(response, hadToken) {
  if (response.status === 401 && hadToken) forget();
  let body = null;
  try {
    body = await response.json();
  } catch {
    // Corps vide ou non JSON : message générique selon le statut
  }
  // Problem Details (validation : { errors: { champ: [messages] } }) ou message texte (conflit)
  const fieldErrors = body?.errors ?? {};
  const message = typeof body === "string"
    ? body
    : MESSAGES[response.status] ?? body?.title ?? `Service indisponible (${response.status}).`;
  return new ApiError(response.status, message, fieldErrors);
}

export async function api(method, path, body) {
  const headers = { Accept: "application/json" };
  const token = await accessToken();
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body !== undefined) headers["Content-Type"] = "application/json";

  const response = await fetch(path, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    credentials: "omit",
    cache: "no-store",
  });
  if (!response.ok) throw await errorFrom(response, Boolean(token));
  return response.status === 204 ? null : response.json();
}

export const get = (path) => api("GET", path);
