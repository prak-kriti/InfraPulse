# InfraPulse traceability

**Baseline reference:** Project Execution Plan (SRS v0.5.1 and Architecture Decision Register, *final baseline
candidate*). The user's request to build all of M0–M9 was treated as the go-ahead to start. **Formal SRS/ADR sign-off is
still recorded as pending** (plan §10, steps 1–3). Update this reference once the approved SRS version exists.

> **Status of HCL evidence.** The authoritative HCL record covers **434 concepts across 22 modules**. That concept list
> is not in this repository, so this file does **not** claim per-concept coverage. Section 3 maps the plan's subject
> areas to concrete code and test evidence as the starting point for the concept-level matrix. Every concept still needs
> an explicit status and evidence link, filled in against the official list.

## 1. Milestones → deliverables → evidence

| Milestone | Planned scope | Evidence in repository | Status |
|---|---|---|---|
| **M0** Foundation | Solution structure, environment config, CI skeleton, logging conventions; tool installs need approval | `backend/InfraPulse.slnx`, `Directory.Build.props` / `Directory.Packages.props` (central versions, analyzers), `global.json`; Docker-only toolchain (`scripts/dotnet.sh`, `scripts/node.sh`), so nothing was installed on the host (EXT-05); Serilog config in `appsettings.json`; `.github/workflows/ci.yml` | Done (formal sign-off pending) |
| **M1** Identity and access | Registration/login, 4 fixed roles, JWT + refresh lifecycle, password change/reset, secure admin bootstrap, isolation tests | `Application/Services/AuthService.cs`, `Infrastructure/Identity/*`, `Api/Program.cs` (stamp validation, rate limit, password-change gate), `DatabaseInitializer.cs` (bootstrap); tests `AuthTests` (7), `SupportTests` (token), smoke `[auth]`, `[role isolation]` | Done |
| **M2** Reporting and evidence | Submission + number generation, category/department/ward, secure upload + limits, metadata/GPS stripping, storage abstraction, synthetic fixture pack | `ComplaintService`, `PhotoService`, `ComplaintNumberGenerator` (SQL sequence), `SkiaImageProcessor`, `IFileStorage`/`LocalFileStorage`, `Fixtures/*`, `fixtures/demo-pack.json`; SPA `features/citizen/*`; tests `ImageProcessorTests` (8), `Invalid_uploads_are_rejected` | Done |
| **M3** Verification and assignment | Officer dashboard, verify/reject, priority/department, deadlines and overdue, assign/decline/reassign, pre-assignment status, concurrency | `OfficerService`, `Complaint` aggregate, `ResolutionPolicy`, `rowversion`; SPA `features/officer/*`; tests in `ComplaintLifecycleTests`, `Concurrent_assignment_requests_have_exactly_one_winner` | Done |
| **M4** Field-worker operations | Worker views, accept/decline/start, before/after uploads, work logs, submit, assignment-scoped access and privacy | `WorkerService`; SPA `features/worker/*`; lifecycle unit tests; smoke “worker view contains no citizen identity” | Done |
| **M5** Lifecycle and audit | Completion review, resolution, citizen reopen requests, officer reopening, history, audit events, invalid/duplicate/concurrent transitions | `ReviewCompletion`, `RequestReopen`, `DecideReopenRequest`, `Reopen`; `AuditLog` (34 event types); filtered unique index on pending reopen requests; tests `Full_lifecycle_from_submission_to_resolution_and_reopening`, reopen rule tests | Done |
| **M6** Maps and analytics | Map markers/popups, ward/category/status breakdowns, resolution/overdue/workload analytics, role-specific restrictions, location-precision rules | `InsightsService`; SPA `features/map`, `features/analytics` (Leaflet, Chart.js); smoke `[maps & analytics privacy]` | Done |
| **M7** Administration and Portal | Account/role admin, master data, resolution policies, MVC/Razor portal + audit viewer, printable reports, fixture import, admin restrictions | `AdminService`; SPA `features/admin/*`; `InfraPulse.Portal` (Operations, Reports, Admin controllers, print CSS); `Administrator_has_no_operational_complaint_access`; `scripts/portal_smoke_test.py` | Done |
| **M8** Testing and hardening | Unit, integration, API acceptance, Jasmine/Karma, authz/privacy/image/token tests, performance/concurrency, accessibility review, **human peer review** | [docs/testing.md](docs/testing.md); all suites pass (61 + 26 + 38 + 94 + 53) | Automated: done. **Peer review and formal accessibility audit: pending (EXT-03)** |
| **M9** Docker, CI/CD and HCL delivery | Dockerfiles, Compose, DB connectivity, CI workflows, AWS reference docs, traceability, submission package | `deploy/*.Dockerfile`, `deploy/nginx.conf`, `docker-compose.yml`, `.env.example`; Compose stack validated (all services healthy, smoke tests pass); `.github/workflows/ci.yml`; [docs/aws-reference.md](docs/aws-reference.md); this file | Done locally. **CI not yet run (no GitHub remote, EXT-02). HCL concept matrix pending.** |

