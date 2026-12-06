#!/usr/bin/env node
// Post-deployment smoke check (AC-15). Runs against any deployed CELD: local container or hosted.
// Needs Node 20+. No dependencies. Prints a Markdown report to stdout; exits 1 on the first failure.
//
//   node scripts/smoke.mjs lifecycle --url http://localhost:8080 --expect-sha <sha> --expect-env Production --state smoke-state.json
//   (restart or redeploy the app)
//   node scripts/smoke.mjs after-restart --url http://localhost:8080 --expect-sha <sha> --state smoke-state.json
//
// Passwords come from environment variables, never arguments:
//   SEED_STUDENT1_PASSWORD, SEED_STUDENT2_PASSWORD, SEED_STAFF1_PASSWORD
//
// "lifecycle":     health, version/SHA, sign-in, Reserve -> Pickup -> Return, history, a negative path,
//                  then leaves one reservation Reserved and saves the student's cookies to --state.
// "after-restart": the saved cookies still work without signing in (session continuity),
//                  the saved reservation and its history are still there (persistence).

import { readFileSync, writeFileSync } from 'node:fs';

const [mode, ...rest] = process.argv.slice(2);
const args = Object.fromEntries(rest.reduce((pairs, v, i, a) => (v.startsWith('--') ? [...pairs, [v.slice(2), a[i + 1]]] : pairs), []));
const base = (args.url ?? 'http://localhost:8080').replace(/\/$/, '');
const statePath = args.state ?? 'smoke-state.json';

let step = 0;
const ok = (what, detail = '') => console.log(`| ${++step} | ${what} | PASS | ${detail} |`);
const fail = (what, detail) => {
  console.log(`| ${++step} | ${what} | **FAIL** | ${detail} |`);
  process.exit(1);
};
const check = (cond, what, detail) => (cond ? ok(what, detail) : fail(what, detail));

/** A minimal browser: keeps cookies, sends the CSRF header on POST like client/src/api.ts. */
class Browser {
  constructor(cookies = {}) {
    this.cookies = cookies;
    this.csrf = null;
  }
  async request(method, path, body) {
    const headers = { Cookie: Object.entries(this.cookies).map(([k, v]) => `${k}=${v}`).join('; ') };
    if (method === 'POST') {
      headers['Content-Type'] = 'application/json';
      headers.RequestVerificationToken = this.csrf ?? '';
    }
    const res = await fetch(base + path, { method, headers, body: body ? JSON.stringify(body) : method === 'POST' ? '{}' : undefined, redirect: 'manual' });
    this.setCookieHeaders = (this.setCookieHeaders ?? []).concat(res.headers.getSetCookie());
    for (const c of res.headers.getSetCookie()) {
      const [pair, ...attrs] = c.split(';');
      const [name, value] = pair.split('=');
      const expired = attrs.some((a) => /expires=thu, 01 jan 1970/i.test(a.trim()));
      if (expired || value === '') delete this.cookies[name.trim()];
      else this.cookies[name.trim()] = value;
    }
    const text = await res.text();
    let json = null;
    try { json = JSON.parse(text); } catch { /* not JSON */ }
    return { status: res.status, json, text };
  }
  get(path) { return this.request('GET', path); }
  async refreshCsrf() { this.csrf = (await this.get('/api/auth/csrf')).json.token; }
  async post(path, body) { if (!this.csrf) await this.refreshCsrf(); return this.request('POST', path, body); }
  async login(userName, password) {
    await this.refreshCsrf();
    const r = await this.request('POST', '/api/auth/login', { userName, password });
    await this.refreshCsrf();
    return r;
  }
}

const password = (name) => process.env[name] || fail(`password ${name}`, 'environment variable not set');

async function commonChecks() {
  const health = await new Browser().get('/healthz');
  check(health.status === 200 && health.text === 'Healthy', 'GET /healthz (API and database reachable)', `${health.status} ${health.text}`);
  const version = await new Browser().get('/api/version');
  const commit = version.json?.commit;
  if (args['expect-sha']) {
    check(commit === args['expect-sha'], 'Running commit matches the release SHA', `running \`${commit}\`, expected \`${args['expect-sha']}\``);
  } else {
    ok('GET /api/version', `running \`${commit}\` (no --expect-sha given)`);
  }
  if (args['expect-env']) {
    check(version.json?.environment === args['expect-env'], `Environment is ${args['expect-env']}`, version.json?.environment);
  }
  return version.json;
}

