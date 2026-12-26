/* ============================================================================
   OpsCore Enterprise Operations Portal (enterprise-operations-portal)
   Script 01: Idempotent Database Schema, Constraints, Indexes & Indexed Views
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF DB_ID(N'OpsCoreDb') IS NULL
BEGIN
    CREATE DATABASE [OpsCoreDb];
END
GO

USE [OpsCoreDb];
GO

-- Ensure SET options required for Indexed Views
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
GO

/* ----------------------------------------------------------------------------
   1. Schemas
   ---------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'erp')
    EXEC(N'CREATE SCHEMA [erp]');
GO
IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'auth')
    EXEC(N'CREATE SCHEMA [auth]');
GO
IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'integration')
    EXEC(N'CREATE SCHEMA [integration]');
GO

/* ----------------------------------------------------------------------------
   2. Tables with Strict Referential Integrity & Optimistic Concurrency
   ---------------------------------------------------------------------------- */

-- erp.Departments
IF OBJECT_ID(N'erp.Departments', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[Departments] (
        [Id]              UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_Departments] PRIMARY KEY,
        [Code]            NVARCHAR(20)     NOT NULL,
        [Name]            NVARCHAR(120)    NOT NULL,
        [CostCenterCode]  NVARCHAR(30)     NOT NULL,
        [AnnualBudget]    DECIMAL(18, 2)   NOT NULL CONSTRAINT [DF_Departments_AnnualBudget] DEFAULT (0),
        [ReservedAmount]  DECIMAL(18, 2)   NOT NULL CONSTRAINT [DF_Departments_ReservedAmount] DEFAULT (0),
        [SpentAmount]     DECIMAL(18, 2)   NOT NULL CONSTRAINT [DF_Departments_SpentAmount] DEFAULT (0),
        [IsActive]        BIT              NOT NULL CONSTRAINT [DF_Departments_IsActive] DEFAULT (1),
        [CreatedAtUtc]    DATETIME2(3)     NOT NULL CONSTRAINT [DF_Departments_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]    DATETIME2(3)     NULL,
        [RowVersion]      ROWVERSION       NOT NULL,
        CONSTRAINT [UQ_Departments_Code] UNIQUE ([Code]),
        CONSTRAINT [UQ_Departments_CostCenter] UNIQUE ([CostCenterCode]),
        CONSTRAINT [CK_Departments_BudgetNonNegative] CHECK ([AnnualBudget] >= 0 AND [ReservedAmount] >= 0 AND [SpentAmount] >= 0),
        CONSTRAINT [CK_Departments_WithinBudget] CHECK ([ReservedAmount] + [SpentAmount] <= [AnnualBudget])
    );
END
GO

-- auth.Users
IF OBJECT_ID(N'auth.Users', N'U') IS NULL
BEGIN
    CREATE TABLE [auth].[Users] (
        [Id]              UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_Users] PRIMARY KEY,
        [Email]           NVARCHAR(256)    NOT NULL,
        [FullName]        NVARCHAR(150)    NOT NULL,
        [PasswordHash]    NVARCHAR(512)    NOT NULL,
        [Role]            NVARCHAR(40)     NOT NULL,
        [DepartmentId]    UNIQUEIDENTIFIER NULL,
        [IsActive]        BIT              NOT NULL CONSTRAINT [DF_Users_IsActive] DEFAULT (1),
        [LastLoginAtUtc]  DATETIME2(3)     NULL,
        [CreatedAtUtc]    DATETIME2(3)     NOT NULL CONSTRAINT [DF_Users_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]    DATETIME2(3)     NULL,
        CONSTRAINT [UQ_Users_Email] UNIQUE ([Email]),
        CONSTRAINT [CK_Users_Role] CHECK ([Role] IN (N'Admin', N'OperationsManager', N'FinancialAnalyst', N'Operator')),
        CONSTRAINT [FK_Users_Departments] FOREIGN KEY ([DepartmentId]) REFERENCES [erp].[Departments]([Id])
    );
END
GO

