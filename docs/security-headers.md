# Browser security headers

**Why:** an MDN HTTP Observatory scan of the deployed site reported no CSP, no HSTS, no X-Content-Type-Options, no X-Frame-Options and no Referrer-Policy (−70 points in total).
**Implemented in:** `54d8174` and `dd24556` · **Code:** [server/Celd.Api/Http/SecurityHeaders.cs](../server/Celd.Api/Http/SecurityHeaders.cs), registered first in `Program.cs`
**Verified at `dd24556`:** [tests-dd24556.trx](evidence/tests-dd24556.trx) (120 / 120) · [release-dd24556.md](evidence/release-dd24556.md) §3 steps 26-28

## 1. What every response now sends

The headers are added when the response starts. That covers the React client, the API, `/healthz` and error responses, including 500s, where the exception handler clears the response first.

| Observatory test | Before | Header and value now | Why this value |
| --- | --- | --- | --- |
| Content Security Policy (−25) | missing | `default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'` | The built client is one script and one stylesheet from this origin, with no inline code and no third-party content. Everything else is blocked, so injected script cannot run or send data elsewhere |
| Strict Transport Security (−20) | missing | `max-age=63072000; includeSubDomains` (2 years) | See §2. Not sent in Development, so a developer's `http://localhost` is not pinned to HTTPS |
| X-Content-Type-Options (−5) | missing | `nosniff` | Stops the browser treating an API answer as script or HTML |
| X-Frame-Options (−20) | missing | `DENY`, plus CSP `frame-ancestors 'none'` | No page may frame the app (clickjacking). Older browsers use XFO, modern ones use the CSP |
| Referrer Policy | missing | `no-referrer` | Reservation URLs contain ids. The app links nowhere external, so nothing needs a referrer |
| Cross Origin Opener Policy | missing | `same-origin` | Another site that opens the app gets no handle to its window |
| Cross Origin Embedder Policy | missing | `require-corp` | Everything the client loads is same-origin, so this costs nothing |
| Cross Origin Resource Policy | missing | `same-origin` | Other sites cannot embed the app's responses |
| (not scored) | — | `Permissions-Policy: accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()` | Turns off browser features the app never uses |
| (not scored) | — | `X-Permitted-Cross-Domain-Policies: none` | Legacy plug-in cross-domain access off |
| (not scored) | `Server: Kestrel` | no `Server` header | Does not advertise the server software |
| (not scored) | no cache rule | `Cache-Control: no-store` on `/api/*` and `/healthz` | Per-user data (reservations, the signed-in user) is never kept in browser or shared caches |

## 2. Why HSTS was missing even though the code had `UseHsts()`

ASP.NET's `UseHsts()` only adds the header to requests the app itself sees as HTTPS. Render ends TLS at its proxy and forwards plain HTTP. Unless `ForwardedHeaders__Enabled=true` is set, the app sees HTTP and sends no HSTS. The new code sends HSTS on every response outside Development. This is safe because browsers ignore HSTS received over plain HTTP (RFC 6797 §8.1), and it no longer depends on the proxy setting.

## 3. CSRF cookie

The CSRF cookie is now explicitly `HttpOnly` and `SameSite=Strict`, and it is `Secure` whenever the request is HTTPS.

It cannot be forced to `Secure` the way the session cookie is. ASP.NET's antiforgery **throws** on every request it sees as plain HTTP when `SecurePolicy = Always`. The release run at `54d8174` caught this: sign-in returned 500 ([release-54d8174.md](evidence/release-54d8174.md), kept as the record of the failure). IT-SEC-06 now guards against it. On Render, `ForwardedHeaders__Enabled=true` ([deployment.md](deployment.md) §2) makes requests HTTPS, so the cookie is `Secure` there.

## 4. Verification

| Check | What it shows | Result at `dd24556` |
| --- | --- | --- |
| IT-SEC-01 | All 10 header values exactly, on 200, client page, 404, 401 and CSRF-rejected 400 responses | Pass |
| IT-SEC-02 | Headers survive a forced server error (500). **Negative control:** with the headers set before the request instead of at response start, this test failed (CSP missing on the 500) | Pass |
| IT-SEC-03 | `Cache-Control: no-store` on API responses, no `Server` header | Pass |
| IT-SEC-04 | CSRF cookie `HttpOnly; Secure; SameSite=Strict` over HTTPS | Pass |
| IT-SEC-05 | Negative control: Development sends the CSP but not HSTS | Pass |
| IT-SEC-06 | Token and sign-in work when the app sees plain HTTP. **Negative control:** with `SecurePolicy = Always` it failed | Pass |
| Release smoke steps 26-28 | Production container: headers on `/` and on a 404, `no-store`, no Kestrel `Server` header | Pass |
| Real browser | Headless Chrome on the release container: the catalog page renders with items loaded from the API, and no CSP or cross-origin errors are logged | Pass |

After deploying, scan again at <https://developer.mozilla.org/en-US/observatory> and record the result here. `scripts/smoke.mjs lifecycle` against the Render URL (deployment.md §3) checks the same headers.

## 5. Not done, and why

| Item | Reason |
| --- | --- |
| Subresource Integrity | The Observatory gives no penalty here, because every script comes from the app's own origin. SRI protects against a compromised third-party host, and there is none |
| HSTS preload | `onrender.com` subdomains cannot be added to the preload list. This becomes possible with a custom domain |
| `__Host-` cookie prefix | `onrender.com` is on the Public Suffix List, so sibling sites cannot set cookies for this host anyway. The prefix would also break Development over plain HTTP |
