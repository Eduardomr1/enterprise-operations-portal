/* ============================================================================
   OpsCore Enterprise Operations Portal (enterprise-operations-portal)
   Script 03: Idempotent Enterprise Seed Data
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

USE [OpsCoreDb];
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
GO

DECLARE @DeptOps   UNIQUEIDENTIFIER = '11111111-1111-1111-1111-111111111101';
DECLARE @DeptFin   UNIQUEIDENTIFIER = '11111111-1111-1111-1111-111111111102';
DECLARE @DeptEng   UNIQUEIDENTIFIER = '11111111-1111-1111-1111-111111111103';
DECLARE @DeptLog   UNIQUEIDENTIFIER = '11111111-1111-1111-1111-111111111104';

DECLARE @UserAdmin UNIQUEIDENTIFIER = '22222222-2222-2222-2222-222222222201';
DECLARE @UserMgr   UNIQUEIDENTIFIER = '22222222-2222-2222-2222-222222222202';
DECLARE @UserAnl   UNIQUEIDENTIFIER = '22222222-2222-2222-2222-222222222203';

DECLARE @Order1    UNIQUEIDENTIFIER = '33333333-3333-3333-3333-333333333301';
DECLARE @Order2    UNIQUEIDENTIFIER = '33333333-3333-3333-3333-333333333302';
DECLARE @Order3    UNIQUEIDENTIFIER = '33333333-3333-3333-3333-333333333303';
DECLARE @Order4    UNIQUEIDENTIFIER = '33333333-3333-3333-3333-333333333304';

DECLARE @SubMonday UNIQUEIDENTIFIER = '44444444-4444-4444-4444-444444444401';
DECLARE @SubWrike  UNIQUEIDENTIFIER = '44444444-4444-4444-4444-444444444402';

DECLARE @Year INT = YEAR(SYSUTCDATETIME());

BEGIN TRANSACTION;

/* ----------------------------------------------------------------------------
   1. Departments
   ---------------------------------------------------------------------------- */
MERGE [erp].[Departments] AS target
USING (VALUES
    (@DeptOps, N'OPS-01', N'Enterprise Operations',    N'CC-1000', CAST(850000.00 AS DECIMAL(18,2)), CAST(78500.00 AS DECIMAL(18,2)),  CAST(142000.00 AS DECIMAL(18,2))),
    (@DeptFin, N'FIN-02', N'Corporate Finance & FP&A', N'CC-2000', CAST(520000.00 AS DECIMAL(18,2)), CAST(24000.00 AS DECIMAL(18,2)),  CAST(86500.00  AS DECIMAL(18,2))),
    (@DeptEng, N'ENG-03', N'Platform Engineering',     N'CC-3000', CAST(1200000.00 AS DECIMAL(18,2)),CAST(115000.00 AS DECIMAL(18,2)), CAST(310000.00 AS DECIMAL(18,2))),
    (@DeptLog, N'LOG-04', N'Supply Chain & Logistics', N'CC-4000', CAST(690000.00 AS DECIMAL(18,2)), CAST(45000.00 AS DECIMAL(18,2)),  CAST(198000.00 AS DECIMAL(18,2)))
) AS src ([Id], [Code], [Name], [CostCenterCode], [AnnualBudget], [ReservedAmount], [SpentAmount])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Code], [Name], [CostCenterCode], [AnnualBudget], [ReservedAmount], [SpentAmount], [IsActive])
    VALUES (src.[Id], src.[Code], src.[Name], src.[CostCenterCode], src.[AnnualBudget], src.[ReservedAmount], src.[SpentAmount], 1);

/* ----------------------------------------------------------------------------
   2. Enterprise Users (Seeded passwords initialized by API bootstrapper or PBKDF2 hash)
      Default Demo Password for seeded accounts: OpsAdmin2026!
      Hash format: PBKDF2-SHA256$100000$<base64-salt>$<base64-subkey>
   ---------------------------------------------------------------------------- */
