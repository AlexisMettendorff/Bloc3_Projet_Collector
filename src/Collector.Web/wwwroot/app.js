// Front de démonstration de Collector.shop : catalogue (US-01), mise en vente et contrôle automatique (US-02/03),
// changement de prix (US-04), suivi d'un article (US-05) et alertes de prix (US-06).
// Routage dans l'URL après « # » : le serveur ne connaît que « / », tout autre chemin répond 404.
// Le DOM est construit élément par élément (textContent) : aucune donnée de l'API n'est interprétée comme du HTML.
import { initAuth, login, logout, currentUser, hasRole } from "./auth.js";
import { api, get, ApiError } from "./api.js";

const PAGE_SIZE = 12;
const POLL_INTERVAL_MS = 4000;
const SVG_NS = "http://www.w3.org/2000/svg";
const CATEGORY_ICONS = new Set(["baskets", "figurines", "posters", "cassettes-video"]);
const NEON_HUES = [186, 328, 56, 276, 152];

const view = document.getElementById("view");
const badge = document.getElementById("alert-badge");
let categories = new Map();

// ---------------------------------------------------------------------------------------------------------------
// Construction du DOM
function h(tag, attrs = {}, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(attrs)) {
    if (value === undefined || value === null || value === false) continue;
    if (key === "class") el.className = value;
    else if (key.startsWith("on")) el.addEventListener(key.slice(2), value);
    else el.setAttribute(key, value === true ? "" : String(value));
  }
  el.append(...children.flat().filter((c) => c !== null && c !== undefined && c !== false));
  return el;
}

function icon(name, className = "icon") {
  const svg = document.createElementNS(SVG_NS, "svg");
  svg.setAttribute("class", className);
  svg.setAttribute("aria-hidden", "true");
  const use = document.createElementNS(SVG_NS, "use");
  use.setAttribute("href", `#i-${CATEGORY_ICONS.has(name) ? name : "generic"}`);
  svg.append(use);
  return svg;
}

// Deux teintes néon dérivées de l'identifiant : chaque article garde le même visuel d'une page à l'autre
function hues(id) {
  let x = 7;
  for (const c of id) x = (x * 31 + c.codePointAt(0)) >>> 0;
  const first = NEON_HUES[x % NEON_HUES.length];
  const second = NEON_HUES[(x >>> 4) % NEON_HUES.length];
  return [first, second === first ? NEON_HUES[(x + 1) % NEON_HUES.length] : second];
}

function art(id, categorySlug, { compact = false } = {}) {
  const el = h("div", { class: "art" }, icon(categorySlug),
    compact ? null : h("span", { class: "art-tag" }, categoryName(categorySlug)),
    // Fin de l'identifiant : le début d'un UUID v7 est un horodatage, commun aux articles créés ensemble
    compact ? null : h("span", { class: "art-serial" }, `#${id.slice(-8).toUpperCase()}`));
  const [first, second] = hues(id);
  el.style.setProperty("--h1", first);
  el.style.setProperty("--h2", second);
  return el;
}

const categoryName = (slug) => categories.get(slug) ?? slug ?? "Objet";

const money = (value, currency = "EUR") =>
  new Intl.NumberFormat("fr-FR", { style: "currency", currency }).format(value);

const dateTime = (value) =>
  new Intl.DateTimeFormat("fr-FR", { dateStyle: "medium", timeStyle: "short" }).format(new Date(value));

function toast(title, text, kind = "", href = null) {
  const box = h(href ? "a" : "div", { class: `toast ${kind ? `toast-${kind}` : ""}`, href }, h("strong", {}, title), h("span", {}, text));
  document.getElementById("toasts").append(box);
  setTimeout(() => box.remove(), 7000);
}

function notice(title, text, kind = "", ...actions) {
  return h("section", { class: `notice ${kind ? `notice-${kind}` : ""}` }, h("h2", {}, title), h("p", {}, text), ...actions);
}

const loginButton = (label = "Connexion") =>
  h("button", { type: "button", class: "btn btn-cyan", onclick: () => login() }, label);

