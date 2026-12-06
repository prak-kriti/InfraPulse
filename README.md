# InfraPulse

Municipal complaint and issue management capstone. Citizens report civic issues with photos, municipal officers
verify, prioritise and assign them, field workers do the work and upload evidence, and officers review completion.
A separate MVC/Razor **Operations Portal** serves officers and administrators.

> **Synthetic data only.** This is a capstone/demo. Every account, complaint, ward and photo is fabricated. Do not
> deploy v1 as a public or real municipal service (see [docs/aws-reference.md](docs/aws-reference.md)).

| Layer | Technology |
|---|---|
| Frontend | Angular 22 (standalone, zoneless, signals), TypeScript 6, Bootstrap 5, Leaflet, Chart.js |
| API | ASP.NET Core Web API on .NET 10, EF Core 10, SQL Server 2022 |
| Operations Portal | ASP.NET Core MVC / Razor (cookie auth, antiforgery, printable reports) |
| Identity | ASP.NET Core Identity, JWT access tokens (15 min) + rotating HttpOnly refresh cookies |
| Logging | Serilog (console + rolling compact-JSON files) |
| Images | SkiaSharp: content sniffing, size/pixel limits, EXIF orientation, metadata/GPS stripping |
| Tests | xUnit v3 (unit + SQL Server integration), Jasmine/Karma, Python API & portal acceptance scripts |
| Delivery | Docker, Docker Compose, GitHub Actions; AWS as reference documentation only |

## Roles