MERGE [auth].[Users] AS target
USING (VALUES
    (@UserAdmin, N'admin@opscore.local',      N'Eduardo Maytorena',  N'SEED_REHASH_ON_BOOT:OpsAdmin2026!', N'Admin',             @DeptOps),
    (@UserMgr,   N'ops.manager@opscore.local',N'Valeria Mendoza',    N'SEED_REHASH_ON_BOOT:OpsAdmin2026!', N'OperationsManager', @DeptEng),
    (@UserAnl,   N'fpna.analyst@opscore.local',N'Carlos Navarro',    N'SEED_REHASH_ON_BOOT:OpsAdmin2026!', N'FinancialAnalyst',  @DeptFin)
) AS src ([Id], [Email], [FullName], [PasswordHash], [Role], [DepartmentId])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Email], [FullName], [PasswordHash], [Role], [DepartmentId], [IsActive])
    VALUES (src.[Id], src.[Email], src.[FullName], src.[PasswordHash], src.[Role], src.[DepartmentId], 1);

/* ----------------------------------------------------------------------------
   3. Operational Orders
   ---------------------------------------------------------------------------- */
MERGE [erp].[OperationalOrders] AS target
USING (VALUES
    (@Order1, N'ORD-2026-0001', N'SQL Server High-Availability Cluster Upgrade',
     N'Procurement and migration of secondary SQL Server Enterprise nodes for zero-downtime regional failover.',
     @DeptEng, @UserMgr, @UserAdmin, N'Infrastructure', N'Critical', N'Completed',
     CAST(118000.00 AS DECIMAL(18,2)), CAST(112400.00 AS DECIMAL(18,2)), DATEADD(DAY, -15, SYSUTCDATETIME()),
     N'MondayCom', N'MON-ITEM-88412', @Year, 2),
    (@Order2, N'ORD-2026-0002', N'Warehouse RFID Scanner Fleet Modernization',
     N'Deployment of 65 ruggedized handheld RFID terminals across northern distribution hubs.',
     @DeptLog, @UserMgr, @UserAdmin, N'Equipment', N'High', N'InProgress',
     CAST(45000.00 AS DECIMAL(18,2)), NULL, DATEADD(DAY, 12, SYSUTCDATETIME()),
     N'Wrike', N'WRK-TASK-55109', @Year, 5),
    (@Order3, N'ORD-2026-0003', N'Q4 ERP Compliance & SOC2 Penetration Audit',
     N'External red-team assessment, API rate-limit hardening, and automated audit evidence collection.',
     @DeptOps, @UserAnl, @UserAdmin, N'Compliance', N'High', N'Approved',
     CAST(78500.00 AS DECIMAL(18,2)), NULL, DATEADD(DAY, 20, SYSUTCDATETIME()),
     N'MondayCom', N'MON-ITEM-90211', @Year, 8),
    (@Order4, N'ORD-2026-0004', N'Automated Treasury Reconciliation Connector',
     N'SWIFT/ISO 20022 parser module for automated daily bank statement matching against ERP ledger.',
     @DeptFin, @UserAnl, NULL, N'Software', N'Medium', N'PendingApproval',
     CAST(32500.00 AS DECIMAL(18,2)), NULL, DATEADD(DAY, 9, SYSUTCDATETIME()),
     NULL, NULL, @Year, 10)
) AS src ([Id], [OrderNumber], [Title], [Description], [DepartmentId], [RequestedByUserId], [ApprovedByUserId],
          [Category], [Priority], [Status], [EstimatedAmount], [ActualAmount], [DueDateUtc],
          [ExternalProvider], [ExternalTaskId], [FiscalYear], [FiscalMonth])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [OrderNumber], [Title], [Description], [DepartmentId], [RequestedByUserId], [ApprovedByUserId],
            [Category], [Priority], [Status], [EstimatedAmount], [ActualAmount], [Currency], [DueDateUtc],
            [ExternalProvider], [ExternalTaskId], [FiscalYear], [FiscalMonth])
    VALUES (src.[Id], src.[OrderNumber], src.[Title], src.[Description], src.[DepartmentId], src.[RequestedByUserId], src.[ApprovedByUserId],
            src.[Category], src.[Priority], src.[Status], src.[EstimatedAmount], src.[ActualAmount], N'USD', src.[DueDateUtc],
            src.[ExternalProvider], src.[ExternalTaskId], src.[FiscalYear], src.[FiscalMonth]);