-- auth.RefreshTokens (Token Rotation + Reuse Detection)
IF OBJECT_ID(N'auth.RefreshTokens', N'U') IS NULL
BEGIN
    CREATE TABLE [auth].[RefreshTokens] (
        [Id]                   UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_RefreshTokens] PRIMARY KEY,
        [UserId]               UNIQUEIDENTIFIER NOT NULL,
        [TokenHash]            NVARCHAR(128)    NOT NULL,
        [JwtId]                NVARCHAR(64)     NOT NULL,
        [TokenFamilyId]        UNIQUEIDENTIFIER NOT NULL,
        [ExpiresAtUtc]         DATETIME2(3)     NOT NULL,
        [CreatedAtUtc]         DATETIME2(3)     NOT NULL CONSTRAINT [DF_RefreshTokens_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [CreatedByIp]          NVARCHAR(64)     NULL,
        [RevokedAtUtc]         DATETIME2(3)     NULL,
        [RevokedByIp]          NVARCHAR(64)     NULL,
        [ReplacedByTokenHash]  NVARCHAR(128)    NULL,
        [ReasonRevoked]        NVARCHAR(200)    NULL,
        CONSTRAINT [UQ_RefreshTokens_TokenHash] UNIQUE ([TokenHash]),
        CONSTRAINT [FK_RefreshTokens_Users] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users]([Id]) ON DELETE CASCADE
    );
END
GO

-- erp.OperationalOrders
IF OBJECT_ID(N'erp.OperationalOrders', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[OperationalOrders] (
        [Id]                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_OperationalOrders] PRIMARY KEY,
        [OrderNumber]         NVARCHAR(32)     NOT NULL,
        [Title]               NVARCHAR(200)    NOT NULL,
        [Description]         NVARCHAR(2000)   NOT NULL,
        [DepartmentId]        UNIQUEIDENTIFIER NOT NULL,
        [RequestedByUserId]   UNIQUEIDENTIFIER NOT NULL,
        [ApprovedByUserId]    UNIQUEIDENTIFIER NULL,
        [Category]            NVARCHAR(50)     NOT NULL,
        [Priority]            NVARCHAR(20)     NOT NULL,
        [Status]              NVARCHAR(30)     NOT NULL,
        [EstimatedAmount]     DECIMAL(18, 2)   NOT NULL,
        [ActualAmount]        DECIMAL(18, 2)   NULL,
        [Currency]            NCHAR(3)         NOT NULL CONSTRAINT [DF_OperationalOrders_Currency] DEFAULT (N'USD'),
        [DueDateUtc]          DATETIME2(3)     NOT NULL,
        [SubmittedAtUtc]      DATETIME2(3)     NULL,
        [ApprovedAtUtc]       DATETIME2(3)     NULL,
        [CompletedAtUtc]      DATETIME2(3)     NULL,
        [RejectionReason]     NVARCHAR(500)    NULL,
        [ExternalProvider]    NVARCHAR(40)     NULL,
        [ExternalTaskId]      NVARCHAR(100)    NULL,
        [FiscalYear]          INT              NOT NULL,
        [FiscalMonth]         INT              NOT NULL,
        [CreatedAtUtc]        DATETIME2(3)     NOT NULL CONSTRAINT [DF_OperationalOrders_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]        DATETIME2(3)     NULL,
        [RowVersion]          ROWVERSION       NOT NULL,
        CONSTRAINT [UQ_OperationalOrders_OrderNumber] UNIQUE ([OrderNumber]),
        CONSTRAINT [CK_OperationalOrders_Priority] CHECK ([Priority] IN (N'Low', N'Medium', N'High', N'Critical')),
        CONSTRAINT [CK_OperationalOrders_Status] CHECK ([Status] IN (N'Draft', N'PendingApproval', N'Approved', N'InProgress', N'Completed', N'Rejected', N'Cancelled')),
        CONSTRAINT [CK_OperationalOrders_Amounts] CHECK ([EstimatedAmount] > 0 AND ([ActualAmount] IS NULL OR [ActualAmount] >= 0)),
        CONSTRAINT [CK_OperationalOrders_FiscalMonth] CHECK ([FiscalMonth] BETWEEN 1 AND 12),
        CONSTRAINT [FK_OperationalOrders_Department] FOREIGN KEY ([DepartmentId]) REFERENCES [erp].[Departments]([Id]),
        CONSTRAINT [FK_OperationalOrders_RequestedBy] FOREIGN KEY ([RequestedByUserId]) REFERENCES [auth].[Users]([Id]),
        CONSTRAINT [FK_OperationalOrders_ApprovedBy] FOREIGN KEY ([ApprovedByUserId]) REFERENCES [auth].[Users]([Id])
    );
END
GO

