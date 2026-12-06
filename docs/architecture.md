# InfraPulse architecture

InfraPulse is a **modular monolith**. It is one SQL Server database and one shared domain/application core, with two
web hosts and one SPA. For why it is not split into microservices, see [microservices-comparison.md](microservices-comparison.md).

```
 Browser ──► nginx (web) ──/──► Angular 22 SPA (static)
                         └─/api──► InfraPulse.Api  ──┐
 Browser ──► InfraPulse.Portal (MVC/Razor) ──────────┤  (both reference Application + Infrastructure)
                                                     ▼
                                       SQL Server 2022  +  shared photo storage volume
```

## Projects and dependencies

| Project | Responsibility | Depends on |
|---|---|---|
| `InfraPulse.Domain` | Entities, enums, the `Complaint` aggregate and its state machine, `DomainException` | nothing (Identity stores only, for `ApplicationUser`) |
| `InfraPulse.Application` | Use-case services (Auth, Complaint, Photo, Officer, Worker, Insights, Admin, Lookup), DTOs, validation, audit log, fixture importer, ports (`IAppDbContext`, `IImageProcessor`, `IFileStorage`, `ITokenService`, `ICurrentUser`, …) | Domain, EF Core abstractions |
| `InfraPulse.Infrastructure` | `AppDbContext` + migrations, complaint-number SQL sequence, Identity configuration, JWT, SkiaSharp image processor, local file storage, database initializer/seeding, notification stub | Application |
| `InfraPulse.Api` | REST host: JWT bearer auth, security-stamp validation, rate limiting, ProblemDetails, security headers, Serilog, OpenAPI (Development only) | Application, Infrastructure |
| `InfraPulse.Portal` | MVC/Razor Operations Portal: cookie auth, global antiforgery, CSP, printable reports, audit viewer, fixture import | Application, Infrastructure |

The dependency rule points inward. Controllers stay thin and call application services. Services work through
`IAppDbContext` and the other ports. All lifecycle rules live in the domain aggregate, so the API and the Portal
cannot diverge.

## Complaint lifecycle

```
Submitted ──verify──► Verified ──assign──► Assigned ──accept/start──► InProgress ──submit──► PendingReview
    │                    ▲  ▲                 │ decline (restores pre-assignment status)          │
    └─reject─► Rejected  │  └─────────────────┘                                          approve │ return
                         │                                                                       ▼     │
                     Reopened ◄──── officer reopen / approved citizen request ─────────── Resolved  InProgress
```

- **Assignment statuses:** Pending → Accepted → InProgress → Submitted → Completed. Declined and Cancelled (on reassignment) are terminal.
- The status before assignment is stored on the assignment, so a decline puts the complaint back where it was (Verified or Reopened).
- `SubmitForReview` requires at least one *After* photo. A returned submission increments `ReturnCount`.
- **Citizen reopening:** allowed within 14 days of resolution, at most 2 citizen reopens per complaint, and one pending request at a time. The last rule is enforced by the filtered unique index `UX_ReopenRequests_OnePendingPerComplaint`.
- **Deadlines:** `DueAt = verification time + ResolutionPolicy[priority]`. The defaults are Critical 24 h, High 72 h, Medium 168 h and Low 336 h, and an administrator can change them. A complaint is overdue when it is open and `now > DueAt`.
- **Complaint numbers:** `IP-{year}-{seq:000000}`, taken from the SQL `SEQUENCE ComplaintNumbers`, so they are gap-tolerant and safe under concurrent submissions.
- **Concurrency:** `Complaint.RowVersion` (`rowversion`). Officer commands carry the base64 `rowVersion` they last read. A stale version returns 409 `concurrency_conflict`, and the UI reloads and asks the officer to retry. An integration test races two simultaneous assignments and checks that exactly one wins.

Every transition appends a `ComplaintHistory` row and an `AuditEvent`.

## Security model

