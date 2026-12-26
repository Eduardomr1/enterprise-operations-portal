# OpsCore ERP — Enterprise Operations & Financial Portal

[![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![ASP.NET Core Web API](https://img.shields.io/badge/ASP.NET%20Core-Web%20API-512BD4?logo=dotnet&logoColor=white)](https://learn.microsoft.com/aspnet/core/)
[![Blazor Interactive Server](https://img.shields.io/badge/Blazor-Interactive%20Server-512BD4?logo=blazor&logoColor=white)](https://dotnet.microsoft.com/apps/aspnet/web-apps/blazor)
[![SQL Server 2022](https://img.shields.io/badge/SQL%20Server-2022%20ACID-CC2927?logo=microsoftsqlserver&logoColor=white)](https://www.microsoft.com/sql-server)
[![Clean Architecture](https://img.shields.io/badge/Architecture-Clean%20Architecture-0f172a)](#architecture-overview)
[![License: MIT](https://img.shields.io/badge/License-MIT-059669.svg)](#license)

**OpsCore ERP** (`enterprise-operations-portal`) is a production-grade full-stack enterprise portal for **operational order workflows, ACID departmental budget management, executive financial KPIs, and HMAC-signed webhook automation** (Monday.com & Wrike connectors).

Built with **.NET 9 (C# 13)**, **ASP.NET Core Web API**, **Blazor**, **Entity Framework Core 9 + Dapper** (hybrid CQRS persistence), **OpenTelemetry + Prometheus**, and **Microsoft SQL Server 2022**.

![OpsCore Portal Preview](docs/portal-preview.svg)

---

## Architecture Overview

The solution enforces **Clean Architecture** with strict inward dependency flow and **Central Package Management** (`Directory.Packages.props`):

```mermaid
flowchart LR
    subgraph Client["Presentation Tier"]
        WEB["OpsCore.Web<br/>Blazor Interactive Server<br/>(Features: Dashboard, Orders, Finance, Vendors, Integrations, Audit)"]
    end

    subgraph ApiTier["API Tier"]
        API["OpsCore.Api<br/>ASP.NET Core 9 Web API<br/>JWT Bearer • FluentValidation • RFC 7807 ProblemDetails"]
        SIM["Webhook Simulator<br/>/api/v1/webhooks/simulator/{provider}<br/>HMAC-SHA256 Verifier"]
    end

    subgraph CoreTier["Core Domain & Use Cases"]
        APP["OpsCore.Application<br/>Services • DTOs • FluentValidation • Contracts"]
        DOM["OpsCore.Domain<br/>Rich Entities • Budget Invariants • State Machine"]
    end

    subgraph InfraTier["Infrastructure Tier"]
        EF["EF Core 9 (Write Side)<br/>Unit of Work • ACID Tx • RowVersion"]
        DAP["Dapper (Read Side)<br/>Indexed Views NOEXPAND • Stored Procs"]
        WH["Webhook Dispatcher<br/>Monday.com GraphQL & Wrike REST"]
    end

    subgraph DataTier["Persistence"]
        SQL[("Microsoft SQL Server 2022<br/>Schemas: erp, auth, integration<br/>Indexed Views & ACID SPs")]
    end

    WEB -- "Typed HttpClient + Auto Refresh Rotation" --> API
    API --> APP
    APP --> DOM
    API --> EF
    API --> DAP
    APP --> WH
    EF --> SQL
    DAP --> SQL
    WH -- "POST + X-OpsCore-Signature-256" --> SIM
```

### Order Approval ACID + Webhook Sequence

```mermaid
sequenceDiagram
    autonumber
    participant UI as Blazor Portal
    participant API as OrdersController
    participant SVC as OperationalOrderService
    participant DB as SQL Server (ACID Tx)
    participant WH as WebhookDispatcher
    participant EXT as Monday.com / Wrike Receiver

    UI->>API: POST /api/v1/orders/{id}/approve (Bearer JWT)
    API->>SVC: ApproveAsync(orderId, approverId)
    SVC->>DB: BEGIN TRANSACTION
    SVC->>DB: Lock & verify AvailableBudget >= EstimatedAmount
    SVC->>DB: Reserve funds + Set Status=Approved + Insert Commitment Ledger
    DB-->>SVC: COMMIT (Atomic)
    SVC->>WH: DispatchOrderEventAsync("order.approved")
    WH->>EXT: POST payload + X-OpsCore-Signature-256 (HMAC-SHA256)
    EXT-->>WH: 202 Accepted (externalTaskId: MON-ITEM-xxxxx)
    WH->>DB: Persist WebhookDeliveryLog + Attach ExternalTaskId
    API-->>UI: 200 OK OperationalOrderDetailDto
```

---

## Key Engineering Highlights

| Pillar | Implementation |
| --- | --- |
| **Clean Architecture** | Pure `OpsCore.Domain` (zero NuGet dependencies), `OpsCore.Application`, `OpsCore.Infrastructure`, `OpsCore.Api`, `OpsCore.Web`. |
| **Hybrid EF Core 9 + Dapper** | EF Core 9 manages transactional writes, aggregates, and `RowVersion` optimistic concurrency; **Dapper** executes low-latency KPI queries directly against SQL Server materialized **Indexed Views** (`WITH (NOEXPAND)`). |
| **ACID Budget Governance** | Strict `CHECK` constraints (`ReservedAmount + SpentAmount <= AnnualBudget`), `UPDLOCK/HOLDLOCK` stored procedures (`erp.usp_ApproveOperationalOrder`, `erp.usp_CompleteOperationalOrder`), and immutable General Ledger postings (`BudgetAllocation`, `Commitment`, `Expense`, `Reversal`, `Adjustment`). |
| **JWT + Refresh Token Rotation** | HS256 JWT access tokens with role policies (`Admin`, `OperationsManager`, `FinancialAnalyst`, `Operator`), SHA-256 hashed rotating refresh tokens, and **reuse-attack detection** that revokes the entire token family immediately on replay. |
| **RFC 7807 ProblemDetails** | Native .NET 9 `IExceptionHandler` (`GlobalExceptionHandler`) + `FluentValidationActionFilter` returning standardized `application/problem+json` responses with `traceId` and semantic `errorCode`. |
| **Monday.com & Wrike Automation** | Outbound connectors construct provider-authentic payloads (Monday.com GraphQL `create_item` mutations and Wrike v4 task payloads), sign them with `HMAC-SHA256`, record delivery latency/status, and include a built-in local simulator receiver for zero-credential end-to-end verification. |
| **Immutable Audit & Compliance Trail** | Strictly append-only `AuditEvent` records (`erp.AuditEvents`) capture order lifecycle transitions, ACID budget allocations, vendor cap governance events, logins, and refresh token replay attacks with structured JSON metadata, indexed chronological queries, and RFC 4180 CSV compliance exports. |
| **Vendor Registry & Spend Cap Governance** | `erp.Vendors` registry enforces unique vendor codes/Tax IDs, `CHECK` constraints (`CommittedSpend <= AnnualContractCap`), risk ratings (`Low`, `Medium`, `High`), optimistic concurrency (`RowVersion`), real-time utilization tracking, and Finance audit logging. |
| **Multi-Level Approval Policies** | `erp.ApprovalPolicies` defines monetary threshold tiers per department with automatic `GLOBAL` fallback routing, SLA escalation clocks, executive sign-off flags, conflict detection on overlapping ranges, and an interactive Blazor `/approvals` simulator. |
| **OpenTelemetry & Prometheus** | `OpsCore.Api` instruments ASP.NET Core, outbound `HttpClient`, and custom `OpsCore.Operations` (`System.Diagnostics.Metrics.Meter`) counters/histograms, exposing an anonymous Prometheus scraping endpoint at `GET /metrics` wired to a Docker Compose `prometheus` service. |
| **Reactive Blazor Portal** | Modular feature folders (`Auth`, `Dashboard`, `Orders`, `Finance`, `Forecast`, `Approvals`, `Vendors`, `Integrations`, `Audit`), dynamic multi-criteria filtering, inline SVG cashflow & budget visualizations, contract utilization bars, JSON metadata inspection, and RFC 4180 UTF-8 CSV & JSON report downloads. |

---

## Repository Structure

```text
enterprise-operations-portal/
├── .github/workflows/ci.yml              # GitHub Actions CI (.NET 9 build + tests)
├── database/
│   ├── 01_schema_and_indexes.sql         # Idempotent schemas, constraints, covering/filtered indexes & Indexed Views
│   ├── 02_stored_procedures.sql          # ACID stored procedures (Approve, Complete, Executive KPIs)
│   └── 03_seed_data.sql                  # Idempotent MERGE enterprise seed dataset
├── docs/
│   └── portal-preview.svg                # Executive Dashboard, Burn-Rate Forecast & Approval Simulator preview
├── observability/
│   └── prometheus.yml                    # Prometheus scrape target configuration for opscore-api /metrics
├── src/
│   ├── OpsCore.Domain/                   # Core entities, enums, budget invariants, order state machine, exceptions
│   ├── OpsCore.Application/              # Contracts, DTOs, FluentValidation validators, application services
│   ├── OpsCore.Infrastructure/           # EF Core 9 DbContext, UoW, Repositories, Dapper analytics, JWT, PBKDF2, Webhooks, CSV
│   ├── OpsCore.Api/                      # REST API v1, GlobalExceptionHandler (RFC 7807), OpenTelemetry /metrics, Swagger
│   └── OpsCore.Web/                      # Blazor Interactive Server modular dashboard & typed API client
├── tests/
│   ├── OpsCore.UnitTests/                # Domain invariants, validators, PBKDF2/JWT security, HMAC & CSV tests
│   ├── OpsCore.IntegrationTests/         # Full HTTP end-to-end WebApplicationFactory & /metrics tests
│   └── e2e/                              # Standalone Playwright E2E browser suite (login, KPIs, vendors, forecast, approvals)
├── Directory.Build.props                 # Unified .NET 9 / C# 13 build properties
├── Directory.Packages.props              # Central Package Management
├── Dockerfile.api                        # Multi-stage API container
├── Dockerfile.web                        # Multi-stage Blazor container
└── docker-compose.yml                    # SQL Server 2022 + sql-init + API + Blazor Web + Prometheus
```

---

## Quick Start

### Option A — Full Docker Compose Stack (Recommended)

Spins up **Microsoft SQL Server 2022**, runs all 3 idempotent `.sql` scripts automatically via `sql-init`, and starts both the Web API and Blazor Portal:

```bash
cp .env.example .env
docker compose up --build
```

- **Blazor Enterprise Portal:** `http://localhost:5200`
- **ASP.NET Core API Swagger UI:** `http://localhost:5100/swagger`
- **Health Check:** `http://localhost:5100/health`
- **OpenTelemetry Prometheus Metrics:** `http://localhost:5100/metrics`
- **Prometheus UI (Docker Compose):** `http://localhost:9090`

### Option B — Local Development (.NET 9 SDK + SQL Server LocalDB)

1. Apply the idempotent T-SQL scripts (or EF Core migrations) to your local SQL Server instance:
   ```powershell
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/01_schema_and_indexes.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/02_stored_procedures.sql
   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -i database/03_seed_data.sql
   ```
   *Alternatively, using the included reproducible EF Core 9 migration (`InitialCreate`):*
   ```bash
   dotnet tool restore
   dotnet ef database update --project src/OpsCore.Infrastructure --startup-project src/OpsCore.Infrastructure
   ```
2. Run the Web API:
   ```bash
   dotnet run --project src/OpsCore.Api
   ```
3. In a second terminal, run the Blazor Portal:
   ```bash
   dotnet run --project src/OpsCore.Web
   ```

### Seeded Demo Accounts

All demo personas share password **`OpsAdmin2026!`**:

| Email | Role | Permissions |
| --- | --- | --- |
| `admin@opscore.local` | `Admin` | Full access (orders, approvals, budget allocations, webhooks) |
| `ops.manager@opscore.local` | `OperationsManager` | Orders, approvals, workflow execution, webhooks |
| `fpna.analyst@opscore.local` | `FinancialAnalyst` | Dashboards, order creation, budget allocations, ledger exports |

---

## API Endpoint Reference (`/api/v1`)

### Authentication (`/api/v1/auth`)
| Method | Route | Auth | Description |
| --- | --- | --- | --- |
| `POST` | `/api/v1/auth/register` | Public | Register user and issue JWT + refresh token pair |
| `POST` | `/api/v1/auth/login` | Public | Authenticate user with PBKDF2-SHA256 verification |
| `POST` | `/api/v1/auth/refresh` | Public | Rotate refresh token (revokes whole token family on reuse) |
| `POST` | `/api/v1/auth/revoke` | Bearer | Revoke active refresh token on sign-out |
| `GET` | `/api/v1/auth/me` | Bearer | Retrieve authenticated user profile |

### Operational Orders (`/api/v1/orders`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/orders` | Authenticated | Paginated, dynamically filtered & sorted order list |
| `GET` | `/api/v1/orders/{id}` | Authenticated | Full order detail with SKU line items |
| `POST` | `/api/v1/orders` | Authenticated | Create draft or immediately submitted operational order |
| `PUT` | `/api/v1/orders/{id}` | Authenticated | Edit draft order metadata and SKU lines |
| `POST` | `/api/v1/orders/{id}/submit` | Authenticated | Transition `Draft` -> `PendingApproval` |
| `POST` | `/api/v1/orders/{id}/approve` | `CanApproveOrders` | ACID approve + reserve budget + ledger + Monday/Wrike webhook |
| `POST` | `/api/v1/orders/{id}/reject` | `CanApproveOrders` | Reject pending order with mandatory reason |
| `POST` | `/api/v1/orders/{id}/start` | `CanApproveOrders` | Transition `Approved` -> `InProgress` + webhook |
| `POST` | `/api/v1/orders/{id}/complete` | `CanApproveOrders` | ACID settlement of actuals + variance ledger posting + webhook |
| `POST` | `/api/v1/orders/{id}/cancel` | `CanApproveOrders` | Cancel order and reverse budget reservation if approved |
| `GET` | `/api/v1/orders/export/csv` | Authenticated | Export filtered orders as RFC 4180 UTF-8 CSV |

### Corporate Finance & Dashboard (`/api/v1/finance`, `/api/v1/dashboard`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/dashboard/executive` | Authenticated | Dapper executive KPIs (budget envelopes, monthly cashflow, SLA, webhook health) |
| `GET` | `/api/v1/finance/departments` | Authenticated | Department budget balances and utilization percentages |
| `POST` | `/api/v1/finance/departments/allocations` | `CanManageFinance` | ACID supplemental budget allocation + ledger entry |
| `GET` | `/api/v1/finance/ledger` | Authenticated | Filterable, paginated immutable financial ledger |
| `GET` | `/api/v1/finance/ledger/export/csv` | Authenticated | Export filtered ledger as CSV |
| `GET` | `/api/v1/forecast/portfolio` | Authenticated | Compute departmental monthly burn rate, EOY projections, runway & variance risk posture |
| `GET` | `/api/v1/forecast/export/csv` | Authenticated | Export executive budget forecast scorecard as UTF-8 CSV |

### Multi-Level Approval Policies & Threshold Governance (`/api/v1/approval-policies`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/approval-policies` | Authenticated | List configured approval threshold tiers (optional `?departmentCode=` filter) |
| `GET` | `/api/v1/approval-policies/{id}` | Authenticated | Retrieve a specific approval policy tier by identifier |
| `POST` | `/api/v1/approval-policies` | `CanManageFinance` | Create an approval policy tier with overlap checks + immutable `ApprovalPolicy.Created` audit event |
| `PUT` | `/api/v1/approval-policies/{id}/delegation` | `CanManageFinance` | Configure time-bounded out-of-office delegation on a policy tier + audit event |
| `DELETE` | `/api/v1/approval-policies/{id}/delegation` | `CanManageFinance` | Clear active out-of-office delegation on a policy tier + audit event |
| `POST` | `/api/v1/approval-policies/evaluate` | Authenticated | Evaluate an operation amount and department against active tiers (with `GLOBAL` fallback, active delegation, and Separation of Duties escalation) |

### Vendor Registry & Contract Spend Cap Governance (`/api/v1/vendors`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/vendors` | Authenticated | Paginated vendor registry filtered by `search`, `riskRating`, and `isActive` |
| `GET` | `/api/v1/vendors/{id}` | Authenticated | Retrieve vendor profile, annual contract cap, committed spend, and utilization |
| `POST` | `/api/v1/vendors` | `CanManageFinance` | Register vendor with unique `Code` and `TaxId` + immutable `Vendor.Created` audit event |
| `PUT` | `/api/v1/vendors/{id}` | `CanManageFinance` | Update vendor details, risk rating, active status, or annual cap (`>= CommittedSpend`) |
| `POST` | `/api/v1/vendors/{id}/spend` | `CanManageFinance` | Record committed spend with strict annual contract cap validation (`422 ProblemDetails` on breach) |
| `GET` | `/api/v1/vendors/export/csv` | Authenticated | Export filtered vendor registry and utilization metrics as RFC 4180 UTF-8 CSV |

### Webhooks & External Automation (`/api/v1/webhooks`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/webhooks/subscriptions` | Authenticated | List Monday.com / Wrike / generic webhook connectors |
| `POST` | `/api/v1/webhooks/subscriptions` | `CanManageWebhooks` | Register signed webhook connector |
| `PATCH` | `/api/v1/webhooks/subscriptions/{id}/toggle` | `CanManageWebhooks` | Activate or pause a connector |
| `POST` | `/api/v1/webhooks/subscriptions/{id}/test` | `CanManageWebhooks` | Send signed `webhook.ping` connectivity test |
| `GET` | `/api/v1/webhooks/deliveries` | Authenticated | Inspect outbound payload, HMAC header, HTTP status & latency |
| `POST` | `/api/v1/webhooks/deliveries/{id}/retry` | `CanManageWebhooks` | Manually retry a failed/dead-letter delivery |
| `GET` | `/api/v1/webhooks/dlq` | Authenticated | List dead-lettered webhook deliveries awaiting administrative replay |
| `POST` | `/api/v1/webhooks/dlq/{id}/replay` | `CanManageWebhooks` | Idempotently replay a dead-letter webhook delivery with audit trail & Prometheus metric |
| `POST` | `/api/v1/webhooks/simulator/{provider}` | Public (HMAC) | Built-in Monday.com & Wrike receiver verifying `X-OpsCore-Signature-256` |

### Immutable Audit Trail & Compliance Feed (`/api/v1/audit`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/api/v1/audit` | Authenticated | Paginated immutable compliance activity feed filtered by `category`, `action`, `entityType`, `search`, `fromUtc`, and `toUtc` |
| `GET` | `/api/v1/audit/export/csv` | Authenticated | Export filtered immutable audit events (including structured JSON metadata) as RFC 4180 UTF-8 CSV |

### Observability & Metrics (`/metrics`)
| Method | Route | Policy | Description |
| --- | --- | --- | --- |
| `GET` | `/health` | Public | ASP.NET Core health check including EF Core database connectivity |
| `GET` | `/metrics` | Public | OpenTelemetry Prometheus text exposition endpoint (`OpsCore.Operations` custom meter + ASP.NET Core & HttpClient telemetry) |

Prometheus scraping is pre-configured in [`observability/prometheus.yml`](observability/prometheus.yml) and wired into `docker-compose.yml` on port `9090`.

---

## Testing & Verification

### .NET Unit & Integration Tests

Run the complete Unit & Integration test suites (no external database required—integration tests execute against an in-memory relational SQLite engine with real `WebApplicationFactory` HTTP loopback to the webhook simulator and `/metrics` exporter):

```bash
dotnet test OpsCore.sln --configuration Release --verbosity normal
```

### Playwright End-to-End Browser Suite (`tests/e2e/`)

A standalone Playwright suite verifies the live Blazor Portal across JWT login, Executive Dashboard KPIs, `/vendors`, `/forecast`, and the `/approvals` routing simulator without impacting `.NET` CI builds:

```bash
cd tests/e2e
npm install
npx playwright install chromium
OPSCORE_WEB_URL=http://localhost:5200 npm test
```

---

## Architectural Decision Records (ADRs)

1. **ADR-01: Hybrid EF Core 9 + Dapper Persistence** — EF Core 9 handles aggregate writes, domain invariant enforcement, and optimistic concurrency (`RowVersion`), while Dapper reads pre-aggregated SQL Server Indexed Views (`WITH (NOEXPAND)`) for zero-overhead executive dashboards.
2. **ADR-02: Refresh Token Family Reuse Detection** — Refresh tokens are stored exclusively as SHA-256 digests grouped by `TokenFamilyId`. Replaying a previously rotated token triggers immediate revocation of the entire token family, mitigating credential theft.
3. **ADR-03: Out-of-Lock Outbound Webhooks** — Monday.com and Wrike HTTP dispatches execute *after* the ACID database transaction commits so external network latency or downstream outages never hold SQL Server row locks or roll back committed financial ledgers.
4. **ADR-04: Centralized RFC 7807 Error Contract** — Both validation failures (`FluentValidationActionFilter`) and domain/concurrency exceptions (`GlobalExceptionHandler`) emit consistent `application/problem+json` contracts containing `traceId` and machine-readable `errorCode`.

---

## License

MIT License — Developed by **Eduardo Maytorena**.