-- erp.OperationalOrderLines
IF OBJECT_ID(N'erp.OperationalOrderLines', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[OperationalOrderLines] (
        [Id]                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_OperationalOrderLines] PRIMARY KEY,
        [OperationalOrderId]  UNIQUEIDENTIFIER NOT NULL,
        [SkuCode]             NVARCHAR(50)     NOT NULL,
        [Description]         NVARCHAR(300)    NOT NULL,
        [Quantity]            DECIMAL(18, 2)   NOT NULL,
        [UnitPrice]           DECIMAL(18, 2)   NOT NULL,
        [LineTotal]           AS (CONVERT(DECIMAL(18, 2), [Quantity] * [UnitPrice])) PERSISTED,
        CONSTRAINT [CK_OrderLines_Positive] CHECK ([Quantity] > 0 AND [UnitPrice] >= 0),
        CONSTRAINT [FK_OrderLines_OperationalOrder] FOREIGN KEY ([OperationalOrderId]) REFERENCES [erp].[OperationalOrders]([Id]) ON DELETE CASCADE
    );
END
GO

-- erp.FinancialLedgerEntries (Immutable Audit Trail)
IF OBJECT_ID(N'erp.FinancialLedgerEntries', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[FinancialLedgerEntries] (
        [Id]                  UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_FinancialLedgerEntries] PRIMARY KEY,
        [EntryNumber]         NVARCHAR(36)     NOT NULL,
        [DepartmentId]        UNIQUEIDENTIFIER NOT NULL,
        [OperationalOrderId]  UNIQUEIDENTIFIER NULL,
        [EntryType]           NVARCHAR(30)     NOT NULL,
        [Amount]              DECIMAL(18, 2)   NOT NULL,
        [Currency]            NCHAR(3)         NOT NULL CONSTRAINT [DF_Ledger_Currency] DEFAULT (N'USD'),
        [ReferenceCode]       NVARCHAR(64)     NOT NULL,
        [Description]         NVARCHAR(500)    NOT NULL,
        [FiscalYear]          INT              NOT NULL,
        [FiscalMonth]         INT              NOT NULL,
        [PostedBy]            NVARCHAR(150)    NOT NULL,
        [PostedAtUtc]         DATETIME2(3)     NOT NULL CONSTRAINT [DF_Ledger_PostedAtUtc] DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [UQ_Ledger_EntryNumber] UNIQUE ([EntryNumber]),
        CONSTRAINT [CK_Ledger_EntryType] CHECK ([EntryType] IN (N'BudgetAllocation', N'Commitment', N'Expense', N'Reversal', N'Adjustment')),
        CONSTRAINT [CK_Ledger_FiscalMonth] CHECK ([FiscalMonth] BETWEEN 1 AND 12),
        CONSTRAINT [FK_Ledger_Department] FOREIGN KEY ([DepartmentId]) REFERENCES [erp].[Departments]([Id]),
        CONSTRAINT [FK_Ledger_OperationalOrder] FOREIGN KEY ([OperationalOrderId]) REFERENCES [erp].[OperationalOrders]([Id])
    );
END
GO

-- integration.WebhookSubscriptions
IF OBJECT_ID(N'integration.WebhookSubscriptions', N'U') IS NULL
BEGIN
    CREATE TABLE [integration].[WebhookSubscriptions] (
        [Id]                     UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_WebhookSubscriptions] PRIMARY KEY,
        [Name]                   NVARCHAR(120)    NOT NULL,
        [Provider]               NVARCHAR(40)     NOT NULL,
        [TargetUrl]              NVARCHAR(500)    NOT NULL,
        [SigningSecret]          NVARCHAR(256)    NOT NULL,
        [EventTypes]             NVARCHAR(500)    NOT NULL,
        [ExternalWorkspaceRef]   NVARCHAR(120)    NOT NULL,
        [IsActive]               BIT              NOT NULL CONSTRAINT [DF_WebhookSub_IsActive] DEFAULT (1),
        [MaxRetries]             INT              NOT NULL CONSTRAINT [DF_WebhookSub_MaxRetries] DEFAULT (3),
        [CreatedAtUtc]           DATETIME2(3)     NOT NULL CONSTRAINT [DF_WebhookSub_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]           DATETIME2(3)     NULL,
        CONSTRAINT [CK_WebhookSub_Provider] CHECK ([Provider] IN (N'MondayCom', N'Wrike', N'GenericWebhook')),
        CONSTRAINT [CK_WebhookSub_MaxRetries] CHECK ([MaxRetries] BETWEEN 0 AND 10)
    );
END
GO