/* ----------------------------------------------------------------------------
   4. Financial Ledger Entries
   ---------------------------------------------------------------------------- */
MERGE [erp].[FinancialLedgerEntries] AS target
USING (VALUES
    (CONVERT(UNIQUEIDENTIFIER, '55555555-5555-5555-5555-555555555501'), N'LED-SEED-0001', @DeptEng, NULL,    N'BudgetAllocation', CAST(1200000.00 AS DECIMAL(18,2)), N'FY-INIT-ENG', N'Annual FY budget allocation for Platform Engineering', @Year, 1, N'Eduardo Maytorena'),
    (CONVERT(UNIQUEIDENTIFIER, '55555555-5555-5555-5555-555555555502'), N'LED-SEED-0002', @DeptOps, NULL,    N'BudgetAllocation', CAST(850000.00  AS DECIMAL(18,2)), N'FY-INIT-OPS', N'Annual FY budget allocation for Enterprise Operations', @Year, 1, N'Eduardo Maytorena'),
    (CONVERT(UNIQUEIDENTIFIER, '55555555-5555-5555-5555-555555555503'), N'LED-SEED-0003', @DeptEng, @Order1, N'Expense',          CAST(112400.00  AS DECIMAL(18,2)), N'ORD-2026-0001', N'Settled expense for SQL Server HA Cluster Upgrade', @Year, 2, N'Eduardo Maytorena'),
    (CONVERT(UNIQUEIDENTIFIER, '55555555-5555-5555-5555-555555555504'), N'LED-SEED-0004', @DeptLog, @Order2, N'Commitment',       CAST(45000.00   AS DECIMAL(18,2)), N'ORD-2026-0002', N'Commitment reserved for RFID Scanner Fleet Modernization', @Year, 5, N'Eduardo Maytorena'),
    (CONVERT(UNIQUEIDENTIFIER, '55555555-5555-5555-5555-555555555505'), N'LED-SEED-0005', @DeptOps, @Order3, N'Commitment',       CAST(78500.00   AS DECIMAL(18,2)), N'ORD-2026-0003', N'Commitment reserved for Q4 ERP Compliance Audit', @Year, 8, N'Eduardo Maytorena')
) AS src ([Id], [EntryNumber], [DepartmentId], [OperationalOrderId], [EntryType], [Amount], [ReferenceCode], [Description], [FiscalYear], [FiscalMonth], [PostedBy])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [EntryNumber], [DepartmentId], [OperationalOrderId], [EntryType], [Amount], [Currency], [ReferenceCode], [Description], [FiscalYear], [FiscalMonth], [PostedBy])
    VALUES (src.[Id], src.[EntryNumber], src.[DepartmentId], src.[OperationalOrderId], src.[EntryType], src.[Amount], N'USD', src.[ReferenceCode], src.[Description], src.[FiscalYear], src.[FiscalMonth], src.[PostedBy]);

/* ----------------------------------------------------------------------------
   5. Webhook Subscriptions (Monday.com & Wrike Simulators)
   ---------------------------------------------------------------------------- */