// Page réservée à un rôle : invitation à se connecter, ou explication si le compte n'a pas ce rôle
function requireRole(role, label) {
  if (!currentUser()) return notice("Connexion requise", `Cette page est réservée aux ${label}s.`, "warn", loginButton());
  if (!hasRole(role)) return notice("Accès réservé", `Votre compte n'a pas le rôle ${label}.`, "warn");
  return null;
}

function errorNotice(error) {
  if (error instanceof ApiError && error.status === 401) {
    renderSession();
    return notice("Session expirée", error.message, "warn", loginButton("Se reconnecter"));
  }
  if (error instanceof ApiError && error.status === 404) {
    return notice("Introuvable", "Cet article n'existe pas ou n'est pas publié.", "warn", h("a", { href: "#/" }, "Retour au catalogue"));
  }
  return notice("Erreur", error.message ?? String(error), "error");
}

// ---------------------------------------------------------------------------------------------------------------
// Session (en-tête)
function renderSession() {
  const user = currentUser();
  for (const link of document.querySelectorAll("[data-role]")) link.hidden = !hasRole(link.dataset.role);
  const who = document.getElementById("who");
  who.hidden = !user;
  document.getElementById("login-btn").hidden = Boolean(user);
  document.getElementById("logout-btn").hidden = !user;
  if (!user) {
    badge.hidden = true;
    return;
  }
  const roles = user.roles.filter((r) => r === "seller" || r === "buyer")
    .map((r) => h("span", { class: `role role-${r}` }, r === "seller" ? "vendeur" : "acheteur"));
  who.replaceChildren(h("strong", {}, `@${user.name}`), ...roles);
}

// ---------------------------------------------------------------------------------------------------------------
// US-01 : catalogue
async function cataloguePage(params) {
  const category = params.get("category") ?? "";
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "1", 10) || 1);
  const query = new URLSearchParams({ page, pageSize: PAGE_SIZE });
  if (category) query.set("category", category);
  const result = await get(`/api/items?${query}`);

  const link = (slug, p = 1) => {
    const q = new URLSearchParams();
    if (slug) q.set("category", slug);
    if (p > 1) q.set("page", p);
    return `#/${q.size ? `?${q}` : ""}`;
  };
  const chip = (slug, label) => h("button", {
    type: "button", class: "chip", "aria-pressed": String(slug === category),
    onclick: () => { location.hash = link(slug); },
  }, label);

  const hero = h("section", { class: "hero" },
    h("h1", {}, "Objets de collection, ", h("span", { class: "accent" }, "éditions limitées")),
    h("p", {}, "Baskets, figurines, posters dédicacés, cassettes vidéo : chaque annonce passe un contrôle automatique "
      + "avant publication. Suivez un article et soyez alerté dès que son prix change."),
    h("div", { class: "hero-code", "aria-hidden": "true" }, h("div", {}, "SYS://CATALOGUE"), h("div", {}, "PAIEMENT SÉCURISÉ · 5 %")));

  const toolbar = h("div", { class: "toolbar", role: "group", "aria-label": "Filtrer par catégorie" },
    chip("", "Tout"), ...[...categories].map(([slug, name]) => chip(slug, name)),
    h("span", { class: "count" }, `${result.totalCount} article${result.totalCount > 1 ? "s" : ""}`));

  const content = result.items.length === 0
    ? notice("Aucun article", "Aucun article publié dans cette catégorie pour le moment.")
    : h("div", { class: "grid" }, result.items.map((item) =>
      h("a", { class: "card", href: `#/items/${item.id}` },
        art(item.id, item.categorySlug),
        h("div", { class: "card-body" },
          h("span", { class: "card-title" }, item.title),
          h("span", { class: "shipping" }, `+ ${money(item.shippingCost, item.currency)} de port`),
          h("div", { class: "card-meta" },
            h("span", { class: "price" }, money(item.price, item.currency)),
            h("span", { class: "card-seller" }, `@${item.sellerPseudonym}`))))));

  const pages = Math.ceil(result.totalCount / PAGE_SIZE);
  const pager = pages > 1
    ? h("nav", { class: "pager", "aria-label": "Pages" },
      page > 1 ? h("a", { href: link(category, page - 1) }, "← Précédent") : null,
      h("span", {}, `Page ${page} / ${pages}`),
      page < pages ? h("a", { href: link(category, page + 1) }, "Suivant →") : null)
    : null;

  return [hero, toolbar, content, pager];
}

