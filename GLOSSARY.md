# OpsCore ERP

Enterprise operations and financial governance portal managing departmental budgets, operational order lifecycles, vendor spend caps, multi-level approval routing, and signed outbound webhooks.

## Language

### Operations & Budgeting

**Department**:
An organizational unit with a unique code, cost center, and annual budget envelope partitioned into available, reserved, and spent balances.
_Avoid_: Team, division, org unit

**Operational Order**:
A budgeted request for infrastructure, software, equipment, compliance, logistics, or professional services that progresses from draft through approval and execution to financial settlement.
_Avoid_: Ticket, purchase order, operational incident, work item

**Order Line**:
An itemized SKU entry on a draft **Operational Order** specifying quantity and unit price; when present, the sum of order lines determines the order's estimated amount.
_Avoid_: Line item, cart item

**Financial Ledger Entry**:
An immutable, chronologically posted monetary record tied to a **Department** (and optionally an **Operational Order**) representing a budget allocation, commitment, expense, reversal, or adjustment.
_Avoid_: Transaction, journal row, accounting entry

**Vendor**:
An external supplier registered under a unique code and tax identifier with a risk rating and an annual contract spend cap that committed spend cannot exceed.
_Avoid_: Supplier, provider, contractor

### Approval Governance

**Approval Policy**:
A non-overlapping monetary **Threshold Tier** scoped to a **Department** (or `GLOBAL` fallback) that defines the required approver role, SLA escalation window, and whether executive sign-off is mandatory.
_Avoid_: Approval rule, routing rule

**Threshold Tier**:
An inclusive monetary range (`MinAmount` to `MaxAmount`) within an **Approval Policy** used to match an **Operational Order** amount to an approval level.
_Avoid_: Bracket, band, tier range

**Approval Delegation**:
A time-bounded out-of-office assignment on an **Approval Policy** that temporarily transfers approval authority from the primary approver role to a named delegate user.
_Avoid_: Proxy, substitute, forwarding rule

**Separation of Duties (SoD)**:
A governance invariant forbidding the requester of an **Operational Order** from approving their own request, whether directly or through an active **Approval Delegation**.
_Avoid_: Self-approval check, conflict check

### Security & Audit

**Refresh Token Family**:
A chain of rotating refresh tokens originating from a single authentication session; replaying any previously rotated token immediately revokes the entire family.
_Avoid_: Session chain, token group

**Audit Event**:
An append-only compliance record capturing who performed a sensitive action across orders, finance, authentication, or integrations, along with structured metadata.
_Avoid_: Activity log, system log

### External Integrations

**Webhook Subscription**:
A registered outbound connector (Monday.com, Wrike, or generic) with a target endpoint, signing secret, subscribed event types, and retry limit.
_Avoid_: Integration hook, callback config

**Webhook Delivery**:
A signed outbound dispatch attempt for a **Webhook Subscription** and domain event, tracking HTTP outcome, latency, attempt count, and exponential retry schedule.
_Avoid_: Webhook call, notification log

**Dead-Letter Delivery**:
A **Webhook Delivery** that exhausted its retry limit without succeeding and requires explicit administrative replay to re-dispatch.
_Avoid_: Failed webhook, dropped event
