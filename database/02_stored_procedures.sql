/* ============================================================================
   OpsCore Enterprise Operations Portal (enterprise-operations-portal)
   Script 02: Idempotent ACID Stored Procedures
   Target Engine: Microsoft SQL Server 2022+ (T-SQL)
   ============================================================================ */

USE [OpsCoreDb];
GO

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ----------------------------------------------------------------------------
   1. erp.usp_ApproveOperationalOrder
      Atomically validates budget availability with UPDLOCK/HOLDLOCK,
      reserves funds, updates order status, and writes a Commitment ledger entry.
   ---------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE [erp].[usp_ApproveOperationalOrder]
    @OrderId          UNIQUEIDENTIFIER,
    @ApproverUserId   UNIQUEIDENTIFIER,
    @ApproverName     NVARCHAR(150)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @DepartmentId    UNIQUEIDENTIFIER;
    DECLARE @CurrentStatus   NVARCHAR(30);
    DECLARE @EstimatedAmount DECIMAL(18, 2);
    DECLARE @OrderNumber     NVARCHAR(32);
    DECLARE @FiscalYear      INT;
    DECLARE @FiscalMonth     INT;
    DECLARE @AnnualBudget    DECIMAL(18, 2);
    DECLARE @ReservedAmount  DECIMAL(18, 2);
    DECLARE @SpentAmount     DECIMAL(18, 2);
    DECLARE @NowUtc          DATETIME2(3) = SYSUTCDATETIME();

    BEGIN TRY
        BEGIN TRANSACTION;

        SELECT
            @DepartmentId    = [DepartmentId],
            @CurrentStatus   = [Status],
            @EstimatedAmount = [EstimatedAmount],
            @OrderNumber     = [OrderNumber],
            @FiscalYear      = [FiscalYear],
            @FiscalMonth     = [FiscalMonth]
        FROM [erp].[OperationalOrders] WITH (UPDLOCK, HOLDLOCK)
        WHERE [Id] = @OrderId;

        IF @OrderNumber IS NULL
            THROW 50404, N'Operational order not found.', 1;

        IF @CurrentStatus <> N'PendingApproval'
            THROW 50409, N'Only orders in PendingApproval status can be approved.', 1;

        SELECT
            @AnnualBudget   = [AnnualBudget],
            @ReservedAmount = [ReservedAmount],
            @SpentAmount    = [SpentAmount]
        FROM [erp].[Departments] WITH (UPDLOCK, HOLDLOCK)
        WHERE [Id] = @DepartmentId;

        IF (@ReservedAmount + @SpentAmount + @EstimatedAmount) > @AnnualBudget
            THROW 50422, N'Insufficient available department budget to reserve this operational order.', 1;

        UPDATE [erp].[Departments]
        SET [ReservedAmount] = [ReservedAmount] + @EstimatedAmount,
            [UpdatedAtUtc]   = @NowUtc
        WHERE [Id] = @DepartmentId;

        UPDATE [erp].[OperationalOrders]
        SET [Status]           = N'Approved',
            [ApprovedByUserId] = @ApproverUserId,
            [ApprovedAtUtc]    = @NowUtc,
            [UpdatedAtUtc]     = @NowUtc
        WHERE [Id] = @OrderId;

        INSERT INTO [erp].[FinancialLedgerEntries] (
            [Id], [EntryNumber], [DepartmentId], [OperationalOrderId],
            [EntryType], [Amount], [Currency], [ReferenceCode],
            [Description], [FiscalYear], [FiscalMonth], [PostedBy], [PostedAtUtc]
        )
        VALUES (
            NEWID(),
            CONCAT(N'LED-', FORMAT(@NowUtc, 'yyyyMMddHHmmss'), N'-', LEFT(REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N''), 6)),
            @DepartmentId,
            @OrderId,
            N'Commitment',
            @EstimatedAmount,
            N'USD',
            @OrderNumber,
            CONCAT(N'Budget commitment reserved upon approval of order ', @OrderNumber),
            @FiscalYear,
            @FiscalMonth,
            @ApproverName,
            @NowUtc
        );

        COMMIT TRANSACTION;

        SELECT
            @OrderId AS [OrderId],
            @OrderNumber AS [OrderNumber],
            N'Approved' AS [Status],
            @EstimatedAmount AS [ReservedAmount],
            @NowUtc AS [ApprovedAtUtc];
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