// ---------------------------------------------------------------------------------------------------------------
// Fiche article : suivi (acheteur, US-05) ou espace vendeur (propriétaire, US-04)
const STATUS_LABELS = {
  Published: "Publié",
  ManualReview: "En revue manuelle",
  Rejected: "Refusé",
  PendingReview: "En attente de contrôle",
};

function statusHelp(item) {
  switch (item.status) {
    case "Published": return "Contrôle automatique réussi : l'article est visible dans le catalogue.";
    case "ManualReview": return "Le contrôle automatique a repéré une coordonnée possible (masquée) ou un prix au-dessus du plafond "
      + "de la catégorie : un modérateur doit valider l'annonce avant sa publication (RG-07, RG-08).";
    case "Rejected": return `Annonce refusée par le contrôle automatique. Motif : ${item.rejectionReason ?? "non précisé"} (RG-07).`;
    default: return "Contrôle automatique en cours.";
  }
}

function followPanel(item, following) {
  const button = h("button", {
    type: "button",
    class: following ? "btn btn-ghost" : "btn btn-cyan",
    onclick: async () => {
      button.disabled = true;
      try {
        await api(following ? "DELETE" : "PUT", `/api/subscriptions/items/${item.id}`);
        toast(following ? "Suivi arrêté" : "Article suivi",
          following ? "Plus aucune alerte pour cet article." : "Vous serez alerté à chaque changement de prix.", "ok");
        await route();
      } catch (error) {
        toast("Échec", error.message, "error");
        button.disabled = false;
      }
    },
  }, following ? "Ne plus suivre" : "Suivre cet article");

  return h("section", { class: "panel panel-buyer" },
    h("h2", {}, "Alerte prix"),
    h("p", {}, following
      ? "Vous suivez cet article : chaque changement de prix vous est notifié."
      : "Suivez cet article pour être alerté dès que son prix change."),
    button);
}

function priceForm(item) {
  const input = h("input", { id: "new-price", name: "newPrice", type: "number", min: "0.01", max: "50000", step: "0.01", required: true, value: item.price });
  const error = h("span", { class: "error", hidden: true });
  const submit = h("button", { type: "submit", class: "btn" }, "Modifier le prix");

  const form = h("form", {
    class: "inline-form",
    onsubmit: async (event) => {
      event.preventDefault();
      submit.disabled = true;
      error.hidden = true;
      try {
        const updated = await api("PATCH", `/api/items/${item.id}/price`, { newPrice: Number(input.value) });
        if (updated.price === item.price) {
          toast("Prix inchangé", "Le nouveau prix est identique à l'actuel.");
        } else {
          toast("Prix modifié", `${money(item.price)} → ${money(updated.price)} · les acheteurs qui suivent l'article sont alertés.`, "ok");
        }
        if (updated.status === "ManualReview" && item.status === "Published") {
          toast("Revue manuelle", "Nouveau prix au-dessus du plafond de la catégorie : l'article est retiré du catalogue en attendant un modérateur (RG-08).");
        }
        await route();
      } catch (e) {
        error.textContent = e.fieldErrors?.newPrice?.[0] ?? e.message;
        error.hidden = false;
        submit.disabled = false;
      }
    },
  },
  h("div", { class: "field" }, h("label", { for: "new-price" }, "Nouveau prix (€)"), input, error),
  submit);
  return form;
}

function historyTable(history) {
  if (history.length === 0) return h("p", {}, "Aucun changement de prix pour le moment.");
  return h("table", {},
    h("thead", {}, h("tr", {}, h("th", {}, "Date"), h("th", {}, "Ancien"), h("th", {}, "Nouveau"), h("th", {}, "Écart"))),
    h("tbody", {}, [...history].reverse().map((change) => {
      const delta = change.newPrice - change.oldPrice;
      return h("tr", {},
        h("td", {}, dateTime(change.changedAt)),
        h("td", {}, money(change.oldPrice)),
        h("td", {}, money(change.newPrice)),
        h("td", { class: delta < 0 ? "down" : "up" }, `${delta < 0 ? "▼" : "▲"} ${money(Math.abs(delta))}`));
    })));
}