-- integration.WebhookDeliveryLogs
IF OBJECT_ID(N'integration.WebhookDeliveryLogs', N'U') IS NULL
BEGIN
    CREATE TABLE [integration].[WebhookDeliveryLogs] (
        [Id]               UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_WebhookDeliveryLogs] PRIMARY KEY,
        [SubscriptionId]   UNIQUEIDENTIFIER NOT NULL,
        [EventType]        NVARCHAR(80)     NOT NULL,
        [EntityId]         UNIQUEIDENTIFIER NOT NULL,
        [PayloadJson]      NVARCHAR(MAX)    NOT NULL,
        [SignatureHeader]  NVARCHAR(128)    NOT NULL,
        [HttpStatusCode]   INT              NULL,
        [ResponseBody]     NVARCHAR(2000)   NULL,
        [AttemptCount]     INT              NOT NULL CONSTRAINT [DF_WebhookLog_Attempt] DEFAULT (1),
        [Status]           NVARCHAR(30)     NOT NULL,
        [DurationMs]       INT              NOT NULL CONSTRAINT [DF_WebhookLog_Duration] DEFAULT (0),
        [DispatchedAtUtc]  DATETIME2(3)     NOT NULL CONSTRAINT [DF_WebhookLog_Dispatched] DEFAULT (SYSUTCDATETIME()),
        [NextRetryAtUtc]   DATETIME2(3)     NULL,
        [ReplayCount]      INT              NOT NULL CONSTRAINT [DF_WebhookLog_ReplayCount] DEFAULT (0),
        [LastReplayedAtUtc] DATETIME2(3)    NULL,
        CONSTRAINT [CK_WebhookLog_Status] CHECK ([Status] IN (N'Pending', N'Delivered', N'Failed', N'DeadLetter')),
        CONSTRAINT [FK_WebhookLog_Subscription] FOREIGN KEY ([SubscriptionId]) REFERENCES [integration].[WebhookSubscriptions]([Id]) ON DELETE CASCADE
    );
END
GO

-- erp.AuditEvents (Immutable Compliance & Activity Trail)
IF OBJECT_ID(N'erp.AuditEvents', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[AuditEvents] (
        [Id]             UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_AuditEvents] PRIMARY KEY,
        [Category]       NVARCHAR(30)     NOT NULL,
        [Action]         NVARCHAR(100)    NOT NULL,
        [EntityType]     NVARCHAR(80)     NOT NULL,
        [EntityId]       NVARCHAR(100)    NOT NULL,
        [ActorName]      NVARCHAR(150)    NOT NULL,
        [ActorEmail]     NVARCHAR(256)    NOT NULL,
        [Summary]        NVARCHAR(500)    NOT NULL,
        [MetadataJson]   NVARCHAR(MAX)    NOT NULL CONSTRAINT [DF_AuditEvents_MetadataJson] DEFAULT (N'{}'),
        [OccurredAtUtc]  DATETIME2(3)     NOT NULL CONSTRAINT [DF_AuditEvents_OccurredAtUtc] DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT [CK_AuditEvents_Category] CHECK ([Category] IN (N'Orders', N'Finance', N'Auth', N'Integrations'))
    );
END
GO

-- erp.Vendors (Vendor Registry & Contract Spend Cap Governance)
IF OBJECT_ID(N'erp.Vendors', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[Vendors] (
        [Id]                UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_Vendors] PRIMARY KEY,
        [Code]              NVARCHAR(24)     NOT NULL,
        [LegalName]         NVARCHAR(160)    NOT NULL,
        [TaxId]             NVARCHAR(40)     NOT NULL,
        [Category]          NVARCHAR(60)     NOT NULL,
        [RiskRating]        NVARCHAR(20)     NOT NULL,
        [AnnualContractCap] DECIMAL(18, 2)   NOT NULL,
        [CommittedSpend]    DECIMAL(18, 2)   NOT NULL CONSTRAINT [DF_Vendors_CommittedSpend] DEFAULT (0),
        [ContactEmail]      NVARCHAR(256)    NOT NULL,
        [IsActive]          BIT              NOT NULL CONSTRAINT [DF_Vendors_IsActive] DEFAULT (1),
        [CreatedAtUtc]      DATETIME2(3)     NOT NULL CONSTRAINT [DF_Vendors_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]      DATETIME2(3)     NULL,
        [RowVersion]        ROWVERSION       NOT NULL,
        CONSTRAINT [UQ_Vendors_Code] UNIQUE ([Code]),
        CONSTRAINT [UQ_Vendors_TaxId] UNIQUE ([TaxId]),
        CONSTRAINT [CK_Vendors_RiskRating] CHECK ([RiskRating] IN (N'Low', N'Medium', N'High')),
        CONSTRAINT [CK_Vendors_CapAndSpend] CHECK ([AnnualContractCap] > 0 AND [CommittedSpend] >= 0 AND [CommittedSpend] <= [AnnualContractCap])
    );
