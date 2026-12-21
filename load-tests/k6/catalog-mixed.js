// Scénario mixte de l'indicateur 4 (docs/01) : 80 % de lectures anonymes, 20 % d'écritures authentifiées.
//   - lecture : liste filtrée du catalogue, puis fiche d'un article une fois sur deux (comme catalog-browse.js) ;
//   - écriture : création d'un article (US-02, détecteur RG-07 compris) ou baisse de prix d'un article du même
//     vendeur (US-04 : historique, événement dans l'outbox, transaction).
// Les vendeurs sont des comptes temporaires créés par run-write-test.sh. Ils se connectent comme le front :
// Authorization Code + PKCE sur Keycloak, via Traefik (le realm du cluster n'a plus de client à mot de passe
// direct, R-01). Les API sont appelées directement sur leur Service, comme pour la lecture.
// Seuils = objectifs de l'indicateur 4 : k6 échoue s'ils ne sont pas tenus.
import http from 'k6/http';
import { check, sleep } from 'k6';
import crypto from 'k6/crypto';
import encoding from 'k6/encoding';
import { Counter } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://catalog-api.collector.svc';
const PEAK_RATE = Number(__ENV.PEAK_RATE || 100);
const WRITE_RATIO = Number(__ENV.WRITE_RATIO || 0.2);
const USER_PREFIX = __ENV.USER_PREFIX;
const USER_COUNT = Number(__ENV.USER_COUNT || 80);
const USER_PASSWORD = __ENV.USER_PASSWORD;
const AUTH = 'https://auth.collector.local';
const REDIRECT_URI = 'https://collector.local/';
const TOKEN_URL = `${AUTH}/realms/collector/protocol/openid-connect/token`;
const CATEGORIES = ['baskets', 'figurines', 'posters', 'cassettes-video', ''];

const authFailures = new Counter('auth_failures');