function ownerPanel(item, history) {
  const editable = item.status === "Published" || item.status === "ManualReview";
  return h("section", { class: "panel panel-seller" },
    h("h2", {}, "Espace vendeur"),
    h("span", { class: `status status-${item.status}` }, STATUS_LABELS[item.status] ?? item.status),
    h("p", {}, statusHelp(item)),
    item.sellerNetAmount == null ? null
      : h("p", {}, "Montant net vendeur (commission de 5 % déduite) : ", h("strong", {}, money(item.sellerNetAmount, item.currency))),
    editable ? priceForm(item) : null,
    h("h2", {}, "Historique des prix"),
    historyTable(history));
}

async function itemPage(_params, id) {
  const item = await get(`/api/items/${id}`);
  const isOwner = item.status !== null && item.status !== undefined;
  const canFollow = !isOwner && hasRole("buyer");
  const [following, history] = await Promise.all([
    canFollow ? get("/api/me/subscriptions").then((subs) => subs.some((s) => s.itemId.toLowerCase() === item.id.toLowerCase())) : null,
    isOwner ? get(`/api/items/${item.id}/price-history`) : null,
  ]);

  let panel = null;
  if (isOwner) panel = ownerPanel(item, history);
  else if (canFollow) panel = followPanel(item, following);
  else if (!currentUser()) {
    panel = h("section", { class: "panel" }, h("h2", {}, "Alerte prix"),
      h("p", {}, "Connectez-vous avec un compte acheteur pour suivre cet article."), loginButton());
  }

  return [
    h("a", { class: "back", href: "#/" }, "← Catalogue"),
    h("article", { class: "detail" },
      art(item.id, item.categorySlug),
      h("div", {},
        h("p", { class: "display shipping" }, categoryName(item.categorySlug)),
        h("h1", {}, item.title),
        h("div", { class: "price price-big" }, money(item.price, item.currency)),
        h("p", { class: "shipping" }, `+ ${money(item.shippingCost, item.currency)} de frais de port`),
        h("p", { class: "description" }, item.description),
        h("dl", { class: "facts" },
          h("dt", {}, "Vendeur"), h("dd", {}, `@${item.sellerPseudonym}`),
          h("dt", {}, "Publié le"), h("dd", {}, item.publishedAt ? dateTime(item.publishedAt) : "non publié"),
          h("dt", {}, "Photos"), h("dd", {}, h("ul", { class: "urls" }, item.photoUrls.map((url) => h("li", {}, url))))),
        panel)),
  ];
}

// ---------------------------------------------------------------------------------------------------------------
// US-02/03 : mise en vente, contrôle automatique côté serveur
const myItemsKey = () => `collector.my-items.${currentUser()?.id}`;

function rememberItem(id) {
  const ids = JSON.parse(localStorage.getItem(myItemsKey()) ?? "[]").filter((x) => x !== id);
  localStorage.setItem(myItemsKey(), JSON.stringify([id, ...ids].slice(0, 50)));
}

const EXAMPLES = {
  conforme: {
    title: "Figurine robot en métal peint, 1984",
    categorySlug: "figurines",
    description: "Robot articulé en métal peint à la main, exemplaire 42 sur 500. Boîte d'origine, notice incluse, "
      + "légères traces d'usure sur le socle.",
    price: "145", shippingCost: "9",
  },
  masquee: {
    title: "Poster de concert dédicacé, tournée 1998",
    categorySlug: "posters",
    description: "Affiche originale signée au feutre argent, conservée à plat. Pour plus de photos, écrivez-moi : "
      + "collec98 arobase mail point com.",
    price: "90", shippingCost: "7",
  },
  claire: {
    title: "Cassette vidéo de science-fiction, boîtier d'origine",
    categorySlug: "cassettes-video",
    description: "Cassette en très bon état, jaquette intacte. Paiement en direct possible, appelez-moi au 06 12 34 56 78.",
    price: "35", shippingCost: "4",
  },
};

