using OpsCore.Application.Abstractions;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace OpsCore.Infrastructure.Persistence;

public sealed class DatabaseSeeder(
    OpsCoreDbContext dbContext,
    IPasswordHasher passwordHasher,
    ILogger<DatabaseSeeder> logger)
{
    public static readonly Guid DeptOpsId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    public static readonly Guid DeptFinId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid DeptEngId = Guid.Parse("11111111-1111-1111-1111-111111111103");
    public static readonly Guid DeptLogId = Guid.Parse("11111111-1111-1111-1111-111111111104");

    public static readonly Guid AdminUserId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    public static readonly Guid ManagerUserId = Guid.Parse("22222222-2222-2222-2222-222222222202");
    public static readonly Guid AnalystUserId = Guid.Parse("22222222-2222-2222-2222-222222222203");

    public static readonly Guid VendorCloudId = Guid.Parse("77777777-7777-7777-7777-777777777701");
    public static readonly Guid VendorComplianceId = Guid.Parse("77777777-7777-7777-7777-777777777702");
    public static readonly Guid VendorLogisticsId = Guid.Parse("77777777-7777-7777-7777-777777777703");

    public const string DefaultDemoPassword = "OpsAdmin2026!";

    public async Task SeedAsync(string? simulatorBaseUrl = null, CancellationToken cancellationToken = default)
    {
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        // Upgrade any T-SQL placeholder password hashes on first boot
        var usersToRehash = await dbContext.Users
            .Where(u => u.PasswordHash.StartsWith("SEED_REHASH_ON_BOOT:"))
            .ToListAsync(cancellationToken);

        foreach (var user in usersToRehash)
        {
            var plain = user.PasswordHash["SEED_REHASH_ON_BOOT:".Length..];
            user.UpdatePasswordHash(passwordHasher.Hash(plain));
        }

        if (usersToRehash.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Upgraded {Count} SQL-seeded user password hashes to PBKDF2-SHA256.", usersToRehash.Count);
        }

        if (await dbContext.Departments.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTime.UtcNow;
        var baseUrl = string.IsNullOrWhiteSpace(simulatorBaseUrl) ? "http://localhost:5100" : simulatorBaseUrl.TrimEnd('/');

        var deptOps = new Department("OPS-01", "Enterprise Operations", "CC-1000", 850_000m, DeptOpsId);
        deptOps.SeedBalances(78_500m, 142_000m);

        var deptFin = new Department("FIN-02", "Corporate Finance & FP&A", "CC-2000", 520_000m, DeptFinId);
        deptFin.SeedBalances(24_000m, 86_500m);

        var deptEng = new Department("ENG-03", "Platform Engineering", "CC-3000", 1_200_000m, DeptEngId);
        deptEng.SeedBalances(115_000m, 310_000m);

        var deptLog = new Department("LOG-04", "Supply Chain & Logistics", "CC-4000", 690_000m, DeptLogId);
        deptLog.SeedBalances(45_000m, 198_000m);

        await dbContext.Departments.AddRangeAsync([deptOps, deptFin, deptEng, deptLog], cancellationToken);

        var admin = new ApplicationUser("admin@opscore.local", "Eduardo Maytorena", passwordHasher.Hash(DefaultDemoPassword), UserRole.Admin, DeptOpsId, AdminUserId);
        var manager = new ApplicationUser("ops.manager@opscore.local", "Valeria Mendoza", passwordHasher.Hash(DefaultDemoPassword), UserRole.OperationsManager, DeptEngId, ManagerUserId);
        var analyst = new ApplicationUser("fpna.analyst@opscore.local", "Carlos Navarro", passwordHasher.Hash(DefaultDemoPassword), UserRole.FinancialAnalyst, DeptFinId, AnalystUserId);

        await dbContext.Users.AddRangeAsync([admin, manager, analyst], cancellationToken);

        var order1 = new OperationalOrder(
            $"ORD-{now.Year}-0001",
            "SQL Server High-Availability Cluster Upgrade",
            "Procurement and migration of secondary SQL Server Enterprise nodes for zero-downtime failover.",
            DeptEngId,
            ManagerUserId,
            OrderCategory.Infrastructure,
            OrderPriority.Critical,
            now.AddDays(-10),
            118_000m,
            "USD",
            new DateTime(now.Year, Math.Max(1, Math.Min(2, now.Month)), 10, 14, 0, 0, DateTimeKind.Utc));
        order1.AddLine("SQL-ENT-LIC", "SQL Server 2022 Enterprise Core Pack", 4m, 22_000m);
        order1.AddLine("NET-HA-SVC", "AlwaysOn Availability Group Migration Services", 1m, 30_000m);
        order1.SubmitForApproval(order1.CreatedAtUtc.AddHours(2));
        order1.Approve(AdminUserId, order1.CreatedAtUtc.AddDays(1));
        order1.StartExecution(order1.CreatedAtUtc.AddDays(2));
        order1.Complete(112_400m, order1.CreatedAtUtc.AddDays(12));
        order1.AttachExternalTask(WebhookProvider.MondayCom, "MON-ITEM-88412");

        var order2 = new OperationalOrder(
            $"ORD-{now.Year}-0002",
            "Warehouse RFID Scanner Fleet Modernization",
            "Deployment of 65 ruggedized handheld RFID terminals across northern distribution hubs.",
            DeptLogId,
            ManagerUserId,
            OrderCategory.Equipment,
            OrderPriority.High,
            now.AddDays(12),
            45_000m,
            "USD",
            new DateTime(now.Year, Math.Max(1, Math.Min(5, now.Month)), 12, 10, 0, 0, DateTimeKind.Utc));
        order2.AddLine("RFID-ZBR-65", "Zebra MC3330xR Handheld RFID Reader", 65m, 600m);
        order2.AddLine("RFID-CFG", "MDM Provisioning & Dock Installation", 1m, 6_000m);
        order2.SubmitForApproval(order2.CreatedAtUtc.AddHours(4));
        order2.Approve(AdminUserId, order2.CreatedAtUtc.AddDays(1));
        order2.StartExecution(order2.CreatedAtUtc.AddDays(3));
        order2.AttachExternalTask(WebhookProvider.Wrike, "WRK-TASK-55109");

        var order3 = new OperationalOrder(
            $"ORD-{now.Year}-0003",
            "Q4 ERP Compliance & SOC2 Penetration Audit",
            "External red-team assessment, API rate-limit hardening, and automated audit evidence collection.",
            DeptOpsId,
            AnalystUserId,
            OrderCategory.Compliance,
            OrderPriority.High,
            now.AddDays(20),
            78_500m,
            "USD",
            new DateTime(now.Year, Math.Max(1, Math.Min(8, now.Month)), 8, 9, 30, 0, DateTimeKind.Utc));
        order3.AddLine("SEC-PENTEST", "External API & Cloud Infrastructure Penetration Test", 1m, 48_500m);
        order3.AddLine("SOC2-TYPE2", "SOC2 Type II Readiness & Controls Verification", 1m, 30_000m);
        order3.SubmitForApproval(order3.CreatedAtUtc.AddHours(6));
        order3.Approve(AdminUserId, order3.CreatedAtUtc.AddDays(1));
        order3.AttachExternalTask(WebhookProvider.MondayCom, "MON-ITEM-90211");

        var order4 = new OperationalOrder(
            $"ORD-{now.Year}-0004",
            "Automated Treasury Reconciliation Connector",
            "SWIFT/ISO 20022 parser module for automated daily bank statement matching against ERP ledger.",
            DeptFinId,
            AnalystUserId,
            OrderCategory.Software,
            OrderPriority.Medium,
            now.AddDays(8),
            32_500m,
            "USD",
            now.AddDays(-5));
        order4.AddLine("FIN-ISO20022", "ISO 20022 Bank Feed Connector Module", 1m, 24_500m);
        order4.AddLine("FIN-QA-UAT", "Parallel Reconciliation UAT Suite", 1m, 8_000m);
        order4.SubmitForApproval(now.AddDays(-4));

        var order5 = new OperationalOrder(
            $"ORD-{now.Year}-0005",
            "Zero-Trust Bastion Gateway Rollout",
            "Replace legacy VPN jump hosts with ephemeral certificate-backed identity proxies.",
            DeptEngId,
            ManagerUserId,
            OrderCategory.Infrastructure,
            OrderPriority.Critical,
            now.AddDays(-2), // Intentionally overdue SLA for executive visibility
            28_400m,
            "USD",
            now.AddDays(-9));
        order5.SubmitForApproval(now.AddDays(-8));

        await dbContext.OperationalOrders.AddRangeAsync([order1, order2, order3, order4, order5], cancellationToken);

        var ledgerEntries = new[]
        {
            FinancialLedgerEntry.Create(DeptEngId, null, LedgerEntryType.BudgetAllocation, 1_200_000m, "FY-INIT-ENG", "Annual FY budget allocation for Platform Engineering", admin.FullName, "USD", new DateTime(now.Year, 1, 5, 8, 0, 0, DateTimeKind.Utc)),
            FinancialLedgerEntry.Create(DeptOpsId, null, LedgerEntryType.BudgetAllocation, 850_000m, "FY-INIT-OPS", "Annual FY budget allocation for Enterprise Operations", admin.FullName, "USD", new DateTime(now.Year, 1, 5, 8, 5, 0, DateTimeKind.Utc)),
            FinancialLedgerEntry.Create(DeptLogId, null, LedgerEntryType.BudgetAllocation, 690_000m, "FY-INIT-LOG", "Annual FY budget allocation for Supply Chain & Logistics", admin.FullName, "USD", new DateTime(now.Year, 1, 5, 8, 10, 0, DateTimeKind.Utc)),
            FinancialLedgerEntry.Create(DeptFinId, null, LedgerEntryType.BudgetAllocation, 520_000m, "FY-INIT-FIN", "Annual FY budget allocation for Corporate Finance & FP&A", admin.FullName, "USD", new DateTime(now.Year, 1, 5, 8, 15, 0, DateTimeKind.Utc)),
            FinancialLedgerEntry.Create(DeptEngId, order1.Id, LedgerEntryType.Expense, 112_400m, order1.OrderNumber, "Settled expense for SQL Server HA Cluster Upgrade", admin.FullName, "USD", order1.CompletedAtUtc ?? now),
            FinancialLedgerEntry.Create(DeptEngId, order1.Id, LedgerEntryType.Reversal, 5_600m, order1.OrderNumber, "Unused budget commitment released for SQL Server HA Cluster Upgrade", admin.FullName, "USD", order1.CompletedAtUtc ?? now),
            FinancialLedgerEntry.Create(DeptLogId, order2.Id, LedgerEntryType.Commitment, 45_000m, order2.OrderNumber, "Commitment reserved for RFID Scanner Fleet Modernization", admin.FullName, "USD", order2.ApprovedAtUtc ?? now),
            FinancialLedgerEntry.Create(DeptOpsId, order3.Id, LedgerEntryType.Commitment, 78_500m, order3.OrderNumber, "Commitment reserved for Q4 ERP Compliance Audit", admin.FullName, "USD", order3.ApprovedAtUtc ?? now)
        };

        await dbContext.FinancialLedgerEntries.AddRangeAsync(ledgerEntries, cancellationToken);

        var mondaySub = new WebhookSubscription(
            "Monday.com Operations Board Sync",
            WebhookProvider.MondayCom,
            $"{baseUrl}/api/v1/webhooks/simulator/monday",
            "opscore-monday-hmac-secret-2026",
            ["order.approved", "order.completed", "order.rejected"],
            "board-9482710",
            3,
            Guid.Parse("44444444-4444-4444-4444-444444444401"));

        var wrikeSub = new WebhookSubscription(
            "Wrike Finance & Delivery Folder",
            WebhookProvider.Wrike,
            $"{baseUrl}/api/v1/webhooks/simulator/wrike",
            "opscore-wrike-hmac-secret-2026",
            ["order.approved", "order.started", "order.completed"],
            "IEAAX4KQI4OP2",
            3,
            Guid.Parse("44444444-4444-4444-4444-444444444402"));

        await dbContext.WebhookSubscriptions.AddRangeAsync([mondaySub, wrikeSub], cancellationToken);

        var initialAuditEvents = new[]
        {
            AuditEvent.Create(
                AuditCategory.Finance,
                "Finance.BudgetAllocated",
                nameof(Department),
                DeptEngId.ToString(),
                admin.FullName,
                admin.Email,
                "Annual FY budget baseline of 1200000.00 USD initialized for ENG-03 (FY-INIT-ENG).",
                "{\"departmentCode\":\"ENG-03\",\"allocatedAmount\":1200000.00,\"referenceCode\":\"FY-INIT-ENG\"}",
                new DateTime(now.Year, 1, 5, 8, 0, 0, DateTimeKind.Utc),
                Guid.Parse("66666666-6666-6666-6666-666666666601")),
            AuditEvent.Create(
                AuditCategory.Orders,
                "Order.Approved",
                nameof(OperationalOrder),
                order3.Id.ToString(),
                admin.FullName,
                admin.Email,
                $"Approved order {order3.OrderNumber} and reserved 78500.00 USD from OPS-01.",
                $"{{\"orderNumber\":\"{order3.OrderNumber}\",\"departmentCode\":\"OPS-01\",\"estimatedAmount\":78500.00,\"externalTaskId\":\"MON-ITEM-90211\"}}",
                order3.ApprovedAtUtc ?? now.AddDays(-2),
                Guid.Parse("66666666-6666-6666-6666-666666666602")),
            AuditEvent.Create(
                AuditCategory.Integrations,
                "Integration.ConnectorRegistered",
                nameof(WebhookSubscription),
                mondaySub.Id.ToString(),
                admin.FullName,
                admin.Email,
                "Registered HMAC-SHA256 signed Monday.com Operations Board Sync connector.",
                "{\"provider\":\"MondayCom\",\"workspaceRef\":\"board-9482710\",\"events\":[\"order.approved\",\"order.completed\",\"order.rejected\"]}",
                now.AddDays(-1),
                Guid.Parse("66666666-6666-6666-6666-666666666603"))
        };

        await dbContext.AuditEvents.AddRangeAsync(initialAuditEvents, cancellationToken);

        var vendorCloud = new Vendor(
            "VND-CLOUD-01",
            "Stratos Cloud Infrastructure Corp.",
            "US-94-3829104",
            "Infrastructure",
            VendorRiskRating.Low,
            650_000m,
            "contracts@stratoscloud.example",
            VendorCloudId);
        vendorCloud.SeedCommittedSpend(312_400m);

        var vendorCompliance = new Vendor(
            "VND-SEC-02",
            "Aegis Sentinel Compliance Labs LLC",
            "US-82-6194021",
            "Compliance",
            VendorRiskRating.Medium,
            240_000m,
            "billing@aegissentinel.example",
            VendorComplianceId);
        vendorCompliance.SeedCommittedSpend(178_500m);

        var vendorLogistics = new Vendor(
            "VND-LOG-03",
            "Meridian Industrial Supply Partners",
            "US-71-4058893",
            "Equipment",
            VendorRiskRating.High,
            180_000m,
            "accounts@meridiansupply.example",
            VendorLogisticsId);
        vendorLogistics.SeedCommittedSpend(153_000m);

        await dbContext.Vendors.AddRangeAsync([vendorCloud, vendorCompliance, vendorLogistics], cancellationToken);

        await SeedApprovalPoliciesIfMissingAsync(cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded initial OpsCore enterprise dataset successfully.");
    }

    private async Task SeedApprovalPoliciesIfMissingAsync(CancellationToken cancellationToken)
    {
        if (await dbContext.ApprovalPolicies.AnyAsync(cancellationToken))
        {
            return;
        }

        var policies = new[]
        {
            new ApprovalPolicy("GLOBAL", 0m,        10_000m,  "OperationsManager", 24, false, true, Guid.Parse("88888888-8888-8888-8888-888888888801")),
            new ApprovalPolicy("GLOBAL", 10_000.01m, 50_000m, "FinancialAnalyst",  48, false, true, Guid.Parse("88888888-8888-8888-8888-888888888802")),
            new ApprovalPolicy("GLOBAL", 50_000.01m, 250_000m,"Admin",             72, true,  true, Guid.Parse("88888888-8888-8888-8888-888888888803")),
            new ApprovalPolicy("ENG-03", 0m,        25_000m,  "OperationsManager", 12, false, true, Guid.Parse("88888888-8888-8888-8888-888888888804")),
            new ApprovalPolicy("ENG-03", 25_000.01m, 150_000m,"Admin",             36, true,  true, Guid.Parse("88888888-8888-8888-8888-888888888805")),
            new ApprovalPolicy("FIN-02", 0m,        15_000m,  "FinancialAnalyst",  16, false, true, Guid.Parse("88888888-8888-8888-8888-888888888806"))
        };

        await dbContext.ApprovalPolicies.AddRangeAsync(policies, cancellationToken);
    }
}
