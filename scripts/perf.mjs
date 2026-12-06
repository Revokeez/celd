#!/usr/bin/env node
// NFR-PERF-001 / AC-16 measurement against a running CELD (docs/acceptance-procedure.md part C, automated).
// The server must be seeded with the performance dataset (Seed__PerformanceData=true):
// at least 50 equipment items and 100 historical reservations. The script verifies that before timing.
//
//   SEED_STAFF1_PASSWORD=... node scripts/perf.mjs --url http://localhost:8080 [--runs 10]
//
// Method: one warm-up request per URL (ignored), then N timed sequential requests each, measured from
// request start to the last byte of the body. Pass = the slowest request is under 2.0 s.

import os from 'node:os';

const args = Object.fromEntries(process.argv.slice(2).reduce((p, v, i, a) => (v.startsWith('--') ? [...p, [v.slice(2), a[i + 1]]] : p), []));
const base = (args.url ?? 'http://localhost:8080').replace(/\/$/, '');
const runs = Number(args.runs ?? 10);
const limitMs = 2000;

const cookies = {};
const cookieHeader = () => Object.entries(cookies).map(([k, v]) => `${k}=${v}`).join('; ');
async function call(method, path, body, csrf) {
  const res = await fetch(base + path, {
    method,
    headers: { Cookie: cookieHeader(), 'Content-Type': 'application/json', ...(csrf ? { RequestVerificationToken: csrf } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  });
  for (const c of res.headers.getSetCookie()) {
    const [name, value] = c.split(';')[0].split('=');
    cookies[name.trim()] = value;
  }
  return { status: res.status, text: await res.text() };
}

const password = process.env.SEED_STAFF1_PASSWORD;
if (!password) { console.error('Set SEED_STAFF1_PASSWORD'); process.exit(2); }
let csrf = JSON.parse((await call('GET', '/api/auth/csrf')).text).token;
const login = await call('POST', '/api/auth/login', { userName: 'staff1', password }, csrf);
if (login.status !== 200) { console.error('staff1 sign-in failed', login.status); process.exit(1); }

const version = JSON.parse((await call('GET', '/api/version')).text);
const catalog = JSON.parse((await call('GET', '/api/equipment?pageSize=100')).text);
const queue = JSON.parse((await call('GET', '/api/staff/reservations')).text);
const historical = queue.filter((r) => r.status === 'Returned' || r.status === 'Cancelled').length;
const datasetOk = catalog.totalCount >= 50 && historical >= 100;

const targets = [
  ['GET /api/equipment?pageSize=100', '/api/equipment?pageSize=100'],
  ['GET /api/equipment?search=item&category=Audio', '/api/equipment?search=item&category=Audio'],
  ['GET /api/staff/reservations', '/api/staff/reservations'],
];

const rows = [];
for (const [label, path] of targets) {
  await call('GET', path); // warm-up
  const times = [];
  for (let i = 0; i < runs; i++) {
    const start = performance.now();
    const r = await call('GET', path);
    times.push(performance.now() - start);
    if (r.status !== 200) { console.error(label, 'returned', r.status); process.exit(1); }
  }
  const sorted = [...times].sort((a, b) => a - b);
  rows.push({ label, max: sorted.at(-1), median: sorted[Math.floor(runs / 2)], min: sorted[0], pass: sorted.at(-1) < limitMs });
}

const allPass = datasetOk && rows.every((r) => r.pass);
console.log(`## NFR-PERF-001 performance run

| Field | Value |
| --- | --- |
| Target | ${base} |
| Running commit (/api/version) | \`${version.commit}\` (${version.environment}) |
| Time (UTC) | ${new Date().toISOString()} |
| Client machine | ${os.cpus()[0]?.model ?? 'unknown CPU'}, ${os.cpus().length} logical cores, ${(os.totalmem() / 2 ** 30).toFixed(1)} GiB RAM, ${os.type()} ${os.release()}, Node ${process.version} |
| Dataset | ${catalog.totalCount} equipment items, ${historical} historical reservations (${queue.length} total) — required ≥ 50 / ≥ 100: **${datasetOk ? 'met' : 'NOT MET'}** |
| Method | 1 warm-up (ignored) + ${runs} sequential timed requests per URL, signed in as staff1, time to last byte |

| Request | Min (ms) | Median (ms) | Slowest (ms) | Limit (ms) | Result |
| --- | --- | --- | --- | --- | --- |
${rows.map((r) => `| \`${r.label}\` | ${r.min.toFixed(1)} | ${r.median.toFixed(1)} | ${r.max.toFixed(1)} | ${limitMs} | ${r.pass ? 'PASS' : '**FAIL**'} |`).join('\n')}

**Overall: ${allPass ? 'PASS' : 'FAIL'}**`);
process.exit(allPass ? 0 : 1);
