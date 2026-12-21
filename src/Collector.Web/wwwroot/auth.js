// Connexion OIDC : Authorization Code + PKCE (S256) auprès de Keycloak, client public « collector-web ».
// Aucune bibliothèque tierce : moins de code à auditer, aucune dépendance npm.
//
// Stockage des jetons : sessionStorage (limité à l'onglet, effacé à sa fermeture), jamais localStorage.
// Le risque principal d'un stockage côté navigateur est le vol par XSS : il est réduit par la politique de contenu
// (aucun script en ligne ni externe, Trusted Types) et par l'absence de tout « puits » HTML dans le code.

const SESSION_KEY = "collector.session";
const PENDING_KEY = "collector.pending-login";
const REFRESH_MARGIN_S = 30;

let config;
let session = readJson(sessionStorage, SESSION_KEY);

function readJson(storage, key) {
  try {
    return JSON.parse(storage.getItem(key) ?? "null");
  } catch {
    return null;
  }
}

function base64Url(bytes) {
  let binary = "";
  for (const b of bytes) binary += String.fromCodePoint(b);
  return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
}

function randomString(byteCount = 32) {
  return base64Url(crypto.getRandomValues(new Uint8Array(byteCount)));
}

async function sha256(text) {
  return new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text)));
}

// Lecture des revendications d'un JWT. Pas de vérification de signature ici : les jetons viennent directement du
// point de terminaison « token » de Keycloak, en HTTPS (OIDC Core § 3.1.3.7). Ce sont les API qui vérifient la
// signature, l'émetteur, l'audience et l'expiration de chaque jeton reçu.
function claims(jwt) {
  const payload = jwt.split(".")[1].replaceAll("-", "+").replaceAll("_", "/");
  const json = new TextDecoder().decode(Uint8Array.from(atob(payload), (c) => c.codePointAt(0)));
  return JSON.parse(json);
}

function endpoint(name) {
  return `${config.authority}/protocol/openid-connect/${name}`;
}

function redirectUri() {
  return `${location.origin}/`;
}

function store(tokens) {
  const access = claims(tokens.access_token);
  session = {
    accessToken: tokens.access_token,
    refreshToken: tokens.refresh_token ?? null,
    idToken: tokens.id_token ?? session?.idToken ?? null,
    expiresAt: access.exp,
    user: {
      id: access.sub,
      name: access.preferred_username ?? "utilisateur",
      roles: Array.isArray(access.roles) ? access.roles : [],
    },
  };
  sessionStorage.setItem(SESSION_KEY, JSON.stringify(session));
}

function clear() {
  session = null;
  sessionStorage.removeItem(SESSION_KEY);
}

async function tokenRequest(parameters) {
  const response = await fetch(endpoint("token"), {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({ client_id: config.clientId, ...parameters }),
    credentials: "omit",
  });
  if (!response.ok) throw new Error(`Keycloak a refusé la demande de jeton (${response.status})`);
  return response.json();
}

/** Charge la configuration publique et termine une connexion en cours (retour de Keycloak avec ?code=…). */
export async function initAuth() {
  config = await (await fetch("/config.json", { cache: "no-store" })).json();

  const params = new URLSearchParams(location.search);
  if (!params.has("code") && !params.has("error")) return null;

  const pending = readJson(sessionStorage, PENDING_KEY);
  sessionStorage.removeItem(PENDING_KEY);
  const returnTo = pending?.returnTo ?? "#/";
  // Le code n'est utilisable qu'une fois : on le retire de l'URL et de l'historique
  history.replaceState(null, "", `/${returnTo}`);

  if (params.has("error")) throw new Error(`Connexion interrompue : ${params.get("error_description") ?? params.get("error")}`);
  // Protection CSRF : la réponse doit correspondre à la demande émise par cet onglet
  if (!pending || params.get("state") !== pending.state) throw new Error("Réponse de connexion inattendue (state).");

  const tokens = await tokenRequest({
    grant_type: "authorization_code",
    code: params.get("code"),
    redirect_uri: redirectUri(),
    code_verifier: pending.verifier,
  });
  if (tokens.id_token && claims(tokens.id_token).nonce !== pending.nonce) throw new Error("Jeton d'identité rejoué (nonce).");
  store(tokens);
  return returnTo;
}

/** Redirige vers la page de connexion Keycloak. */
export async function login() {
  const verifier = randomString(48);
  const pending = { verifier, state: randomString(), nonce: randomString(), returnTo: location.hash || "#/" };
  sessionStorage.setItem(PENDING_KEY, JSON.stringify(pending));

  const url = new URL(endpoint("auth"));
  url.search = new URLSearchParams({
    client_id: config.clientId,
    response_type: "code",
    scope: "openid",
    redirect_uri: redirectUri(),
    state: pending.state,
    nonce: pending.nonce,
    code_challenge: base64Url(await sha256(verifier)),
    code_challenge_method: "S256",
  }).toString();
  location.assign(url);
}

/** Ferme la session locale puis la session Keycloak (déconnexion unique). */
export function logout() {
  const idToken = session?.idToken;
  clear();
  const url = new URL(endpoint("logout"));
  url.search = new URLSearchParams({
    client_id: config.clientId,
    post_logout_redirect_uri: redirectUri(),
    ...(idToken ? { id_token_hint: idToken } : {}),
  }).toString();
  location.assign(url);
}

/** Utilisateur connecté (identifiant, pseudonyme, rôles) ou null. */
export function currentUser() {
  return session?.user ?? null;
}

export function hasRole(role) {
  return currentUser()?.roles.includes(role) ?? false;
}

/** Jeton d'accès valide, renouvelé si besoin (durée de vie de 5 min dans le realm) ; null si non connecté. */
export async function accessToken() {
  if (!session) return null;
  if (session.expiresAt - REFRESH_MARGIN_S > Date.now() / 1000) return session.accessToken;
  if (!session.refreshToken) {
    clear();
    return null;
  }
  try {
    store(await tokenRequest({ grant_type: "refresh_token", refresh_token: session.refreshToken }));
    return session.accessToken;
  } catch {
    // Session Keycloak expirée (30 min d'inactivité) ou révoquée : nouvelle connexion nécessaire
    clear();
    return null;
  }
}

/** Oublie la session locale (jeton refusé par une API). */
export function forget() {
  clear();
}
