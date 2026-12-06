# Modular monolith vs microservices

The plan calls for a documented comparison. The application **remains a modular monolith** in v1.

## Current design

One deployable backend core (Domain, Application, Infrastructure) runs in two hosts (API, Portal) over one SQL Server
database. Module boundaries are enforced in code: application services per bounded area, ports for infrastructure,
and the complaint aggregate as the single owner of lifecycle rules.

## Candidate service split (if InfraPulse grew)

| Candidate service | Owns | Main interactions |
|---|---|---|
| Identity | users, roles, refresh tokens | issues JWTs; publishes `UserDeactivated` and `RoleChanged` |
| Complaints | complaints, history, reopen requests, assignments, work logs | core workflow; publishes lifecycle events |
| Media | photo processing and storage | called on upload; serves authorised photo streams |
| Reference data | departments, wards, categories, policies | read-mostly; cached by others |
| Insights | map and analytics read models | consumes lifecycle events (CQRS projection) |
| Audit | append-only audit log | consumes events from all services |

## Comparison

| Criterion | Modular monolith (chosen) | Microservices |
|---|---|---|
| Lifecycle consistency | One transaction covers the complaint, its assignment, history and audit; `rowversion` gives simple optimistic concurrency | Needs sagas or outbox patterns across Complaints and Audit; eventual consistency in read models |
| Authorization and privacy | Object-level rules sit next to the data in one codebase; easy to test end to end | Must be re-implemented or propagated per service; more places to get privacy wrong |
| Operational cost | 4 containers, fits an 8 GB laptop | Separate deployables plus a broker, gateway, service discovery and distributed tracing |
| Team size | Fits a single developer or a small team | Pays off with several autonomous teams |
| Independent scaling | The whole API scales together (enough at municipal scale) | Media processing and Insights could scale separately |
| Fault isolation | Bounded image processing and limits contain the main resource risk | Better isolation (for example, the media service crashing does not stop submissions) |
| Testing | In-process integration tests against real SQL Server | Contract tests and more complex environments needed |
| Deployment | One pipeline | Per-service pipelines and versioned contracts |

## Decision

For a municipal-scale capstone with one team, a modular monolith gives strong consistency, simpler security reasoning
and low operating cost. The design keeps a later split open:

- Ports (`IFileStorage`, `IImageProcessor`, `INotificationSender`) are natural seams for extracting the **Media** and **Notifications** services.
- `AuditLog` and `ComplaintHistory` are append-only, so an outbox and event publication could be added without changing callers.
- **Insights** is read-only over the same tables, so it is the first candidate for a separate read model.
