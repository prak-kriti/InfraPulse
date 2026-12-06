# Testing strategy and evidence

Testing ran continuously from M1 onward. This page records the suites, what they cover and the latest local results.
Every command runs in Docker (see the README), so results can be reproduced on any machine.

## Latest results (2026-12-05, local Docker on an 8 GB Windows laptop)

| Suite | Tool | Result |
|---|---|---|
| Backend unit | xUnit v3 (Microsoft Testing Platform) | **61 / 61 passed** |
| Backend integration (real SQL Server 2022, per-run throw-away database) | xUnit v3 + `WebApplicationFactory` | **26 / 26 passed, 0 skipped** |
| Frontend unit/component | Jasmine + Karma, headless Chromium | **38 / 38 passed** |
| API acceptance (production containers through nginx) | `scripts/smoke_test.py` | **94 / 94 checks passed** on fresh volumes (93 on a re-run: the bootstrap-password check only applies once). Known environmental flake: "lifecycle history recorded" can fail if the Docker Desktop (WSL2) clock jumps during the run, because history is ordered by timestamp. Database evidence showed an assignment stamped about 10 s after its own decline. |
| Operations Portal acceptance | `scripts/portal_smoke_test.py` | **53 / 53 checks passed** on fresh volumes (52 on a re-run: the "verify" check only runs while the demo pothole is still unverified). Includes single sign-on, ticket replay, role checks a full field-work run (assign → accept → Before photo → start → log → After photo → submit → officer sees it), profiles for every staff role, and account management (create staff account, must-change-password, monitoring, sign out everywhere) |
| Browser walkthrough (all four roles, every route, three detail pages) | puppeteer-core + Chromium against the Compose stack | All pages render; no page errors; role guards redirect correctly |
| Backend build | `dotnet build -c Release` | 0 warnings, 0 errors (`AnalysisLevel=latest-recommended`) |
| Frontend production build | `ng build` | Initial bundle 552 kB raw / 110 kB transfer, within budget |
| Dependency audit | `dotnet list package --vulnerable --include-transitive`, `npm audit --omit=dev` | No known vulnerabilities |
| EF model drift | `dotnet ef migrations has-pending-model-changes` | No pending changes |

The same checks run in GitHub Actions ([.github/workflows/ci.yml](../.github/workflows/ci.yml)). CI has not run yet,
because no GitHub remote is configured (EXT-02).

## Coverage by test category (plan §6)

| Category | Evidence |
|---|---|
| **Unit**: business rules, lifecycle, validation | `ComplaintLifecycleTests` (23): every transition, duplicate actions, decline restoring the pre-assignment status (including after reopening), reassignment cancelling the previous assignment, the After photo required for submission, the return-for-rework note, the reopen window/owner/duplicate/limit rules, department change only before assignment, priority changes recomputing the due date, overdue calculation, ordered history. `SupportTests` (15): complaint-number format, validator, fixture-pack synthetic rules and service-area checks, JWT claims, refresh-token hashing, short-key refusal, storage path traversal. |
| **Integration**: API, EF Core, SQL Server, storage, transactions | `WorkflowTests`, `AuthTests` run the real API in-process against SQL Server, with migrations and demo seeding per run. |
| **API acceptance**: end-to-end workflows | `smoke_test.py`: register → submit with photo → verify → assign → accept → start → before/after → submit → return → resubmit → approve → citizen reopen request → officer decision → reopened; plus negative cases. |
| **Frontend**: components, services, forms, routing | `auth.service.spec` (in-memory token, shared refresh, restore failure), `auth.interceptor.spec` (bearer only on `/api`, refresh-and-retry, sign-out on failed refresh, no refresh after a failed login, password-change redirect), `guards.spec`, `errors.spec`, `ui.spec` (badge component), `login.spec` (validation, navigation, open-redirect protection, error display), `register.spec` (password policy mirrors the server), `new-complaint.spec` (photo pre-validation), `admin-users.spec` (temporary passwords satisfy the policy), `app.spec` (role navigation; no complaint screens for administrators). |
| **Authorization and privacy** | `Roles_cannot_reach_other_roles_endpoints`; `Object_level_access_is_enforced_across_citizens_departments_and_workers` (cross-citizen, cross-department 404, unassigned worker); `Administrator_has_no_operational_complaint_access` (BR-37); `TicketTests` (admin ticket list has no title, description, citizen, phone or location; routing only to an active officer of the same department; only the handling officer sees the phone and logs calls; the citizen sees the outcome but not the notes; calls are audited without notes; deactivating the officer releases the ticket); smoke checks that citizen map markers have no ID/title and are coarsened, citizen views never include worker names, worker views never include citizen identity, admin analytics have no workload/names, and the audit trail has no complaint content. |
| **Security**: auth, tokens, input, images, errors | Lockout after 5 failures; weak passwords and duplicates rejected; HttpOnly refresh cookie; refresh rotation and reuse detection; password change revokes existing access tokens immediately (security stamp); bootstrap admin gated until password change; forgot-password does not reveal account existence; `ImageProcessorTests` (EXIF/GPS stripped, orientation applied, downscaling, content sniffing beats a spoofed extension, BMP refused, dimension bomb refused before decoding, byte limit enforced even when `Content-Length` lies); `Invalid_uploads_are_rejected`; ProblemDetails with no stack traces; Swagger returns 404 in production (manual `curl` check on the Compose stack). |
| **Concurrency** | `Concurrent_assignment_requests_have_exactly_one_winner` (two parallel assigns with the same `rowVersion`: one 204, one 409); a stale `rowVersion` returns `concurrency_conflict`; duplicate verify and duplicate reopen request are rejected (unit tests and the smoke 409 check); the filtered unique index allows one pending reopen request per complaint. |
| **Performance and reliability** | Image processing bounded by byte, pixel and dimension limits before decode; queue and map endpoints paged or capped; container health checks; the API retries database migration at start-up until SQL is ready; memory footprint of the whole Compose stack about 1.1 GB after both smoke runs (SQL ~835 MB, API ~180 MB, Portal ~90 MB, nginx ~7 MB). |
| **Manual review** | Browser walkthrough screenshots per role. *Human peer review and a formal accessibility audit are still pending (EXT-03).* |

## Accessibility measures implemented (review pending)

- Skip link, landmark `nav`/`main`/`footer`, one `h1` per page, labelled form controls, `aria-label` on maps and charts.
- Visible focus outline (`:focus-visible`), `prefers-reduced-motion` respected, colour plus text for every status (badges are never colour-only).
- Bootstrap's form validation states with explanatory text.

A WCAG 2.2 AA audit with assistive technology has **not** been performed yet.

## How to reproduce

```bash
scripts/dotnet.sh test --project tests/InfraPulse.UnitTests
INFRAPULSE_DOCKER_NETWORK=infrapulse_dev INFRAPULSE_TEST_SQL="Server=infrapulse-sql,1433;User Id=sa;Password=…;TrustServerCertificate=True" \
  scripts/dotnet.sh test --project tests/InfraPulse.IntegrationTests
scripts/node.sh npx ng test --watch=false
docker compose up -d --build --wait
ADMIN_BOOTSTRAP_PASSWORD=… python scripts/smoke_test.py http://localhost:8080
ADMIN_BOOTSTRAP_PASSWORD=… python scripts/portal_smoke_test.py http://localhost:8080/portal
```