END
GO

-- erp.ApprovalPolicies (Multi-Level Approval Threshold & SLA Governance)
IF OBJECT_ID(N'erp.ApprovalPolicies', N'U') IS NULL
BEGIN
    CREATE TABLE [erp].[ApprovalPolicies] (
        [Id]                        UNIQUEIDENTIFIER NOT NULL CONSTRAINT [PK_ApprovalPolicies] PRIMARY KEY,
        [DepartmentCode]            NVARCHAR(20)     NOT NULL,
        [MinAmount]                 DECIMAL(18, 2)   NOT NULL,
        [MaxAmount]                 DECIMAL(18, 2)   NOT NULL,
        [RequiredApproverRole]      NVARCHAR(60)     NOT NULL,
        [SlaHours]                  INT              NOT NULL,
        [RequiresExecutiveSignOff]  BIT              NOT NULL CONSTRAINT [DF_ApprovalPolicies_ExecSignOff] DEFAULT (0),
        [IsActive]                  BIT              NOT NULL CONSTRAINT [DF_ApprovalPolicies_IsActive] DEFAULT (1),
        [DelegateApproverEmail]     NVARCHAR(256)    NULL,
        [DelegationStartsAtUtc]     DATETIME2(3)     NULL,
        [DelegationEndsAtUtc]       DATETIME2(3)     NULL,
        [DelegationReason]          NVARCHAR(300)    NULL,
        [CreatedAtUtc]              DATETIME2(3)     NOT NULL CONSTRAINT [DF_ApprovalPolicies_CreatedAtUtc] DEFAULT (SYSUTCDATETIME()),
        [UpdatedAtUtc]              DATETIME2(3)     NULL,
        CONSTRAINT [CK_ApprovalPolicies_MinNonNegative] CHECK ([MinAmount] >= 0),
        CONSTRAINT [CK_ApprovalPolicies_RangeValid] CHECK ([MaxAmount] > [MinAmount]),
        CONSTRAINT [CK_ApprovalPolicies_SlaPositive] CHECK ([SlaHours] > 0),
        CONSTRAINT [CK_ApprovalPolicies_DelegationWindow] CHECK ([DelegationEndsAtUtc] IS NULL OR [DelegationStartsAtUtc] IS NULL OR [DelegationEndsAtUtc] > [DelegationStartsAtUtc])
    );
END
GO

/* ----------------------------------------------------------------------------
   3. High-Performance Covering & Filtered Non-Clustered Indexes
   ---------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OperationalOrders_Dept_Status_Created' AND object_id = OBJECT_ID(N'erp.OperationalOrders'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_OperationalOrders_Dept_Status_Created]
        ON [erp].[OperationalOrders] ([DepartmentId], [Status], [CreatedAtUtc] DESC)
        INCLUDE ([OrderNumber], [Title], [Priority], [EstimatedAmount], [ActualAmount], [DueDateUtc]);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OperationalOrders_ActiveSLA' AND object_id = OBJECT_ID(N'erp.OperationalOrders'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_OperationalOrders_ActiveSLA]
        ON [erp].[OperationalOrders] ([DueDateUtc], [Priority])
        INCLUDE ([OrderNumber], [DepartmentId], [Status], [EstimatedAmount])
        WHERE [Status] IN (N'PendingApproval', N'Approved', N'InProgress');
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Ledger_Fiscal_Department' AND object_id = OBJECT_ID(N'erp.FinancialLedgerEntries'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_Ledger_Fiscal_Department]
        ON [erp].[FinancialLedgerEntries] ([FiscalYear], [FiscalMonth], [DepartmentId], [EntryType])
        INCLUDE ([Amount], [PostedAtUtc], [ReferenceCode]);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RefreshTokens_Family_Active' AND object_id = OBJECT_ID(N'auth.RefreshTokens'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_RefreshTokens_Family_Active]
        ON [auth].[RefreshTokens] ([TokenFamilyId], [UserId])
        INCLUDE ([ExpiresAtUtc], [RevokedAtUtc])
        WHERE [RevokedAtUtc] IS NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_WebhookLogs_Status_Dispatched' AND object_id = OBJECT_ID(N'integration.WebhookDeliveryLogs'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_WebhookLogs_Status_Dispatched]
        ON [integration].[WebhookDeliveryLogs] ([Status], [DispatchedAtUtc] DESC)
        INCLUDE ([SubscriptionId], [EventType], [HttpStatusCode], [DurationMs]);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditEvents_Occurred_Category' AND object_id = OBJECT_ID(N'erp.AuditEvents'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_AuditEvents_Occurred_Category]
        ON [erp].[AuditEvents] ([OccurredAtUtc] DESC, [Category])
        INCLUDE ([Action], [EntityType], [EntityId], [ActorName], [ActorEmail], [Summary]);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Vendors_Active_Risk' AND object_id = OBJECT_ID(N'erp.Vendors'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_Vendors_Active_Risk]
        ON [erp].[Vendors] ([IsActive], [RiskRating], [Code])
        INCLUDE ([LegalName], [TaxId], [Category], [AnnualContractCap], [CommittedSpend], [ContactEmail]);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ApprovalPolicies_Dept_Active_Range' AND object_id = OBJECT_ID(N'erp.ApprovalPolicies'))
BEGIN
    CREATE NONCLUSTERED INDEX [IX_ApprovalPolicies_Dept_Active_Range]
        ON [erp].[ApprovalPolicies] ([DepartmentCode], [IsActive], [MinAmount], [MaxAmount])
        INCLUDE ([RequiredApproverRole], [SlaHours], [RequiresExecutiveSignOff]);
END
GO

/* ----------------------------------------------------------------------------
   4. Indexed Views (Materialized Aggregations via SCHEMABINDING)
   ---------------------------------------------------------------------------- */