function sellPage() {
  const denied = requireRole("seller", "vendeur");
  if (denied) return denied;

  const errors = {};
  const field = (name, label, control, hint) => {
    errors[name] = h("span", { class: "error", id: `${name}-error`, hidden: true });
    control.id = name;
    control.name = name;
    control.setAttribute("aria-describedby", `${name}-error`);
    return h("div", { class: "field" }, h("label", { for: name }, label), control, hint ? h("span", { class: "hint" }, hint) : null, errors[name]);
  };

  const controls = {
    title: h("input", { type: "text", maxlength: "100", required: true }),
    categorySlug: h("select", { required: true }, h("option", { value: "" }, "Choisir…"),
      [...categories].map(([slug, name]) => h("option", { value: slug }, name))),
    description: h("textarea", { maxlength: "2000", required: true }),
    price: h("input", { type: "number", min: "0.01", max: "50000", step: "0.01", required: true }),
    shippingCost: h("input", { type: "number", min: "0", max: "100", step: "0.01", required: true, value: "0" }),
    photoUrls: h("textarea", { rows: "3", required: true }),
  };
  controls.photoUrls.value = "https://images.collector.test/demo/photo-1.jpg";

  const fill = (example) => {
    for (const [key, value] of Object.entries(example)) controls[key].value = value;
  };
  const submit = h("button", { type: "submit", class: "btn" }, "Mettre en vente");

  const form = h("form", {
    novalidate: true,
    onsubmit: async (event) => {
      event.preventDefault();
      for (const [name, span] of Object.entries(errors)) {
        span.hidden = true;
        controls[name].removeAttribute("aria-invalid");
      }
      const number = (value) => (value === "" ? null : Number(value));
      const request = {
        title: controls.title.value,
        description: controls.description.value,
        price: number(controls.price.value),
        shippingCost: number(controls.shippingCost.value),
        categorySlug: controls.categorySlug.value,
        photoUrls: controls.photoUrls.value.split("\n").map((line) => line.trim()).filter(Boolean),
      };
      submit.disabled = true;
      try {
        const created = await api("POST", "/api/items", request);
        rememberItem(created.id);
        const kind = { Published: "ok", Rejected: "error" }[created.status] ?? "";
        toast(`Annonce : ${STATUS_LABELS[created.status] ?? created.status}`, statusHelp(created), kind);
        location.hash = `#/items/${created.id}`;
      } catch (error) {
        submit.disabled = false;
        const fields = Object.entries(error.fieldErrors ?? {});
        for (const [name, messages] of fields) {
          if (!errors[name]) continue;
          errors[name].textContent = messages.join(" ");
          errors[name].hidden = false;
          controls[name].setAttribute("aria-invalid", "true");
        }
        if (fields.length === 0) toast("Échec de la mise en vente", error.message, "error");
      }
    },
  },
  field("title", "Titre", controls.title, "5 à 100 caractères"),
  h("div", { class: "field-row" },
    field("categorySlug", "Catégorie", controls.categorySlug),
    field("price", "Prix (€)", controls.price, "Au-delà du plafond de la catégorie : revue manuelle"),
    field("shippingCost", "Frais de port (€)", controls.shippingCost, "0 à 100 €")),
  field("description", "Description", controls.description, "30 à 2 000 caractères, sans coordonnées (email, téléphone, lien)"),
  field("photoUrls", "Photos (une URL HTTPS par ligne)", controls.photoUrls, "1 à 10 photos"),
  submit);

  return [
    h("h1", {}, "Mettre un objet en vente"),
    h("div", { class: "columns" },
      h("section", { class: "panel panel-seller" }, form),
      h("aside", {},
        notice("Contrôle automatique", "À l'envoi, l'API vérifie les règles RG-01 à RG-08 : une coordonnée en clair "
          + "est refusée, une coordonnée masquée ou un prix élevé partent en revue manuelle.", "warn"),
        h("div", { class: "panel" },
          h("h2", {}, "Exemples pour la démonstration"),
          h("p", {}, "Remplissent le formulaire ; l'envoi reste manuel."),
          h("div", { class: "toolbar" },
            h("button", { type: "button", class: "chip", onclick: () => fill(EXAMPLES.conforme) }, "Conforme"),
            h("button", { type: "button", class: "chip", onclick: () => fill(EXAMPLES.masquee) }, "Coordonnée masquée"),
            h("button", { type: "button", class: "chip", onclick: () => fill(EXAMPLES.claire) }, "Coordonnée en clair")))))
  ];
}