## 2. Completion criteria (plan §9)

| Criterion | Evidence | Status |
|---|---|---|
| All four roles operate with SRS permissions | Role/object-level tests; browser walkthrough per role | Met (against the plan; SRS text not in repo) |
| Auth, token lifecycle, RBAC pass tests | `AuthTests`, smoke `[auth]`, frontend interceptor/guard specs | Met |
| Reporting → verification → assignment → field work end to end | `Full_lifecycle…`, smoke workflow | Met |
| Resolution, reopening, audit follow lifecycle | Lifecycle unit tests, smoke `[reopening]`, audit checks | Met |
| Maps and analytics enforce role visibility | Smoke privacy checks; `InsightsService` scoping | Met |
| MVC/Razor Operations Portal functional | `portal_smoke_test.py` 53/53 (served at `/portal`, single sign-on from the web app; officer, field-worker and administrator sections) | Met |
| Administrator complies with BR-37 | `Administrator_has_no_operational_complaint_access`; `TicketTests` (ticket dashboard is de-identified references only); smoke `[administrator (BR-37)]` and `[ticket routing + citizen call]`; portal checks | Met |
| Synthetic/fabricated data only | Fixture importer enforces `synthetic: true` and `.example`/`.test` domains; generated placeholder photos | Met |
| Automated suites and security checks pass | [docs/testing.md](docs/testing.md) | Met (locally) |
| Dockerized application starts and operates | Compose `--wait` healthy; smoke tests through nginx | Met |
| CI/CD validated where access permits | Workflow written; jobs reproduced locally | **Pending repository access** |
| HCL evidence against 434 concepts | Section 3 is a subject-area map only | **Pending** |
| Human peer review and final demonstration | — | **Pending** |

## 3. HCL subject areas → evidence (planning map, not concept-level)

| Subject area (plan §5) | Where to find evidence |
|---|---|
| C# fundamentals and modern .NET | Records, primary constructors, pattern matching (`AppExceptionHandler`), `required`/nullable reference types, source-generated logging (`[LoggerMessage]`), `async`/`CancellationToken` throughout, LINQ projections |
| Git, IDE, build and debugging | Git repository, `.gitignore`, central package management, analyzers at `latest-recommended` with 0 warnings, dockerised SDK |
| SQL and database design | EF Core model + migrations, SQL `SEQUENCE`, `rowversion`, filtered unique index, composite indexes, split queries, transactions via `SaveChanges` |
| ASP.NET Core, REST and backend | Controllers, routing constraints, ProblemDetails, middleware (security headers, password-change gate), options pattern, DI, rate limiting, health checks, MVC/Razor portal with tag helpers |
| Security, authentication and authorization | Identity, JWT, refresh rotation/reuse detection, security stamps, lockout, antiforgery, CSP, upload hardening, object-level authorization, privacy minimisation |
| Testing and logging | xUnit v3 unit + integration, `WebApplicationFactory`, Serilog structured logging, audit trail |
| SOLID and design patterns | Ports and adapters (`IFileStorage`, `IImageProcessor`, `ITokenService`), rich domain aggregate / state machine, DTO projections, strategy-like role scoping, factory (`Complaint.Create`), fluent validator |
| HTML, CSS and JavaScript | Razor views, Bootstrap layout, print stylesheet (`portal.css`), accessible markup |
| TypeScript and Angular | Standalone components, signals/`computed`/`effect`, zoneless change detection, reactive and template forms, functional interceptors and guards, lazy routes, input binding |
| Angular testing and integration | Jasmine/Karma specs with `HttpTestingController`, `TestBed`, router testing |
| Microservices concepts | [docs/microservices-comparison.md](docs/microservices-comparison.md) (the application stays a modular monolith, as planned) |
| Docker and CI/CD | Multi-stage Dockerfiles, Compose with health checks and memory limits, GitHub Actions with a SQL Server service container |
| Cloud concepts | [docs/aws-reference.md](docs/aws-reference.md) (reference only, no deployment) |
| AI-augmented development and Agile | This implementation was produced with an AI coding assistant; human peer review is still required before submission |

## 4. External dependencies (plan §8)

| ID | Item | Status |
|---|---|---|
| EXT-01 | HCL submission date | Not recorded here |
| EXT-02 | GitHub remote ownership | No remote configured; nothing committed or pushed |
| EXT-03 | Human peer reviewer | Pending |
| EXT-04 | Visual Studio Community approval | Not needed for the Docker-only workflow |
| EXT-05 | Per-step tool-installation approval | Docker-only option chosen; no host installs |
| V-01–V-10 | Technical validations (per the architecture register) | Not marked; validate against the ADR with the evidence above |
