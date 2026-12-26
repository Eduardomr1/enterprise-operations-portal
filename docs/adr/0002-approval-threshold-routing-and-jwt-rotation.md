# Approval Threshold Routing, Refresh Token Family Rotation, and Out-of-Lock Webhooks

OpsCore ERP enforces three foundational security and operational boundaries:
1. **Approval routing** resolves department-specific `ApprovalPolicy` tiers first, falls back to `GLOBAL` tiers, and escalates unmatched amounts to `ExecutiveCommittee` with a 72-hour SLA—while enforcing Separation of Duties (SoD) so a requester cannot self-approve even via an active out-of-office delegation.
2. **JWT authentication** pairs short-lived HS256 access tokens with SHA-256 hashed rotating refresh tokens grouped by `TokenFamilyId`; replaying any already-revoked token immediately revokes the entire token family and records an `Auth.TokenReuseDetected` audit event.
3. **Outbound webhooks** (Monday.com GraphQL and Wrike REST, HMAC-SHA256 signed) execute strictly *after* the ACID budget/order transaction commits so downstream network latency or outages never hold SQL Server locks or roll back committed financial ledger entries.

## Considered Options

- **Stateless long-lived JWTs without refresh rotation**: Eliminates database lookups on refresh, but cannot detect stolen refresh token replay or revoke compromised sessions immediately.
- **Synchronous in-transaction webhook dispatch**: Guarantees external sync before returning 200 OK, but couples ACID financial locks to third-party HTTP latency and causes partial rollbacks on transient provider outages.
- **Implicit default approval when no threshold policy matches**: Risks unreviewed high-value spend; escalating unmatched amounts to `ExecutiveCommittee` fails safe.

## Consequences

- Downstream webhook failures transition deliveries through exponential backoff (`Failed`) into `DeadLetter`, requiring an idempotent administrative replay endpoint (`POST /api/v1/webhooks/dlq/{id}/replay`) to re-dispatch safely.
- Approval evaluations must accept requester context when validating active out-of-office delegations so SoD violations are blocked deterministically at evaluation and approval time.