MERGE [integration].[WebhookSubscriptions] AS target
USING (VALUES
    (@SubMonday, N'Monday.com Operations Board Sync', N'MondayCom', N'http://localhost:5100/api/v1/webhooks/simulator/monday', N'opscore-monday-hmac-secret-2026', N'order.approved,order.completed,order.rejected', N'board-9482710', 1, 3),
    (@SubWrike,  N'Wrike Finance & Delivery Folder',  N'Wrike',     N'http://localhost:5100/api/v1/webhooks/simulator/wrike',  N'opscore-wrike-hmac-secret-2026',  N'order.approved,order.started,order.completed',  N'IEAAX4KQI4OP2', 1, 3)
) AS src ([Id], [Name], [Provider], [TargetUrl], [SigningSecret], [EventTypes], [ExternalWorkspaceRef], [IsActive], [MaxRetries])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Name], [Provider], [TargetUrl], [SigningSecret], [EventTypes], [ExternalWorkspaceRef], [IsActive], [MaxRetries])
    VALUES (src.[Id], src.[Name], src.[Provider], src.[TargetUrl], src.[SigningSecret], src.[EventTypes], src.[ExternalWorkspaceRef], src.[IsActive], src.[MaxRetries]);

/* ----------------------------------------------------------------------------
   6. Initial Immutable Compliance Audit Events
   ---------------------------------------------------------------------------- */
MERGE [erp].[AuditEvents] AS target
USING (VALUES
    (CONVERT(UNIQUEIDENTIFIER, '66666666-6666-6666-6666-666666666601'), N'Finance',      N'Finance.BudgetAllocated',         N'Department',          CONVERT(NVARCHAR(100), @DeptEng),   N'Eduardo Maytorena', N'admin@opscore.local', N'Annual FY budget baseline of 1200000.00 USD initialized for ENG-03 (FY-INIT-ENG).', N'{"departmentCode":"ENG-03","allocatedAmount":1200000.00,"referenceCode":"FY-INIT-ENG"}', DATEADD(DAY, -30, SYSUTCDATETIME())),
    (CONVERT(UNIQUEIDENTIFIER, '66666666-6666-6666-6666-666666666602'), N'Orders',       N'Order.Approved',                  N'OperationalOrder',    CONVERT(NVARCHAR(100), @Order3),    N'Eduardo Maytorena', N'admin@opscore.local', N'Approved order ORD-2026-0003 and reserved 78500.00 USD from OPS-01.',               N'{"orderNumber":"ORD-2026-0003","departmentCode":"OPS-01","estimatedAmount":78500.00,"externalTaskId":"MON-ITEM-90211"}', DATEADD(DAY, -2, SYSUTCDATETIME())),
    (CONVERT(UNIQUEIDENTIFIER, '66666666-6666-6666-6666-666666666603'), N'Integrations', N'Integration.ConnectorRegistered', N'WebhookSubscription', CONVERT(NVARCHAR(100), @SubMonday), N'Eduardo Maytorena', N'admin@opscore.local', N'Registered HMAC-SHA256 signed Monday.com Operations Board Sync connector.',         N'{"provider":"MondayCom","workspaceRef":"board-9482710","events":["order.approved","order.completed","order.rejected"]}', DATEADD(DAY, -1, SYSUTCDATETIME()))
) AS src ([Id], [Category], [Action], [EntityType], [EntityId], [ActorName], [ActorEmail], [Summary], [MetadataJson], [OccurredAtUtc])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Category], [Action], [EntityType], [EntityId], [ActorName], [ActorEmail], [Summary], [MetadataJson], [OccurredAtUtc])
    VALUES (src.[Id], src.[Category], src.[Action], src.[EntityType], src.[EntityId], src.[ActorName], src.[ActorEmail], src.[Summary], src.[MetadataJson], src.[OccurredAtUtc]);

/* ----------------------------------------------------------------------------
   7. Enterprise Vendors (Contract Spend Cap Governance)
   ---------------------------------------------------------------------------- */