async function myItemsPage() {
  const denied = requireRole("seller", "vendeur");
  if (denied) return denied;

  const ids = JSON.parse(localStorage.getItem(myItemsKey()) ?? "[]");
  const results = await Promise.allSettled(ids.map((id) => get(`/api/items/${id}`)));
  const items = results.filter((r) => r.status === "fulfilled").map((r) => r.value);

  const intro = h("p", { class: "shipping" }, "Annonces mises en vente depuis ce navigateur (l'API du POC ne liste pas encore "
    + "les annonces d'un vendeur). Les autres se retrouvent dans le catalogue, où l'espace vendeur s'affiche sur leur fiche.");
  if (items.length === 0) {
    return [h("h1", {}, "Mes annonces"), intro,
      notice("Aucune annonce", "Vous n'avez encore rien mis en vente depuis ce navigateur.", "", h("a", { class: "btn", href: "#/sell" }, "Vendre un objet"))];
  }
  return [h("h1", {}, "Mes annonces"), intro, h("div", { class: "list" }, items.map((item) =>
    h("a", { class: "row", href: `#/items/${item.id}` },
      art(item.id, item.categorySlug, { compact: true }),
      h("div", {}, h("div", { class: "row-title" }, item.title),
        h("span", { class: `status status-${item.status}` }, STATUS_LABELS[item.status] ?? item.status)),
      h("div", { class: "row-price price" }, money(item.price, item.currency)))))];
}

// ---------------------------------------------------------------------------------------------------------------
// US-06 : alertes de l'acheteur, rafraîchies en continu
const seenKey = () => `collector.seen.${currentUser()?.id}`;
const lastSeen = () => Number(localStorage.getItem(seenKey()) ?? 0);
let knownNotifications = null;

function markSeen(notifications) {
  const newest = Math.max(lastSeen(), ...notifications.map((n) => Date.parse(n.createdAt)));
  localStorage.setItem(seenKey(), String(newest));
  badge.hidden = true;
}

async function alertsPage() {
  const denied = requireRole("buyer", "acheteur");
  if (denied) return denied;

  const [notifications, subscriptions] = await Promise.all([get("/api/me/notifications?pageSize=50"), get("/api/me/subscriptions")]);
  const seen = lastSeen();
  markSeen(notifications.items);
  const followed = await Promise.allSettled(subscriptions.slice(0, 20).map((s) => get(`/api/items/${s.itemId}`)));

  const alertRows = notifications.items.length === 0
    ? notice("Aucune alerte", "Suivez un article : chaque changement de prix apparaîtra ici en quelques secondes.")
    : h("div", { class: "list" }, notifications.items.map((n) => {
      const down = n.newPrice < n.oldPrice;
      return h("a", { class: `row ${Date.parse(n.createdAt) > seen ? "row-new" : ""}`, href: `#/items/${n.itemId}` },
        art(n.itemId, null, { compact: true }),
        h("div", {}, h("div", { class: "row-title" }, `${down ? "Baisse de prix" : "Hausse de prix"} · ${n.itemTitle}`),
          h("div", { class: "row-sub" }, dateTime(n.occurredAt))),
        h("div", { class: "row-price" }, h("span", { class: "old" }, money(n.oldPrice, n.currency)),
          h("strong", { class: down ? "down" : "up" }, money(n.newPrice, n.currency))));
    }));

  const followedRows = followed.length === 0
    ? h("p", { class: "shipping" }, "Aucun article suivi.")
    : h("div", { class: "list" }, followed.map((r, i) => (r.status === "fulfilled"
      ? h("a", { class: "row", href: `#/items/${r.value.id}` }, art(r.value.id, r.value.categorySlug, { compact: true }),
        h("div", { class: "row-title" }, r.value.title), h("div", { class: "row-price price" }, money(r.value.price, r.value.currency)))
      : h("div", { class: "row" }, art(subscriptions[i].itemId, null, { compact: true }),
        h("div", { class: "row-sub" }, "Article retiré du catalogue"), h("span", {})))));

  return [
    h("h1", {}, "Mes alertes"),
    h("div", { class: "columns" },
      h("section", {}, h("h2", { class: "shipping" }, `Notifications (${notifications.totalCount})`), alertRows),
      h("aside", {}, h("h2", { class: "shipping" }, `Articles suivis (${subscriptions.length})`), followedRows)),
  ];
}

