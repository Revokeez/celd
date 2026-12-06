# CI quality gates and failure detection (AC-14, NFR-CI-001)

**Workflow:** [.github/workflows/ci.yml](../.github/workflows/ci.yml). Runs on every push to `main` and every pull request.

| Job | Gate | Fails when |
| --- | --- | --- |
| `server` | `dotnet restore --locked-mode` | A package version differs from the committed lock file |
| `server` | Release build | Any compile error |
| `server` | `dotnet test` (unit + integration on PostgreSQL 16) | Any test fails, including the architecture guardrails (ADR-005), the migration/model check (IT-OPS-03) and the performance gate (IT-PERF-01) |
| `client` | `npm ci` + `npm run build` (runs `tsc --noEmit` first) | Lock-file drift, a type error, or a build error |
| `release` (needs both) | `scripts/verify-release.sh` on the built Docker image | The image does not build, does not report its SHA, fails the lifecycle smoke test, loses the session or data on restart, misses the performance limit, or fails the backup/restore drill |

**Stopping defective changes before deployment** needs two repository settings, which a repository admin applies in GitHub (they are not stored in the repo):

1. *Settings → Branches → Branch protection rule for `main`*: "Require status checks to pass before merging", select `server`, `client` and `release`.
2. *Render → service → Settings → Auto-Deploy*: "After CI Checks Pass". Render then deploys only commits where every check succeeded (see [deployment.md](deployment.md)).

## 1. Deliberate defect demonstration

The defect was introduced **on purpose**. The commit message says so, and so does a code comment. Branch: `ci-demo/deliberate-defect`.

| Step | Commit | What changed | Result |
| --- | --- | --- | --- |
| Green | `10637ab` | Baseline (this release) | 95 / 95 passed |
| **Red** | `e258f04` | **Deliberate defect:** an extra row in the transition table `ReservationTransitions.Legal`: `(CheckedOut, Cancel, Student) → Cancelled`. It looks like a harmless "let students cancel" feature. In fact it breaks BR-RES-003: a student could "cancel" equipment they physically hold. The item would then show as available and could be reserved by someone else while it is still out. | **4 failed**, 91 passed |
| Green | `24cb3f9` | `git revert e258f04` removes the row | 95 / 95 passed |

The four tests that caught it, one in each layer:

| Test | Tier | Why it fails |
| --- | --- | --- |
| `TransitionRulesTests.Only_the_three_SRS_transitions_are_allowed(CheckedOut, Cancel, Student)` | Unit, pure | The exhaustive 24-case table expects exactly three legal transitions |
| `CentralApplicationServiceTests.Cancel_after_pickup_is_refused` | Unit, service | Expects 409 `invalid_transition` through the Central Application Service |
| `LifecycleAndCatalogApiTests.Invalid_and_repeated_transitions_are_conflicts_with_no_extra_history` | Integration, HTTP + PostgreSQL | The API accepted the cancel and wrote an extra history event |
| `ConcurrencyTests.Parallel_cancel_and_pickup_accept_exactly_one` | Integration, concurrency | The cancel no longer conflicts with the pickup, so the "exactly one wins" check fails |

**How the correction restored success:** the revert removes the only changed line. The transition table again lists exactly the three SRS transitions, so all four assertions hold again. No test was edited to make it pass: `git diff 10637ab 24cb3f9` is empty.

**Executed locally** on 2026-12-06 (Windows 11, .NET SDK 10.0.402, Docker 29.9.2, PostgreSQL 16 via Testcontainers), with the same `dotnet test` command CI uses.
**To record it in CI:** push the branch and open a pull request. CI runs on the defect commit (red), and then on the revert after it is pushed (green):

```bash
git push origin ci-demo/deliberate-defect:ci-demo/deliberate-defect   # pushes both commits; CI runs on the last one
# For a red run of its own: push e258f04 first, wait for the red result, then push the branch.
git push origin e258f04:refs/heads/ci-demo/deliberate-defect
git push origin ci-demo/deliberate-defect
```

Then add the two run URLs to the table above. **Do not merge this branch.** Its net change is empty.

## 2. Earlier red runs on `main` (real defects, not deliberate)

The success → failure → success sequence shown on Day 6 came from **real, accidental** defects. They are recorded here because they show the gates working, but they are not the deliberate demonstration.

| Run | Commit | Failing step | Defect | Fix |
| --- | --- | --- | --- | --- |
| [44867319937](https://github.com/Revokeez/celd/actions/runs/44867319937) | `11012d3` | `server` → `dotnet test` | `Program.cs` read `ConnectionStrings:DefaultConnection`, but configuration (and the tests) supply `ConnectionStrings:Celd`. The app could not start, so every integration test failed. | `50cb30b` reads `Celd` again: [run 46312052646](https://github.com/Revokeez/celd/actions/runs/46312052646) green |
| [46710154823](https://github.com/Revokeez/celd/actions/runs/46710154823) | `ab6b984` | `server` → `dotnet test` | Data Protection keys were hard-coded to `/app/keys`, which does not exist and cannot be created on the CI runner, so the app failed at startup. | `768fd80` makes the path optional: [run 46711166993](https://github.com/Revokeez/celd/actions/runs/46711166993) green. This release replaces it with database key storage (ADR-004). |

Both runs blocked a broken change, but only by convention. Branch protection was not on, so nothing *prevented* a merge or a deploy. The settings in the section above close that gap.