async function lifecycle() {
  console.log(`## Smoke: lifecycle\n\nTarget: ${base}  \nTime (UTC): ${new Date().toISOString()}\n\n| # | Check | Result | Detail |\n| --- | --- | --- | --- |`);
  const version = await commonChecks();

  const visitor = new Browser();
  const catalog = await visitor.get('/api/equipment?pageSize=100');
  check(catalog.status === 200 && catalog.json.totalCount >= 6, 'Visitor lists the catalog', `${catalog.json?.totalCount} items`);
  const available = catalog.json.items.filter((i) => i.isAvailable);
  check(available.length >= 4, 'At least four items are available for the test', `${available.length} available`);
  const [itemA, itemB, itemC, itemD] = available;

  const bad = await new Browser().login('student1', 'definitely-wrong');
  check(bad.status === 401 && bad.json?.errorCode === 'invalid_credentials', 'Wrong password is refused', `${bad.status} ${bad.json?.errorCode}`);

  const student = new Browser();
  check((await student.login('student1', password('SEED_STUDENT1_PASSWORD'))).status === 200, 'student1 signs in');
  const session = student.setCookieHeaders.find((c) => c.startsWith('celd.session='));
  const attrs = (session ?? '').split(';').slice(1).map((a) => a.trim().toLowerCase()).filter((a) => !a.startsWith('expires'));
  const required = ['httponly', 'samesite=strict', ...(args['expect-env'] === 'Production' ? ['secure'] : [])];
  check(required.every((r) => attrs.includes(r)), 'Session cookie attributes', `celd.session: ${attrs.join('; ')}`);
  const staff = new Browser();
  check((await staff.login('staff1', password('SEED_STAFF1_PASSWORD'))).status === 200, 'staff1 signs in');
  const other = new Browser();
  check((await other.login('student2', password('SEED_STUDENT2_PASSWORD'))).status === 200, 'student2 signs in');

  const reserved = await student.post('/api/reservations', { equipmentItemId: itemA.id });
  check(reserved.status === 201 && reserved.json.status === 'Reserved', `Reserve ${itemA.assetCode}`, `reservation ${reserved.json?.id}`);
  const id = reserved.json.id;

  const competing = await other.post('/api/reservations', { equipmentItemId: itemA.id });
  check(competing.status === 409 && competing.json?.errorCode === 'item_unavailable', 'Second student cannot reserve the same item', `${competing.status} ${competing.json?.errorCode}`);
  const peek = await other.get(`/api/reservations/${id}`);
  check(peek.status === 404, "Second student cannot read the first student's reservation", `${peek.status}`);
  const studentPickup = await student.post(`/api/reservations/${id}/pickup`);
  check(studentPickup.status === 403, 'Student cannot record a pickup', `${studentPickup.status}`);
  const token = student.csrf;
  student.csrf = '';
  const noCsrf = await student.request('POST', `/api/reservations/${id}/cancel`);
  student.csrf = token;
  check(noCsrf.status === 400, 'POST without a CSRF token is refused (NFR-SEC-002)', `${noCsrf.status}`);

  const pickup = await staff.post(`/api/reservations/${id}/pickup`);
  check(pickup.status === 200 && pickup.json.status === 'CheckedOut', 'Staff records pickup', pickup.json?.status);
  const ret = await staff.post(`/api/reservations/${id}/return`);
  check(ret.status === 200 && ret.json.status === 'Returned', 'Staff records return', ret.json?.status);
  const history = await student.get(`/api/reservations/${id}/history`);
  const types = history.json?.map((h) => h.eventType).join(' -> ');
  check(types === 'Created -> PickedUp -> Returned', 'History has one event per change', types);
  const again = await visitor.get(`/api/equipment/${itemA.id}`);
  check(again.json?.isAvailable === true, 'Item is available again after return');

  // Leave a reservation in place to check persistence after the restart.
  const keep = await student.post('/api/reservations', { equipmentItemId: itemB.id });
  check(keep.status === 201, `Reserve ${itemB.assetCode} and keep it for the restart check`, `reservation ${keep.json?.id}`);
  check(keep.json?.pickupByUtc != null, 'Reserved reservation shows its pickup deadline (BR-RES-010)', keep.json?.pickupByUtc);

  // SRS v1.2 rules (Day 7 R1/R2).
  const second = await student.post('/api/reservations', { equipmentItemId: itemC.id });
  check(second.status === 201, `Second active reservation (${itemC.assetCode}) is allowed`);
  const third = await student.post('/api/reservations', { equipmentItemId: itemD.id });
  check(third.status === 409 && third.json?.errorCode === 'reservation_limit_reached', 'Third active reservation is refused (BR-RES-009, cap 2)', `${third.status} ${third.json?.errorCode}`);
  check((await student.post(`/api/reservations/${second.json.id}/cancel`)).status === 200, `Cancel ${itemC.assetCode}`);
  const cycle = await student.post('/api/reservations', { equipmentItemId: itemC.id });
  check(cycle.status === 409 && cycle.json?.errorCode === 'cooldown_active', 'Re-reserving a just-cancelled item waits (BR-RES-011)', `${cycle.status} ${cycle.json?.errorCode}`);

  // Browser security headers (docs/security-headers.md) on the client page and on an API error.
  await securityHeaderChecks();

  writeFileSync(statePath, JSON.stringify({ cookies: student.cookies, keptReservationId: keep.json.id, completedReservationId: id, commit: version.commit }, null, 2));
  console.log("\nSaved student1's cookies and reservation ids to a local state file for the after-restart check (not committed).");
}