| Concern | Implementation |
|---|---|
| Passwords | Identity: at least 10 characters with upper case, lower case and a digit; unique email; lockout for 15 minutes after 5 failures |
| Access token | JWT (HMAC-SHA256, key ≥ 32 bytes), 15 minutes, claims `sub`, `role`, `name`, `email`, `sstamp`, `pwd_change`. The SPA keeps it in memory only. |
| Refresh token | 512-bit random value in an `HttpOnly; SameSite=Strict; Path=/api/auth` cookie (`Secure` in production). Stored as SHA-256 hashes. Rotated on every use and grouped into token families; presenting a rotated token revokes the whole family (reuse detection). |
| Revocation | Every API request and every portal cookie is re-validated against the user's security stamp and `IsActive`. A password change or reset, a role change or deactivation therefore takes effect immediately. |
| Bootstrap | First administrator from configuration, flagged `MustChangePassword`. The API returns 403 `password_change_required` for everything except change-password, me, refresh and logout. |
| Authorization | Role checks plus object-level scoping in every service. Citizens see only their own complaints; officers only their department (others return 404); workers only their assignments. Administrators get 403 on all operational endpoints (BR-37). |
| Privacy | Citizens never see worker identity, and workers never see citizen identity. Public map markers are rounded to 3 decimals (about 100 m) with no ID or title. Admin analytics are de-identified, and audit records hold identifiers only. |
| Uploads | Byte cap enforced while streaming; format sniffed from content (JPEG/PNG/WebP only); dimensions and pixel count checked from the header *before* decoding; EXIF orientation applied; image re-encoded as JPEG (longest edge 1920 px), which strips all metadata including GPS. Files get random names in non-public storage and are served only through an authorised `/api/photos/{id}`. |
| Web hardening | Rate limiting on `/api/auth/*`; ProblemDetails without stack traces; `nosniff`, `X-Frame-Options: DENY`, CSP and Referrer-Policy headers; antiforgery on every portal POST; forwarded headers from the proxy; Swagger only in Development. |
| Secrets | None in source control. `appsettings.json` ships empty secrets; Compose reads `.env`, which is git-ignored. |

## Data model (main tables)

`AspNetUsers` (`ApplicationUser`: FullName, DepartmentId, IsActive, MustChangePassword) · `RefreshTokens` ·
`Departments` · `Wards` (with centroid) · `Categories` (→ Department, default priority) · `ResolutionPolicies` ·
`Complaints` (number, citizen, category, ward, department, location, status, priority, due/verified/resolved times,
reopen count, handling officer, RowVersion) · `Assignments` (worker, status, status before assignment, notes, timestamps, return count) ·
`WorkLogs` · `ComplaintPhotos` (kind Report/Before/After, storage key, dimensions) · `ComplaintHistory` ·
`ReopenRequests` · `PortalTickets` (hashed single-use Portal sign-on tickets) · `CitizenCalls` (officer, outcome, internal notes, time; cascade-deleted with the complaint) · `AuditEvents`.

## API surface

| Area | Endpoints |
|---|---|
| Auth `/api/auth` | `register`, `login`, `portal-ticket` (single sign-on into the Portal), `refresh`, `logout`, `me`, `change-password`, `forgot-password`, `reset-password` |
| Lookups | `GET /api/lookups` |
| Citizen `/api/complaints` | list, create, detail, `{id}/photos`, `{id}/reopen-requests` |
| Photos | `GET /api/photos/{id}` (per-role access check) |
| Officer `/api/officer` | `dashboard`, `complaints` (filter/search/`mine`/page), detail (citizen phone only for the handling officer), `complaints/{id}/calls`, `eligible-workers`, `verify`, `reject`, `priority`, `department`, `assign`, `review`, `reopen`, `reopen-requests`, `reopen-requests/{id}/decide` |
| Worker `/api/worker/assignments` | list, detail, `accept`, `decline`, `start`, `logs`, `photos?kind=Before|After`, `submit` |
| Insights | `GET /api/map/complaints`, `GET /api/analytics/summary` (scope depends on role) |
| Profile `/api/profile` | `GET`, `PUT` (own name and phone, every role) |
| Admin `/api/admin` | `tickets/dashboard`, `tickets` (de-identified list), `tickets/{id}/handling-officer`, `users` (CRUD, role, reset-password, `{id}` account monitoring, `sign-out-everywhere`, `unlock`), `departments`, `wards`, `categories`, `resolution-policies`, `audit`, `fixtures/import` (feature-flagged) |
| Health | `GET /health` |

