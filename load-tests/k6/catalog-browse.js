// Scénario « navigation dans le catalogue » (US-01) : trafic anonyme dominant d'une marketplace.
// Montée progressive du débit pour déclencher l'HPA de catalog-api, puis palier et redescente.
// Seuils = objectifs de l'indicateur 4 (docs/01-indicateurs-qualite.md) : k6 échoue s'ils ne sont pas tenus.
import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://catalog-api.collector.svc';
const PEAK_RATE = Number(__ENV.PEAK_RATE || 150);
const CATEGORIES = ['baskets', 'figurines', 'posters', 'cassettes-video', ''];

export const options = {
  scenarios: {
    browse: {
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
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<300'],   // lecture catalogue : p95 < 300 ms
    checks: ['rate>0.99'],
  },
  summaryTrendStats: ['avg', 'p(50)', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

export default function () {
  const category = CATEGORIES[Math.floor(Math.random() * CATEGORIES.length)];
  const page = 1 + Math.floor(Math.random() * 3);
  const query = category ? `?category=${category}&page=${page}` : `?page=${page}`;

  const list = http.get(`${BASE_URL}/api/items${query}`, { tags: { name: 'GET /api/items' } });
  check(list, { 'liste : 200': (r) => r.status === 200 });

  // Un visiteur sur deux ouvre la fiche d'un article de la page
  if (list.status === 200 && Math.random() < 0.5) {
    const items = list.json('items') || [];
    if (items.length > 0) {
      const id = items[Math.floor(Math.random() * items.length)].id;
      const detail = http.get(`${BASE_URL}/api/items/${id}`, { tags: { name: 'GET /api/items/{id}' } });
      check(detail, { 'fiche : 200': (r) => r.status === 200 });
    }
  }
}