| Role | Can do | Cannot do |
|---|---|---|
| Citizen | Register, report issues with photos, track own complaints, request reopening (≤14 days after resolution, max 2) | See other citizens' complaints or any worker identity |
| Officer | Department queue, "My tickets" (tickets routed to them), call the citizen and log the call, verify/reject, priority, transfer department, assign/reassign, review work, reopen, decide reopen requests, department map and analytics, Operations Portal | Act outside their department (other complaints return 404) |
| Field worker | Accept/decline assignments, start work, before/after photos, work log, submit for review (in the app and in the Portal's field-work section) | See citizen identity or unassigned complaints |
| Administrator | Creates officer, field-worker and administrator accounts; monitors every account (status, sign-ins, sessions, workload counts, account activity; sign out everywhere, unlock, reset password); ticket dashboard (de-identified references only) and routing tickets to a handling officer, accounts and roles, master data, resolution policies, audit trail, de-identified analytics, fixture import | Any operational complaint access: no titles, descriptions, citizen details, photos or locations (BR-37) |

## Quick start (Docker only, nothing installed on the host)

Requirements: Docker Desktop with about 3 GB of free memory. The stack is tuned for an 8 GB laptop.

```bash
cp .env.example .env          # then edit: set SQL_SA_PASSWORD, JWT_SIGNING_KEY (32+ chars), ADMIN_BOOTSTRAP_PASSWORD
docker compose up -d --build --wait
```

| URL | What |
|---|---|
| http://localhost:8080 | Angular SPA (nginx, proxies `/api` to the API) |
| http://localhost:8080/portal | Operations Portal for municipal staff (officers, field workers, administrators), same address, opened from the app menu without signing in again |

The first run applies EF Core migrations, creates the four roles and default resolution policies, bootstraps the
administrator, and loads the synthetic demo pack ([fixtures/demo-pack.json](fixtures/demo-pack.json)).

**Demo accounts** (password = `DEMO_PASSWORD` from `.env`, default `Demo-Pass-2026`):

| Role | Email |
|---|---|
| Citizen | `citizen1@infrapulse.example` … `citizen3@…` |
| Officer | `officer.roads@`, `officer.water@`, `officer.sanit@`, `officer.light@infrapulse.example` |
| Field worker | `worker.roads1@`, `worker.roads2@`, `worker.water1@`, `worker.sanit1@`, `worker.light1@infrapulse.example` |
| Administrator | `ADMIN_EMAIL` with `ADMIN_BOOTSTRAP_PASSWORD`; you must change it at first sign-in |

Stop the stack with `docker compose stop` (keeps data), or `docker compose down -v` to delete the data as well.

## Project status

| Part | Status | Verified by |
|---|---|---|
| Backend: Web API (.NET 10) | Complete | 61 unit tests, 26 integration tests, 94 API checks |
| Backend: Operations Portal (MVC/Razor) | Complete | 53 portal checks (single sign-on, field work, profiles, account management) |
| Database (SQL Server + EF Core) | Complete | Migrations apply on start-up; integration tests run against real SQL Server |
| Frontend (Angular 22) | Complete | 38 Jasmine/Karma tests; browser walkthrough of every page for all 4 roles |
| Docker / Docker Compose | Complete | All 4 containers healthy; smoke tests pass from clean volumes |
| CI (GitHub Actions) | Written, not yet run | Needs a GitHub repository |
| Documentation | Complete | `docs/`, `TRACEABILITY.md` |
| Sign-off, peer review, HCL concept matrix | Pending | Need people or documents from outside the codebase |

## Backend

Clean layered design in `backend/`:

| Project | What it contains |
|---|---|
| **InfraPulse.Domain** | Entities (`Complaint`, `Assignment`, `ComplaintPhoto`, `ComplaintHistory`, `ReopenRequest`, `WorkLog`, `ApplicationUser`, `Department`, `Ward`, `Category`, `ResolutionPolicy`, `AuditEvent`) and the complaint **state machine**. All lifecycle rules live here. |
| **InfraPulse.Application** | Use-case services: `AuthService`, `ComplaintService` (citizen), `PhotoService`, `OfficerService`, `WorkerService`, `InsightsService` (map/analytics), `AdminService`, `LookupService`. Also DTOs, validation, the audit log and the synthetic fixture importer. |
| **InfraPulse.Infrastructure** | EF Core `AppDbContext` and migrations, ASP.NET Core Identity, JWT token service, SkiaSharp image processing, local file storage, database initialiser (migrate + seed). |
| **InfraPulse.Api** | REST API: JWT authentication, rate limiting on auth endpoints, ProblemDetails errors, security headers, Serilog, `/health`, Swagger (Development only). |
| **InfraPulse.Portal** | MVC/Razor Operations Portal for officers and administrators: complaint queue and actions, printable overdue/summary reports, audit viewer, fixture import. |

**Main API endpoints**

| Area | Endpoints |
|---|---|
| Profile | `GET/PUT /api/profile` (own account, every role) |
| Auth | `POST /api/auth/register`, `login`, `refresh`, `logout`, `change-password`, `portal-ticket`, `forgot-password`, `reset-password`; `GET /api/auth/me` |
| Citizen | `GET/POST /api/complaints`, `GET /api/complaints/{id}`, `POST /api/complaints/{id}/photos`, `POST /api/complaints/{id}/reopen-requests` |
| Officer | `/api/officer/dashboard`, `/complaints` (filter, search, `mine`, paging), `calls`, `verify`, `reject`, `priority`, `department`, `assign`, `review`, `reopen`, `reopen-requests` |
| Field worker | `/api/worker/assignments`, `accept`, `decline`, `start`, `logs`, `photos`, `submit` |
| Map / analytics | `GET /api/map/complaints`, `GET /api/analytics/summary` (results depend on role) |
| Admin | `/api/admin/users/{id}` (account monitoring), `users/{id}/sign-out-everywhere`, `users/{id}/unlock`, `/api/admin/tickets/dashboard`, `/api/admin/tickets`, `tickets/{id}/handling-officer`, `/api/admin/users`, `departments`, `wards`, `categories`, `resolution-policies`, `audit`, `fixtures/import` |

**Lucknow service area.** Maps centre on Lucknow (26.8467, 80.9462). Complaints must fall inside the service area
(lat 26.70–27.05, lng 80.75–81.15), and the demo pack uses ten Lucknow localities as wards: Hazratganj, Aminabad,
Gomti Nagar, Charbagh, Aliganj, Indira Nagar, Alambagh, Chowk, Mahanagar and Jankipuram. All complaints,
people and phone numbers in the pack are fictitious (phones use the unallocated `+91 5xxxx xxxxx` range).

**One app for everyone.** There is a single address, http://localhost:8080. nginx serves the Angular app, the API
(`/api`) and the MVC Operations Portal (`/portal`). Nobody chooses a role at sign-in: each account has exactly one role
(citizens register themselves; staff accounts and roles are set by an administrator), and after sign-in the app opens
that role's home page. Officers, field workers and administrators also get an **Operations Portal** menu item, which signs them in to
the Portal automatically:
1. The app asks the API for a single-use ticket (`POST /api/auth/portal-ticket`, staff only (never citizens), valid 60 seconds).
2. The browser posts the ticket to `/portal/Account/Sso` in a form, so it never appears in a URL or a log.
3. The Portal redeems it exactly once, re-checks that the account is active and has the right role, and starts its own session.
Opening any Portal link while signed out goes to the app's sign-in page and then straight back to that Portal page.
Signing out of the app also ends the Portal session. The Portal's own sign-in page (`/portal/Account/Login`) remains as a fallback.

**My profile (every role).** The **My profile** button in the header (website) and the name link in the Portal show the
account (email, role, department, member since, previous sign-in) and let users edit their name and phone number.
Email, role and department stay under administrator control. A citizen's phone is the number officers call.

**Account management and monitoring (administrators).** Citizens register themselves. Administrators create officer,
field-worker and administrator accounts (Users page in the website and the Portal), each with a one-time temporary
password the user must change at first sign-in. Opening any account shows its status and lockout, last sign-in, active
sessions, failed sign-ins, de-identified workload counts for its role (for example, open tickets handled or active
assignments), and recent account activity as event types and times only (BR-37). Actions: sign out everywhere, unlock,
reset password, edit, deactivate and change role.

**Choosing a region zooms the map.** On *Report an issue* and on the *Map* page, choosing a ward flies the map to that
Lucknow locality and outlines it. On the Map page the view also fits that ward's complaints.

**Ticket routing and citizen calls**
1. The administrator opens the **ticket dashboard** (SPA `/admin/tickets`, Portal `/Admin/Tickets`). It shows counts by
   status and department, officer workload, and a ticket list with only the number, category, ward, department,
   status, priority, dates, handling officer and call count (BR-37).
2. The administrator routes a ticket to a **handling officer**, who must be an active officer of the ticket's department.
3. The officer sees it under **My tickets**, opens it, presses **Call** (a `tel:` link to the citizen's phone) and
   **logs the call** with an outcome (Answered, No answer, Busy, Wrong number, Callback requested) and internal notes.
4. The citizen sees "Calls from the municipality" with the date and outcome only. Notes and officer names are never shown
   to the citizen, and the audit trail records the outcome but not the notes.
5. Only the handling officer sees the phone number and can log calls. If a ticket is not routed, any officer of the
   department can. Transferring the department, deactivating the officer or moving them to another department releases the ticket.

**Complaint lifecycle:** `Submitted → Verified → Assigned → InProgress → PendingReview → Resolved → (Reopened)`.
A complaint can also be `Rejected`. A worker can decline an assignment, and the officer can return work for rework.

**Security highlights**
- Access tokens are short-lived (15 min) and kept in memory only. Refresh cookies are HttpOnly, rotate on every use, and reusing an old one is detected.
- A password change, role change or deactivation logs the user out immediately.
- Accounts lock for 15 minutes after 5 failed sign-ins.
- Every request checks both the role and the specific record (object-level access).
- Uploaded photos are re-encoded, which strips location metadata.
- Administrators cannot open any complaint (BR-37).

## Database

**SQL Server 2022**, accessed through **Entity Framework Core 10** (code-first migrations in
`backend/src/InfraPulse.Infrastructure/Persistence/Migrations`).

| Table | Purpose |
|---|---|
| `AspNetUsers`, `AspNetRoles`, `AspNetUserRoles` | Identity accounts (plus FullName, DepartmentId, IsActive, MustChangePassword) and the 4 roles |
| `RefreshTokens` | Hashed refresh tokens with rotation families |
| `Departments`, `Wards`, `Categories` | Master data (category → department routing; ward centroids for the map) |
| `ResolutionPolicies` | Target resolution hours per priority (Critical 24, High 72, Medium 168, Low 336) |
| `Complaints` | Core record: number, citizen, category, ward, department, location, status, priority, due/resolved dates, `RowVersion` |
| `Assignments`, `WorkLogs` | Field-worker assignments and progress notes |
| `ComplaintPhotos` | Report/Before/After photo metadata (files live in the storage volume) |
| `ComplaintHistory` | Every status change, in order |
| `ReopenRequests` | Citizen reopen requests and officer decisions |
| `PortalTickets` | Hashed single-use sign-on tickets for the Operations Portal (60-second lifetime) |
| `CitizenCalls` | Calls a handling officer made to the citizen: outcome, internal notes, time (`Complaints.HandlingOfficerId` holds the routing) |
| `AuditEvents` | Security and workflow audit trail (identifiers only) |

Notable features:
- A SQL `SEQUENCE` generates complaint numbers (`IP-2026-000123`).
- `rowversion` provides optimistic concurrency: if two officers act at once, one wins and the other gets a conflict message.
- A filtered unique index allows only one pending reopen request per complaint.
- On start-up the API applies migrations automatically, creates roles and policies, creates the first admin, and loads the synthetic demo data.

## Frontend

**Angular 22** SPA in `frontend/` (standalone components, signals, zoneless), styled with **Bootstrap 5**, with **Leaflet**
maps and **Chart.js** charts.

| Area | Pages |
|---|---|
| Auth | Sign in, register, forgot/reset password, change password |
| Citizen | My complaints, report an issue (map location picker + photo upload), complaint detail (timeline, photos, reopen request) |
| Officer | Dashboard (stats + filterable queue), complaint detail (verify, reject, priority, transfer, assign, review, reopen), reopen requests |
| Field worker | My assignments, assignment detail (accept/decline, start, before/after photos, work log, submit) |
| Shared | Map (role-based markers), analytics (5 charts) |
| Administrator | Users, master data, resolution policies, audit trail |

`core/` holds the auth service, HTTP interceptor (auto token refresh), route guards and API clients. `shared/` holds
the badges, timeline, map, chart and secure-image components.

## Development workflow

The .NET SDK and Node run in containers through two helper scripts. Build output and `node_modules` live in Docker
volumes rather than the source tree.

```bash
# SQL Server for development (port 1433)
docker network create infrapulse_dev
docker run -d --name infrapulse-sql --network infrapulse_dev -p 1433:1433 -e ACCEPT_EULA=Y \
  -e MSSQL_SA_PASSWORD='InfraPulse_Dev_2026!' -e MSSQL_MEMORY_LIMIT_MB=1536 -v infrapulse_sqldata:/var/opt/mssql \
  mcr.microsoft.com/mssql/server:2022-latest

# Backend
scripts/dotnet.sh build InfraPulse.slnx
scripts/dotnet.sh test --project tests/InfraPulse.UnitTests
INFRAPULSE_DOCKER_NETWORK=infrapulse_dev \
INFRAPULSE_TEST_SQL="Server=infrapulse-sql,1433;User Id=sa;Password=InfraPulse_Dev_2026!;TrustServerCertificate=True" \
  scripts/dotnet.sh test --project tests/InfraPulse.IntegrationTests

# Frontend
scripts/node.sh npm ci
scripts/node.sh npx ng build
scripts/node.sh npx ng test --watch=false
INFRAPULSE_NODE_PORTS="-p 4200:4200" INFRAPULSE_DOCKER_NETWORK=infrapulse_dev API_PROXY_TARGET=http://infrapulse-api-dev:8080 \
  scripts/node.sh npx ng serve --host 0.0.0.0     # proxy target is read from API_PROXY_TARGET

# Acceptance scripts (against a running stack)
python scripts/smoke_test.py http://localhost:8080          # 94 API checks
python scripts/portal_smoke_test.py http://localhost:8080/portal   # 53 portal checks (first run on fresh volumes)
```

Set `ADMIN_BOOTSTRAP_PASSWORD` (and `DEMO_PASSWORD`) for the smoke scripts if they differ from the development
defaults. Note that `smoke_test.py` rotates the administrator password to `Admin-Secure-2026`.

## Repository layout

```
backend/
  src/InfraPulse.Domain          entities, complaint state machine, domain rules
  src/InfraPulse.Application     use-case services, DTOs, validation, fixture importer, IAppDbContext port
  src/InfraPulse.Infrastructure  EF Core + migrations, Identity, JWT, SkiaSharp, file storage, seeding
  src/InfraPulse.Api             REST API host (JWT, rate limiting, ProblemDetails, Serilog)
  src/InfraPulse.Portal          MVC/Razor Operations Portal host
  tests/                         xUnit v3 unit and SQL Server integration tests
frontend/                        Angular 22 SPA (core/, shared/, features/<role>/)
fixtures/demo-pack.json          synthetic demo data pack
deploy/                          Dockerfiles and nginx config
docs/                            architecture, testing evidence, AWS reference, microservices comparison
scripts/                         dockerised dotnet/node wrappers, acceptance scripts
TRACEABILITY.md                  milestone, requirement and HCL evidence mapping
```

## Documentation

- [Architecture](docs/architecture.md): layers, lifecycle, security model, data model
- [Testing and evidence](docs/testing.md)
- [AWS reference architecture and deployment](docs/aws-reference.md) (documentation only)
- [Microservices comparison](docs/microservices-comparison.md)
- [Traceability](TRACEABILITY.md)