export const options = {
  // auth.collector.local -> Service Traefik (adresse fournie par run-write-test.sh). Certificat émis par l'AC
  // interne du bac à sable, que k6 ne sait pas charger : vérification désactivée, pour ce test seulement
  hosts: { 'auth.collector.local': __ENV.TRAEFIK_IP },
  insecureSkipTLSVerify: true,
  setupTimeout: '5m',
  scenarios: {
    mixed: {
      executor: 'ramping-arrival-rate',
      startRate: 10,
      timeUnit: '1s',
      preAllocatedVUs: 50,
      maxVUs: 300,
      stages: [
        { duration: '1m', target: PEAK_RATE },   // montée
        { duration: '3m', target: PEAK_RATE },   // palier : l'HPA ajoute des réplicas
        { duration: '1m', target: 10 },          // redescente
      ],
    },
  },
  thresholds: {
    'http_req_duration{kind:write}': ['p(95)<500'],   // écriture : p95 < 500 ms
    // Détail par type d'écriture, pour le rapport
    'http_req_duration{name:POST /api/items}': ['p(95)<500'],
    'http_req_duration{name:PATCH /api/items/{id}/price}': ['p(95)<500'],
    'http_req_duration{kind:read}': ['p(95)<300'],    // lecture : p95 < 300 ms
    'http_req_failed{kind:write}': ['rate<0.01'],
    'http_req_failed{kind:read}': ['rate<0.01'],
    checks: ['rate>0.99'],
    auth_failures: ['count==0'],
  },
  summaryTrendStats: ['avg', 'p(50)', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

const now = () => Date.now() / 1000;

function session(tokens) {
  // Rafraîchissement étalé (entre 60 et 180 s avant l'expiration) : pas de rafale sur Keycloak
  return { access: tokens.access_token, refresh: tokens.refresh_token,
    refreshAt: now() + tokens.expires_in - 60 - Math.random() * 120 };
}

// Connexion Authorization Code + PKCE (S256), comme le front
function login(username) {
  // Pot à cookies neuf : sinon Keycloak reconnaît la session SSO du vendeur précédent et saute le formulaire
  const jar = new http.CookieJar();
  const verifier = encoding.b64encode(crypto.randomBytes(48), 'rawurl');
  const challenge = crypto.sha256(verifier, 'base64rawurl');
  const page = http.get(`${AUTH}/realms/collector/protocol/openid-connect/auth?client_id=collector-web`
    + `&response_type=code&scope=openid&state=k6&redirect_uri=${encodeURIComponent(REDIRECT_URI)}`
    + `&code_challenge=${challenge}&code_challenge_method=S256`, { jar, redirects: 0, tags: { kind: 'auth' } });
  if (page.status !== 200) return null;
  const action = page.html('form#kc-form-login').attr('action');
  if (!action) return null;
  const form = http.post(action, { username, password: USER_PASSWORD, credentialId: '' },
    { jar, redirects: 0, tags: { kind: 'auth' } });
  const code = /[?&]code=([^&]+)/.exec(form.headers.Location || '');
  if (!code) return null;
  const token = http.post(TOKEN_URL, { grant_type: 'authorization_code', client_id: 'collector-web',
    code: decodeURIComponent(code[1]), redirect_uri: REDIRECT_URI, code_verifier: verifier }, { tags: { kind: 'auth' } });
  return token.status === 200 ? session(token.json()) : null;
}

export function setup() {
  const sessions = [];
  for (let i = 1; i <= USER_COUNT; i++) {
    const s = login(`${USER_PREFIX}-${i}`);
    if (!s) throw new Error(`connexion impossible pour ${USER_PREFIX}-${i}`);
    sessions.push(s);
    sleep(0.1); // sous la limite de débit de Traefik sur Keycloak (20 req/s par IP)
  }
  return { sessions };
}

// État propre à chaque VU : session de son vendeur, articles qu'il a créés
let current = null;
const ownItems = [];

function bearer(data) {
  if (!current) current = Object.assign({}, data.sessions[(__VU - 1) % data.sessions.length]);
  if (now() > current.refreshAt) {
    const res = http.post(TOKEN_URL, { grant_type: 'refresh_token', client_id: 'collector-web',
      refresh_token: current.refresh }, { tags: { kind: 'auth' } });
    if (res.status === 200) current = session(res.json());
    else authFailures.add(1);
  }
  return { Authorization: `Bearer ${current.access}`, 'Content-Type': 'application/json' };
}

function browse() {
  const category = CATEGORIES[Math.floor(Math.random() * CATEGORIES.length)];
  const page = 1 + Math.floor(Math.random() * 3);
  const query = category ? `?category=${category}&page=${page}` : `?page=${page}`;
  const list = http.get(`${BASE_URL}/api/items${query}`, { tags: { name: 'GET /api/items', kind: 'read' } });
  check(list, { 'liste : 200': (r) => r.status === 200 });
  if (list.status === 200 && Math.random() < 0.5) {
    const items = list.json('items') || [];
    if (items.length > 0) {
      const id = items[Math.floor(Math.random() * items.length)].id;
      const detail = http.get(`${BASE_URL}/api/items/${id}`, { tags: { name: 'GET /api/items/{id}', kind: 'read' } });
      check(detail, { 'fiche : 200': (r) => r.status === 200 });
    }
  }
}

function createItem(data) {
  const price = 20 + Math.floor(Math.random() * 180);
  const res = http.post(`${BASE_URL}/api/items`, JSON.stringify({
    title: `[k6] Figurine de collection ${__VU}-${__ITER}`,
    description: 'Article créé par le test de charge en écriture. Figurine en bon état, vendue avec sa boîte.',
    price, shippingCost: 6.5, categorySlug: 'figurines',
    photoUrls: ['https://images.collector.test/k6.jpg'],
  }), { headers: bearer(data), tags: { name: 'POST /api/items', kind: 'write' } });
  check(res, { 'création : 201': (r) => r.status === 201 });
  if (res.status === 201) ownItems.push({ id: res.json('id'), price });
}

function changePrice(data) {
  const item = ownItems[Math.floor(Math.random() * ownItems.length)];
  item.price = Math.max(5, item.price - 1 - Math.floor(Math.random() * 5));
  const res = http.patch(`${BASE_URL}/api/items/${item.id}/price`, JSON.stringify({ newPrice: item.price }),
    { headers: bearer(data), tags: { name: 'PATCH /api/items/{id}/price', kind: 'write' } });
  check(res, { 'changement de prix : 200': (r) => r.status === 200 });
}

export default function (data) {
  const r = Math.random();
  if (r >= WRITE_RATIO) browse();
  else if (r < WRITE_RATIO / 2 || ownItems.length === 0) createItem(data);
  else changePrice(data);
}
