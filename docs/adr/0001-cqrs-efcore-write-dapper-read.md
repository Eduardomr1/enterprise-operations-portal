# Hybrid CQRS Persistence: EF Core for ACID Writes, Dapper + Indexed Views for Executive Reads

OpsCore ERP separates transactional state mutations from high-volume executive analytics across a single SQL Server database. All aggregate writes (orders, departmental budgets, ledger postings, approval policies, vendors, and audit events) execute through Entity Framework Core 9 with explicit transactions and `RowVersion` optimistic concurrency, while executive dashboard KPIs and cashflow summaries are queried via Dapper directly against SQL Server materialized Indexed Views (`WITH (NOEXPAND)`).

## Considered Options

- **EF Core for both reads and writes**: Simpler single-ORM stack, but LINQ-to-SQL aggregations over growing `FinancialLedgerEntries` and `OperationalOrders` tables incur unnecessary change-tracking overhead and prevent direct `WITH (NOEXPAND)` hints on SQL Server Indexed Views.
- **Full event sourcing with separate read store**: High operational complexity (projection lag, eventual consistency, dual infrastructure) unwarranted for an ACID ERP budget ledger where immediate consistency is mandatory.

## Consequences

- Write-side domain invariants stay centralized inside `OpsCore.Domain` entities and SQL `CHECK` constraints (`ReservedAmount + SpentAmount <= AnnualBudget`).
- Read-side Dapper queries must maintain a SQLite-compatible SQL fallback branch so `OpsCore.IntegrationTests` can run hermetically against in-memory relational SQLite without requiring an external SQL Server instance.