/* ----------------------------------------------------------------------------
   2. erp.usp_CompleteOperationalOrder
      Atomically finalizes an order, settles reserved funds into actual spent,
      and records immutable Expense (+ variance Reversal if under budget).
   ---------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE [erp].[usp_CompleteOperationalOrder]
    @OrderId         UNIQUEIDENTIFIER,
    @ActualAmount    DECIMAL(18, 2),
    @CompletedByName NVARCHAR(150)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @DepartmentId    UNIQUEIDENTIFIER;
    DECLARE @CurrentStatus   NVARCHAR(30);
    DECLARE @EstimatedAmount DECIMAL(18, 2);
    DECLARE @OrderNumber     NVARCHAR(32);
    DECLARE @FiscalYear      INT;
    DECLARE @FiscalMonth     INT;
    DECLARE @AnnualBudget    DECIMAL(18, 2);
    DECLARE @ReservedAmount  DECIMAL(18, 2);
    DECLARE @SpentAmount     DECIMAL(18, 2);
    DECLARE @Variance        DECIMAL(18, 2);
    DECLARE @NowUtc          DATETIME2(3) = SYSUTCDATETIME();

    IF @ActualAmount < 0
        THROW 50400, N'ActualAmount cannot be negative.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;

        SELECT
            @DepartmentId    = [DepartmentId],
            @CurrentStatus   = [Status],
            @EstimatedAmount = [EstimatedAmount],
            @OrderNumber     = [OrderNumber],
            @FiscalYear      = [FiscalYear],
            @FiscalMonth     = [FiscalMonth]
        FROM [erp].[OperationalOrders] WITH (UPDLOCK, HOLDLOCK)
        WHERE [Id] = @OrderId;

        IF @OrderNumber IS NULL
            THROW 50404, N'Operational order not found.', 1;

        IF @CurrentStatus NOT IN (N'Approved', N'InProgress')
            THROW 50409, N'Only Approved or InProgress orders can be completed.', 1;

        SELECT
            @AnnualBudget   = [AnnualBudget],
            @ReservedAmount = [ReservedAmount],
            @SpentAmount    = [SpentAmount]
        FROM [erp].[Departments] WITH (UPDLOCK, HOLDLOCK)
        WHERE [Id] = @DepartmentId;

        IF (@ReservedAmount - @EstimatedAmount) < 0
            THROW 50409, N'Department reserved balance inconsistency detected.', 1;

        IF ((@ReservedAmount - @EstimatedAmount) + (@SpentAmount + @ActualAmount)) > @AnnualBudget
            THROW 50422, N'Actual settlement exceeds available department budget.', 1;

        UPDATE [erp].[Departments]
        SET [ReservedAmount] = [ReservedAmount] - @EstimatedAmount,
            [SpentAmount]    = [SpentAmount] + @ActualAmount,
            [UpdatedAtUtc]   = @NowUtc
        WHERE [Id] = @DepartmentId;

        UPDATE [erp].[OperationalOrders]
        SET [Status]         = N'Completed',
            [ActualAmount]   = @ActualAmount,
            [CompletedAtUtc] = @NowUtc,
            [UpdatedAtUtc]   = @NowUtc
        WHERE [Id] = @OrderId;

        INSERT INTO [erp].[FinancialLedgerEntries] (
            [Id], [EntryNumber], [DepartmentId], [OperationalOrderId],
            [EntryType], [Amount], [Currency], [ReferenceCode],
            [Description], [FiscalYear], [FiscalMonth], [PostedBy], [PostedAtUtc]
        )
        VALUES (
            NEWID(),
            CONCAT(N'EXP-', FORMAT(@NowUtc, 'yyyyMMddHHmmss'), N'-', LEFT(REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N''), 6)),
            @DepartmentId,
            @OrderId,
            N'Expense',
            @ActualAmount,
            N'USD',
            @OrderNumber,
            CONCAT(N'Final settled expense for completed order ', @OrderNumber),
            @FiscalYear,
            @FiscalMonth,
            @CompletedByName,
            @NowUtc
        );

        SET @Variance = @EstimatedAmount - @ActualAmount;
        IF @Variance <> 0
        BEGIN
            INSERT INTO [erp].[FinancialLedgerEntries] (
                [Id], [EntryNumber], [DepartmentId], [OperationalOrderId],
                [EntryType], [Amount], [Currency], [ReferenceCode],
                [Description], [FiscalYear], [FiscalMonth], [PostedBy], [PostedAtUtc]
            )
            VALUES (
                NEWID(),
                CONCAT(N'VAR-', FORMAT(@NowUtc, 'yyyyMMddHHmmss'), N'-', LEFT(REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N''), 6)),
                @DepartmentId,
                @OrderId,
                CASE WHEN @Variance > 0 THEN N'Reversal' ELSE N'Adjustment' END,
                ABS(@Variance),
                N'USD',
                @OrderNumber,
                CASE WHEN @Variance > 0
                     THEN CONCAT(N'Unused budget commitment released for order ', @OrderNumber)
                     ELSE CONCAT(N'Budget variance adjustment absorbed for order ', @OrderNumber)
                END,
                @FiscalYear,
                @FiscalMonth,
                @CompletedByName,
                @NowUtc
            );
        END

        COMMIT TRANSACTION;

        SELECT
            @OrderId AS [OrderId],
            @OrderNumber AS [OrderNumber],
            N'Completed' AS [Status],
            @ActualAmount AS [ActualAmount],
            @Variance AS [BudgetVariance],
            @NowUtc AS [CompletedAtUtc];
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0
            ROLLBACK TRANSACTION;
        THROW;
    END CATCH
END
GO

/* ----------------------------------------------------------------------------
   3. erp.usp_GetExecutiveDashboardKpis
      Multi-resultset query reading materialized indexed views (NOEXPAND)
      for ultra-low-latency operational & financial executive dashboards.
   ---------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE [erp].[usp_GetExecutiveDashboardKpis]
    @FiscalYear   INT = NULL,
    @DepartmentId UNIQUEIDENTIFIER = NULL
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @TargetYear INT = ISNULL(@FiscalYear, YEAR(SYSUTCDATETIME()));

    -- Resultset 1: Portfolio Budget & Order Totals
    SELECT
        ISNULL(SUM(d.[AnnualBudget]), 0)                                          AS [TotalAnnualBudget],
        ISNULL(SUM(d.[ReservedAmount]), 0)                                        AS [TotalReservedAmount],
        ISNULL(SUM(d.[SpentAmount]), 0)                                           AS [TotalSpentAmount],
        ISNULL(SUM(d.[AnnualBudget] - d.[ReservedAmount] - d.[SpentAmount]), 0)   AS [TotalAvailableBudget],
        (SELECT COUNT(*) FROM [erp].[OperationalOrders] o
         WHERE o.[FiscalYear] = @TargetYear
           AND (@DepartmentId IS NULL OR o.[DepartmentId] = @DepartmentId))       AS [TotalOrders],
        (SELECT COUNT(*) FROM [erp].[OperationalOrders] o
         WHERE o.[FiscalYear] = @TargetYear
           AND o.[Status] = N'PendingApproval'
           AND (@DepartmentId IS NULL OR o.[DepartmentId] = @DepartmentId))       AS [PendingApprovalCount],
        (SELECT COUNT(*) FROM [erp].[OperationalOrders] o
         WHERE o.[FiscalYear] = @TargetYear
           AND o.[Status] IN (N'PendingApproval', N'Approved', N'InProgress')
           AND o.[DueDateUtc] < SYSUTCDATETIME()
           AND (@DepartmentId IS NULL OR o.[DepartmentId] = @DepartmentId))       AS [OverdueSlaCount]
    FROM [erp].[Departments] d
    WHERE d.[IsActive] = 1
      AND (@DepartmentId IS NULL OR d.[Id] = @DepartmentId);

    -- Resultset 2: Monthly Financial Trend via Indexed View
    SELECT
        v.[FiscalMonth],
        SUM(CASE WHEN v.[EntryType] = N'Commitment' THEN v.[TotalAmount] ELSE 0 END) AS [CommittedAmount],
        SUM(CASE WHEN v.[EntryType] = N'Expense'    THEN v.[TotalAmount] ELSE 0 END) AS [ExpenseAmount],
        SUM(CASE WHEN v.[EntryType] = N'BudgetAllocation' THEN v.[TotalAmount] ELSE 0 END) AS [AllocatedAmount]
    FROM [erp].[vw_DepartmentLedgerSummary] v WITH (NOEXPAND)
    WHERE v.[FiscalYear] = @TargetYear
      AND (@DepartmentId IS NULL OR v.[DepartmentId] = @DepartmentId)
    GROUP BY v.[FiscalMonth]
    ORDER BY v.[FiscalMonth];

    -- Resultset 3: Orders by Status via Indexed View
    SELECT
        m.[Status],
        SUM(m.[OrderCount])           AS [OrderCount],
        SUM(m.[TotalEstimatedAmount]) AS [EstimatedVolume],
        SUM(m.[TotalActualAmount])    AS [ActualVolume]
    FROM [erp].[vw_MonthlyOperationsSummary] m WITH (NOEXPAND)
    WHERE m.[FiscalYear] = @TargetYear
      AND (@DepartmentId IS NULL OR m.[DepartmentId] = @DepartmentId)
    GROUP BY m.[Status]
    ORDER BY [OrderCount] DESC;
END
GO

PRINT N'[OpsCore] 02_stored_procedures.sql applied successfully.';
GO