-- View 1: Department Financial Ledger Rollup (Materialized)
IF OBJECT_ID(N'erp.vw_DepartmentLedgerSummary', N'V') IS NULL
BEGIN
    EXEC(N'
    CREATE VIEW [erp].[vw_DepartmentLedgerSummary]
    WITH SCHEMABINDING
    AS
    SELECT
        l.[DepartmentId],
        d.[Code] AS [DepartmentCode],
        d.[Name] AS [DepartmentName],
        l.[FiscalYear],
        l.[FiscalMonth],
        l.[EntryType],
        SUM(l.[Amount]) AS [TotalAmount],
        COUNT_BIG(*)    AS [EntryCount]
    FROM [erp].[FinancialLedgerEntries] AS l
    INNER JOIN [erp].[Departments] AS d ON d.[Id] = l.[DepartmentId]
    GROUP BY
        l.[DepartmentId],
        d.[Code],
        d.[Name],
        l.[FiscalYear],
        l.[FiscalMonth],
        l.[EntryType];
    ');
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'CIX_vw_DepartmentLedgerSummary' AND object_id = OBJECT_ID(N'erp.vw_DepartmentLedgerSummary'))
BEGIN
    CREATE UNIQUE CLUSTERED INDEX [CIX_vw_DepartmentLedgerSummary]
        ON [erp].[vw_DepartmentLedgerSummary] ([DepartmentId], [FiscalYear], [FiscalMonth], [EntryType]);
END
GO

-- View 2: Monthly Operational Orders Summary (Materialized)
IF OBJECT_ID(N'erp.vw_MonthlyOperationsSummary', N'V') IS NULL
BEGIN
    EXEC(N'
    CREATE VIEW [erp].[vw_MonthlyOperationsSummary]
    WITH SCHEMABINDING
    AS
    SELECT
        o.[DepartmentId],
        o.[FiscalYear],
        o.[FiscalMonth],
        o.[Status],
        o.[Priority],
        SUM(o.[EstimatedAmount]) AS [TotalEstimatedAmount],
        SUM(ISNULL(o.[ActualAmount], CONVERT(DECIMAL(18, 2), 0))) AS [TotalActualAmount],
        COUNT_BIG(*) AS [OrderCount]
    FROM [erp].[OperationalOrders] AS o
    GROUP BY
        o.[DepartmentId],
        o.[FiscalYear],
        o.[FiscalMonth],
        o.[Status],
        o.[Priority];
    ');
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'CIX_vw_MonthlyOperationsSummary' AND object_id = OBJECT_ID(N'erp.vw_MonthlyOperationsSummary'))
BEGIN
    CREATE UNIQUE CLUSTERED INDEX [CIX_vw_MonthlyOperationsSummary]
        ON [erp].[vw_MonthlyOperationsSummary] ([DepartmentId], [FiscalYear], [FiscalMonth], [Status], [Priority]);
END
GO

PRINT N'[OpsCore] 01_schema_and_indexes.sql applied successfully.';
GO