async function pollNotifications() {
  if (!hasRole("buyer") || document.hidden) return;
  try {
    const { items } = await get("/api/me/notifications?pageSize=20");
    const seen = lastSeen();
    const unseen = items.filter((n) => Date.parse(n.createdAt) > seen).length;
    badge.textContent = unseen > 9 ? "9+" : String(unseen);
    badge.hidden = unseen === 0;

    const arrivals = knownNotifications ? items.filter((n) => !knownNotifications.has(n.id)) : [];
    knownNotifications = new Set(items.map((n) => n.id));
    for (const n of arrivals.reverse()) {
      toast(n.newPrice < n.oldPrice ? "Baisse de prix" : "Prix modifié",
        `${n.itemTitle} : ${money(n.oldPrice, n.currency)} → ${money(n.newPrice, n.currency)}`, "alert", `#/items/${n.itemId}`);
    }
    // Page affichée concernée par une alerte (liste des alertes, ou fiche de l'article) : rafraîchie aussitôt
    const shownItem = /^#\/items\/([0-9a-f-]{36})$/i.exec(location.hash)?.[1]?.toLowerCase();
    if (location.hash.startsWith("#/alerts") ? arrivals.length > 0 : arrivals.some((n) => n.itemId.toLowerCase() === shownItem)) {
      await route();
    }
  } catch {
    // Erreur passagère (réseau, limitation de débit) : nouvel essai au prochain cycle
  }
}

// ---------------------------------------------------------------------------------------------------------------
// Routage
const ROUTES = [
  [/^\/?$/, cataloguePage, "catalogue"],
  [/^\/items\/([0-9a-f-]{36})$/i, itemPage, "catalogue"],
  [/^\/sell$/, sellPage, "sell"],
  [/^\/my-items$/, myItemsPage, "my-items"],
  [/^\/alerts$/, alertsPage, "alerts"],
];
let renderTicket = 0;

async function route() {
  const [path, query = ""] = (location.hash.slice(1) || "/").split("?");
  const match = ROUTES.map(([pattern, page, nav]) => [path.match(pattern), page, nav]).find(([m]) => m);
  for (const link of document.querySelectorAll("[data-nav]")) {
    if (match && link.dataset.nav === match[2]) link.setAttribute("aria-current", "page");
    else link.removeAttribute("aria-current");
  }
  const ticket = ++renderTicket;
  if (!match) {
    view.replaceChildren(notice("Page introuvable", "Cette adresse ne correspond à aucune page.", "warn", h("a", { href: "#/" }, "Retour au catalogue")));
    return;
  }
  const [m, page] = match;
  try {
    const content = await page(new URLSearchParams(query), ...m.slice(1));
    if (ticket === renderTicket) view.replaceChildren(...[content].flat().filter(Boolean));
  } catch (error) {
    if (ticket === renderTicket) view.replaceChildren(errorNotice(error));
  }
}

async function start() {
  document.getElementById("login-btn").addEventListener("click", () => login());
  document.getElementById("logout-btn").addEventListener("click", () => logout());
  try {
    await initAuth();
  } catch (error) {
    toast("Connexion", error.message, "error");
  }
  try {
    categories = new Map((await get("/api/categories")).map((c) => [c.slug, c.name]));
  } catch {
    categories = new Map();
  }
  renderSession();
  globalThis.addEventListener("hashchange", async () => {
    view.replaceChildren(h("p", { class: "loading" }, "Chargement"));
    globalThis.scrollTo(0, 0);
    await route();
  });
  await route();
  if (hasRole("buyer")) {
    await pollNotifications();
    setInterval(pollNotifications, POLL_INTERVAL_MS);
  }
}

start();
