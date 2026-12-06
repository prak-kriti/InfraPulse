# AWS reference architecture and deployment guide

> **Documentation only.** InfraPulse v1 is a synthetic-data capstone. Per the project plan, it is **not** deployed as a
> public or real municipal production service. This document describes how the containerised system *would* map onto
> AWS, so the design can be reviewed and assessed. Nothing here has been provisioned.

## Target architecture

```
                Route 53 (DNS)
                     │
            CloudFront + AWS WAF  ──── S3 (Angular build, private bucket, OAC)
                     │  /api/*
          Application Load Balancer (HTTPS, ACM certificate)
             │                              │
   ECS Fargate service: api        ECS Fargate service: portal   (private subnets, 2 AZs)
             │                              │
             ├──────────── Amazon EFS (shared photo storage + data-protection keys) ──┤
             │
     Amazon RDS for SQL Server (Multi-AZ, encrypted, private subnets)

 Secrets Manager (JWT key, DB password, bootstrap admin) · CloudWatch Logs/Alarms · ECR (images) · KMS
```

| Concern | AWS service | Notes |
|---|---|---|
| Static SPA | S3 + CloudFront | Origin access control; CloudFront function for the SPA fallback; the security headers from `deploy/nginx.conf` become a response-headers policy |
| API routing | CloudFront behaviour `/api/*` → ALB | Keeps the refresh cookie same-origin (`SameSite=Strict`, `Path=/api/auth`) |
| Compute | ECS on Fargate | Images `deploy/dotnet.Dockerfile` (API, Portal), from ECR; 0.5 vCPU / 1 GB tasks, minimum 2 tasks per service across AZs |
| Database | RDS for SQL Server (Web/Standard edition) | Multi-AZ, storage encryption with KMS, automated backups (7–35 days), no public access, TLS enforced |
| Photo storage | EFS (simplest lift) **or** S3 behind a new `IFileStorage` adapter (preferred long-term) | The `IFileStorage` port already isolates storage. An S3 adapter would use private objects served through the authorised `/api/photos/{id}` endpoint, never public URLs. |
| Secrets | Secrets Manager → ECS task secrets | `Jwt__SigningKey`, `ConnectionStrings__InfraPulse`, `Bootstrap__AdminPassword` |
| TLS | ACM on ALB and CloudFront | Set `Auth__SecureCookies=true` |
| Edge protection | AWS WAF | Managed core rule set, IP rate-based rule on `/api/auth/*` (in addition to the in-app limiter) |
| Logging | CloudWatch Logs (awslogs driver) | Serilog console output is already structured; set retention to 30–90 days |
| Monitoring | CloudWatch alarms | ALB 5xx rate, target health, RDS CPU/storage/connections, ECS task restarts |
| Data protection keys | EFS path or the `Amazon.AspNetCore.DataProtection.SSM` provider | Must be shared by all API and Portal tasks |

## Network

- VPC with 2 public subnets (ALB, NAT) and 2 private application subnets (ECS) and 2 private data subnets (RDS, EFS mount targets).
- Security groups: ALB → ECS on 8080 only; ECS → RDS on 1433; ECS → EFS on 2049. Nothing else is open inbound.
- ECS tasks reach ECR, Secrets Manager and CloudWatch through VPC endpoints, which avoids NAT costs and public egress.

## Deployment pipeline (extension of `.github/workflows/ci.yml`)

1. CI runs today: backend build and tests (unit plus SQL Server integration), frontend build and tests, image build, and the Compose smoke tests.
2. *(Not enabled)* On a tag: GitHub OIDC → IAM role (no long-lived keys) → push images to ECR → `aws s3 sync dist/frontend/browser` → CloudFront invalidation → `aws ecs update-service --force-new-deployment` for `api` and `portal`.
3. Database migrations: the API applies EF Core migrations at start-up (`Database:ApplyMigrations`). For production, prefer an idempotent script (`dotnet ef migrations script --idempotent`) run as a one-off ECS task before the rollout. Then set `Database__ApplyMigrations=false` on the services.
4. Rollback: redeploy the previous task-definition revision. Migrations should be additive (expand/contract) so the previous version keeps working.

## Environment variables per service

| Variable | api | portal |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT=Production` | ✔ | ✔ |
| `ConnectionStrings__InfraPulse` (secret) | ✔ | ✔ |
| `Jwt__SigningKey` (secret) | ✔ | — |
| `Bootstrap__AdminEmail`, `Bootstrap__AdminPassword` (secret) | ✔ (first run) | — |
| `Auth__SecureCookies=true` | ✔ | ✔ |
| `Storage__RootPath=/mnt/efs/infrapulse` | ✔ | ✔ |
| `Seed__DemoData` | `true` only for a demo environment | — |
| `Fixtures__ImportEnabled` | `false` | `false` (demo only) |

## Cost and sizing notes (indicative, not a quote)

The smallest highly available layout costs roughly: two Fargate services × 2 tasks, a Multi-AZ RDS SQL Server
instance (the largest cost item, and the SQL Server license is included), ALB, NAT or VPC endpoints, and
CloudFront/S3/EFS at demo traffic levels. For a short assessment demo, a single-AZ RDS instance and one task per
service cut costs a lot. Delete the stack after the demonstration.

## Checklist before any real deployment (out of scope for v1)

- [ ] Formal approval. v1 must not be used as a real municipal service.
- [ ] Replace synthetic data. Disable `Seed:DemoData` and fixture import.
- [ ] Real email delivery for password reset (currently a logging stub).
- [ ] Penetration test, DPIA/privacy review, accessibility audit (WCAG 2.2 AA).
- [ ] Backup/restore drill and RPO/RTO agreement.
- [ ] Malware scanning of uploads (for example, S3 + GuardDuty Malware Protection).