async function securityHeaderChecks() {
  const expected = {
    'content-security-policy': (v) => /default-src 'none'/.test(v) && /script-src 'self'/.test(v) && /frame-ancestors 'none'/.test(v),
    'x-content-type-options': (v) => v === 'nosniff',
    'x-frame-options': (v) => v === 'DENY',
    'referrer-policy': (v) => v === 'no-referrer',
    'cross-origin-opener-policy': (v) => v === 'same-origin',
    'cross-origin-embedder-policy': (v) => v === 'require-corp',
    'cross-origin-resource-policy': (v) => v === 'same-origin',
    // HSTS is sent outside Development only.
    ...(args['expect-env'] && args['expect-env'] !== 'Development'
      ? { 'strict-transport-security': (v) => /max-age=(\d+)/.test(v) && Number(v.match(/max-age=(\d+)/)[1]) >= 15768000 }
      : {}),
  };
  for (const path of ['/', '/api/no-such-endpoint']) {
    const res = await fetch(base + path, { redirect: 'manual' });
    const missing = Object.entries(expected).filter(([h, test]) => !test(res.headers.get(h) ?? '')).map(([h]) => h);
    check(missing.length === 0, `Security headers on GET ${path}`,
      missing.length ? `missing or wrong: ${missing.join(', ')}` : `${Object.keys(expected).length} headers correct (status ${res.status})`);
  }
  const api = await fetch(base + '/api/equipment', { redirect: 'manual' });
  // A hosting proxy may add its own Server header; the app itself must not announce Kestrel.
  check(/no-store/.test(api.headers.get('cache-control') ?? '') && !/kestrel/i.test(api.headers.get('server') ?? ''),
    'API responses are not cacheable and do not name the app server', `cache-control: ${api.headers.get('cache-control')}; server: ${api.headers.get('server') ?? '(none)'}`);
}

async function afterRestart() {
  console.log(`## Smoke: after restart\n\nTarget: ${base}  \nTime (UTC): ${new Date().toISOString()}\n\n| # | Check | Result | Detail |\n| --- | --- | --- | --- |`);
  const state = JSON.parse(readFileSync(statePath, 'utf8'));
  await commonChecks();

  const student = new Browser(state.cookies); // same cookies, no new sign-in
  const me = await student.get('/api/auth/me');
  check(me.status === 200 && me.json?.displayName, 'Session from before the restart still works (no sign-in)', `${me.status} ${me.json?.displayName ?? ''}`);
  const mine = await student.get('/api/reservations/mine');
  const kept = mine.json?.find((r) => r.id === state.keptReservationId);
  check(kept?.status === 'Reserved', 'Reservation made before the restart is still Reserved', state.keptReservationId);
  const done = await student.get(`/api/reservations/${state.completedReservationId}/history`);
  check(done.json?.length === 3, 'Completed reservation still has its 3 history events', `${done.json?.length} events`);

  const cancel = await student.post(`/api/reservations/${state.keptReservationId}/cancel`);
  check(cancel.status === 200 && cancel.json.status === 'Cancelled', 'CSRF-protected change works with the old session', cancel.json?.status);
}

if (mode === 'lifecycle') await lifecycle();
else if (mode === 'after-restart') await afterRestart();
else {
  console.error('Usage: node scripts/smoke.mjs lifecycle|after-restart --url <base> [--expect-sha <sha>] [--state <file>]');
  process.exit(2);
}
console.log('\nAll checks passed.');