Errors are RFC 7807 ProblemDetails with `code` and `traceId`; validation failures also carry `errors`.

## Frontend

Angular 22 standalone components, zoneless change detection and signals throughout.

- `core/`: `AuthService` (in-memory token, silent refresh on start-up, one shared in-flight refresh), a functional `authInterceptor` (refreshes once on 401 and retries; redirects on `password_change_required`), `authGuard`, `roleGuard`, `guestGuard`, typed API clients and error normalisation.
- `shared/`: status and priority badges, timeline, alerts, a Leaflet `MapView` (pick mode, markers), a Chart.js `ChartView`, and `SecureImage` (loads authorised photos as blob URLs).
- `features/`: lazy-loaded routes per role (auth, citizen, officer, worker, map, analytics, admin).
- Route guards are a convenience. The API enforces every rule.

## Operations Portal

MVC/Razor host for municipal staff (officers, field workers and administrators), served by nginx under the web app at `/portal` (`Portal:PathBase`), so
there is one address. Signing in normally happens in the web app. Its "Operations Portal" menu item gets a single-use,
60-second ticket from `POST /api/auth/portal-ticket` (stored as a SHA-256 hash in `PortalTickets`) and form-posts it to
`/portal/Account/Sso`. The Portal redeems it with an atomic conditional update, so it works only once, then re-checks
that the account is active, has no pending password change and has a staff role (Officer, FieldWorker or Administrator), and issues its
cookie. Unauthenticated Portal requests are redirected to the web app (`Portal:SsoUrl`), which signs the user in and
returns them to the page they asked for. API logout also deletes the Portal cookie. The fallback local sign-in uses
`AuthService.AuthenticateAsync`, so lockout and audit behave exactly as in the API. Citizens and accounts
that must change their password are refused.

- **Officers:** queue (with a *My tickets* filter), citizen contact (Call link and call log for the handling officer), detail and actions (verify, reject, priority, assign, review, reopen), photos, reopen-request decisions, and printable *Overdue* and *Summary* reports.
- **Field workers:** *My assignments*: accept or decline, start work, work log, before/after evidence upload (re-encoded, metadata stripped) and submit for review. They see only their own assignments and never the citizen's identity.
- **Everyone:** *My profile* (`/Profile`).
- **Administrators:** users (list, create staff accounts with a generated one-time password, account monitoring and security actions), de-identified ticket dashboard with routing to a handling officer (their home page), audit viewer, a de-identified summary, and the synthetic fixture-pack import. The import is behind a feature flag and only accepts packs marked `synthetic: true` with `.example` or `.test` emails.

## Configuration

| Key | Purpose |
|---|---|
| `ConnectionStrings:InfraPulse` | SQL Server |
| `Jwt:SigningKey` / `Issuer` / `Audience` / `AccessTokenMinutes` / `RefreshTokenDays` | Token settings |
| `Auth:SecureCookies` | `Secure` flag on cookies (true behind HTTPS) |
| `Bootstrap:AdminEmail` / `AdminPassword` | First administrator |
| `Seed:DemoData` / `DemoPassword` / `FixturePath` | Synthetic demo pack |
| `Fixtures:ImportEnabled` | Admin fixture import |
| `Storage:RootPath` | Photo and data-protection key storage (shared by API and Portal) |
| `Uploads:*` | Size, pixel, dimension and output limits |
| `ServiceArea:*` | Allowed bounding box, map centre, public precision |
| `RateLimiting:AuthPermitPerMinute` | Auth endpoint rate limit |
| `Database:ApplyMigrations` / `SkipInitialization` | Start-up behaviour |