MERGE [erp].[Vendors] AS target
USING (VALUES
    (CONVERT(UNIQUEIDENTIFIER, '77777777-7777-7777-7777-777777777701'), N'VND-CLOUD-01', N'Stratos Cloud Infrastructure Corp.',  N'US-94-3829104', N'Infrastructure', N'Low',    CAST(650000.00 AS DECIMAL(18,2)), CAST(312400.00 AS DECIMAL(18,2)), N'contracts@stratoscloud.example',  1),
    (CONVERT(UNIQUEIDENTIFIER, '77777777-7777-7777-7777-777777777702'), N'VND-SEC-02',   N'Aegis Sentinel Compliance Labs LLC', N'US-82-6194021', N'Compliance',     N'Medium', CAST(240000.00 AS DECIMAL(18,2)), CAST(178500.00 AS DECIMAL(18,2)), N'billing@aegissentinel.example',   1),
    (CONVERT(UNIQUEIDENTIFIER, '77777777-7777-7777-7777-777777777703'), N'VND-LOG-03',   N'Meridian Industrial Supply Partners', N'US-71-4058893', N'Equipment',     N'High',   CAST(180000.00 AS DECIMAL(18,2)), CAST(153000.00 AS DECIMAL(18,2)), N'accounts@meridiansupply.example', 1)
) AS src ([Id], [Code], [LegalName], [TaxId], [Category], [RiskRating], [AnnualContractCap], [CommittedSpend], [ContactEmail], [IsActive])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [Code], [LegalName], [TaxId], [Category], [RiskRating], [AnnualContractCap], [CommittedSpend], [ContactEmail], [IsActive])
    VALUES (src.[Id], src.[Code], src.[LegalName], src.[TaxId], src.[Category], src.[RiskRating], src.[AnnualContractCap], src.[CommittedSpend], src.[ContactEmail], src.[IsActive]);

/* ----------------------------------------------------------------------------
   8. Multi-Level Approval Policies & Threshold Governance
   ---------------------------------------------------------------------------- */
MERGE [erp].[ApprovalPolicies] AS target
USING (VALUES
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888801'), N'GLOBAL', CAST(0.00 AS DECIMAL(18,2)),      CAST(10000.00 AS DECIMAL(18,2)),  N'OperationsManager', 24, 0, 1),
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888802'), N'GLOBAL', CAST(10000.01 AS DECIMAL(18,2)),  CAST(50000.00 AS DECIMAL(18,2)),  N'FinancialAnalyst',  48, 0, 1),
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888803'), N'GLOBAL', CAST(50000.01 AS DECIMAL(18,2)),  CAST(250000.00 AS DECIMAL(18,2)), N'Admin',             72, 1, 1),
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888804'), N'ENG-03', CAST(0.00 AS DECIMAL(18,2)),      CAST(25000.00 AS DECIMAL(18,2)),  N'OperationsManager', 12, 0, 1),
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888805'), N'ENG-03', CAST(25000.01 AS DECIMAL(18,2)),  CAST(150000.00 AS DECIMAL(18,2)), N'Admin',             36, 1, 1),
    (CONVERT(UNIQUEIDENTIFIER, '88888888-8888-8888-8888-888888888806'), N'FIN-02', CAST(0.00 AS DECIMAL(18,2)),      CAST(15000.00 AS DECIMAL(18,2)),  N'FinancialAnalyst',  16, 0, 1)
) AS src ([Id], [DepartmentCode], [MinAmount], [MaxAmount], [RequiredApproverRole], [SlaHours], [RequiresExecutiveSignOff], [IsActive])
ON target.[Id] = src.[Id]
WHEN NOT MATCHED THEN
    INSERT ([Id], [DepartmentCode], [MinAmount], [MaxAmount], [RequiredApproverRole], [SlaHours], [RequiresExecutiveSignOff], [IsActive])
    VALUES (src.[Id], src.[DepartmentCode], src.[MinAmount], src.[MaxAmount], src.[RequiredApproverRole], src.[SlaHours], src.[RequiresExecutiveSignOff], src.[IsActive]);

COMMIT TRANSACTION;

PRINT N'[OpsCore] 03_seed_data.sql applied successfully.';
GO
