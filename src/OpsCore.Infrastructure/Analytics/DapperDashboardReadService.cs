using System.Data;
using System.Globalization;
using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Infrastructure.Persistence;
using Dapper;
using Microsoft.EntityFrameworkCore;

namespace OpsCore.Infrastructure.Analytics;

public sealed class DapperDashboardReadService(OpsCoreDbContext dbContext) : IDashboardReadService
{
    public async Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(
        DashboardFilterRequest filter,
        CancellationToken cancellationToken = default)
    {
        var fiscalYear = filter.FiscalYear ?? DateTime.UtcNow.Year;
        var isSqlServer = dbContext.Database.IsSqlServer();
        var connection = dbContext.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var deptParam = isSqlServer ? (object?)filter.DepartmentId : filter.DepartmentId?.ToString().ToUpperInvariant();
        var nowUtc = DateTime.UtcNow;

        var departmentsSql = isSqlServer
            ? """
              SELECT Id, Code, Name, AnnualBudget, ReservedAmount, SpentAmount
              FROM erp.Departments
              WHERE IsActive = 1 AND (@DepartmentId IS NULL OR Id = @DepartmentId)
              ORDER BY Code;
              """
            : """
              SELECT Id, Code, Name, AnnualBudget, ReservedAmount, SpentAmount
              FROM Departments
              WHERE IsActive = 1 AND (@DepartmentId IS NULL OR UPPER(Id) = @DepartmentId)
              ORDER BY Code;
              """;

        var rawDepartments = (await connection.QueryAsync<DepartmentRow>(
            new CommandDefinition(departmentsSql, new { DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();

        var departments = rawDepartments.Select(d =>
        {
            var available = decimal.Round(d.AnnualBudget - d.ReservedAmount - d.SpentAmount, 2);
            var util = d.AnnualBudget <= 0 ? 0m : Math.Round((d.ReservedAmount + d.SpentAmount) / d.AnnualBudget * 100m, 2);
            return new DepartmentUtilizationDto(d.ParsedId, d.Code, d.Name, d.AnnualBudget, d.ReservedAmount, d.SpentAmount, available, util);
        }).ToList();

        var totalBudget = departments.Sum(d => d.AnnualBudget);
        var totalReserved = departments.Sum(d => d.ReservedAmount);
        var totalSpent = departments.Sum(d => d.SpentAmount);
        var totalAvailable = decimal.Round(totalBudget - totalReserved - totalSpent, 2);
        var portfolioUtil = totalBudget <= 0 ? 0m : Math.Round((totalReserved + totalSpent) / totalBudget * 100m, 2);

        // Monthly Cashflow (uses SQL Server Indexed View WITH (NOEXPAND) when running on SQL Server)
        var monthlySql = isSqlServer
            ? """
              SELECT
                  FiscalMonth,
                  SUM(CASE WHEN EntryType = 'BudgetAllocation' THEN TotalAmount ELSE 0 END) AS AllocatedAmount,
                  SUM(CASE WHEN EntryType = 'Commitment' THEN TotalAmount ELSE 0 END) AS CommittedAmount,
                  SUM(CASE WHEN EntryType = 'Expense' THEN TotalAmount ELSE 0 END) AS ExpenseAmount
              FROM erp.vw_DepartmentLedgerSummary WITH (NOEXPAND)
              WHERE FiscalYear = @FiscalYear AND (@DepartmentId IS NULL OR DepartmentId = @DepartmentId)
              GROUP BY FiscalMonth
              ORDER BY FiscalMonth;
              """
            : """
              SELECT
                  FiscalMonth,
                  SUM(CASE WHEN EntryType = 'BudgetAllocation' THEN CAST(Amount AS REAL) ELSE 0.0 END) AS AllocatedAmount,
                  SUM(CASE WHEN EntryType = 'Commitment' THEN CAST(Amount AS REAL) ELSE 0.0 END) AS CommittedAmount,
                  SUM(CASE WHEN EntryType = 'Expense' THEN CAST(Amount AS REAL) ELSE 0.0 END) AS ExpenseAmount
              FROM FinancialLedgerEntries
              WHERE FiscalYear = @FiscalYear AND (@DepartmentId IS NULL OR UPPER(DepartmentId) = @DepartmentId)
              GROUP BY FiscalMonth
              ORDER BY FiscalMonth;
              """;

        List<MonthlyCashflowRow> monthlyRows;
        try
        {
            monthlyRows = (await connection.QueryAsync<MonthlyCashflowRow>(
                new CommandDefinition(monthlySql, new { FiscalYear = fiscalYear, DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();
        }
        catch when (isSqlServer)
        {
            // Fallback to base table if SQL Server DB was initialized via EF Core without script 01 indexed view
            const string fallbackMonthlySql = """
                SELECT
                    FiscalMonth,
                    SUM(CASE WHEN EntryType = 'BudgetAllocation' THEN Amount ELSE 0 END) AS AllocatedAmount,
                    SUM(CASE WHEN EntryType = 'Commitment' THEN Amount ELSE 0 END) AS CommittedAmount,
                    SUM(CASE WHEN EntryType = 'Expense' THEN Amount ELSE 0 END) AS ExpenseAmount
                FROM erp.FinancialLedgerEntries
                WHERE FiscalYear = @FiscalYear AND (@DepartmentId IS NULL OR DepartmentId = @DepartmentId)
                GROUP BY FiscalMonth
                ORDER BY FiscalMonth;
                """;
            monthlyRows = (await connection.QueryAsync<MonthlyCashflowRow>(
                new CommandDefinition(fallbackMonthlySql, new { FiscalYear = fiscalYear, DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();
        }

        var monthlyLookup = monthlyRows.ToDictionary(r => r.FiscalMonth);
        var monthlyCashflow = Enumerable.Range(1, 12).Select(m =>
        {
            monthlyLookup.TryGetValue(m, out var row);
            return new MonthlyCashflowPointDto(
                m,
                CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m),
                decimal.Round((decimal)(row?.AllocatedAmount ?? 0), 2),
                decimal.Round((decimal)(row?.CommittedAmount ?? 0), 2),
                decimal.Round((decimal)(row?.ExpenseAmount ?? 0), 2));
        }).ToList();

        // Operational Orders aggregations via Dapper
        var ordersTable = isSqlServer ? "erp.OperationalOrders" : "OperationalOrders";
        var deptsTable = isSqlServer ? "erp.Departments" : "Departments";
        var deptFilterExpr = isSqlServer
            ? "(@DepartmentId IS NULL OR o.DepartmentId = @DepartmentId)"
            : "(@DepartmentId IS NULL OR UPPER(o.DepartmentId) = @DepartmentId)";

        var statusSql = $"""
            SELECT
                o.Status,
                COUNT(*) AS OrderCount,
                SUM(CAST(o.EstimatedAmount AS {(isSqlServer ? "DECIMAL(18,2)" : "REAL")})) AS EstimatedVolume,
                SUM(CAST(COALESCE(o.ActualAmount, 0) AS {(isSqlServer ? "DECIMAL(18,2)" : "REAL")})) AS ActualVolume
            FROM {ordersTable} o
            WHERE o.FiscalYear = @FiscalYear AND {deptFilterExpr}
            GROUP BY o.Status
            ORDER BY OrderCount DESC;
            """;

        var statusRows = (await connection.QueryAsync<StatusRow>(
            new CommandDefinition(statusSql, new { FiscalYear = fiscalYear, DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();

        var statusBreakdown = statusRows
            .Select(s => new StatusBreakdownDto(s.Status, s.OrderCount, decimal.Round((decimal)s.EstimatedVolume, 2), decimal.Round((decimal)s.ActualVolume, 2)))
            .ToList();

        var prioritySql = $"""
            SELECT
                o.Priority,
                COUNT(*) AS OrderCount,
                SUM(CAST(o.EstimatedAmount AS {(isSqlServer ? "DECIMAL(18,2)" : "REAL")})) AS EstimatedVolume
            FROM {ordersTable} o
            WHERE o.FiscalYear = @FiscalYear AND {deptFilterExpr}
            GROUP BY o.Priority
            ORDER BY EstimatedVolume DESC;
            """;

        var priorityRows = (await connection.QueryAsync<PriorityRow>(
            new CommandDefinition(prioritySql, new { FiscalYear = fiscalYear, DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();

        var priorityBreakdown = priorityRows
            .Select(p => new PriorityBreakdownDto(p.Priority, p.OrderCount, decimal.Round((decimal)p.EstimatedVolume, 2)))
            .ToList();

        var overdueSql = $"""
            SELECT COUNT(*)
            FROM {ordersTable} o
            WHERE o.FiscalYear = @FiscalYear
              AND {deptFilterExpr}
              AND o.Status IN ('PendingApproval', 'Approved', 'InProgress')
              AND o.DueDateUtc < @NowUtc;
            """;

        var overdueCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(overdueSql, new { FiscalYear = fiscalYear, DepartmentId = deptParam, NowUtc = nowUtc }, cancellationToken: cancellationToken));

        var recentOrdersSql = isSqlServer
            ? $"""
               SELECT TOP (6)
                   o.Id, o.OrderNumber, o.Title, o.DepartmentId, d.Code AS DepartmentCode, d.Name AS DepartmentName,
                   o.Category, o.Priority, o.Status, o.EstimatedAmount, o.ActualAmount, o.Currency,
                   o.DueDateUtc, o.ExternalProvider, o.ExternalTaskId, o.CreatedAtUtc
               FROM {ordersTable} o
               INNER JOIN {deptsTable} d ON d.Id = o.DepartmentId
               WHERE o.FiscalYear = @FiscalYear AND {deptFilterExpr}
               ORDER BY o.EstimatedAmount DESC, o.CreatedAtUtc DESC;
               """
            : $"""
               SELECT
                   o.Id, o.OrderNumber, o.Title, o.DepartmentId, d.Code AS DepartmentCode, d.Name AS DepartmentName,
                   o.Category, o.Priority, o.Status, o.EstimatedAmount, o.ActualAmount, o.Currency,
                   o.DueDateUtc, o.ExternalProvider, o.ExternalTaskId, o.CreatedAtUtc
               FROM {ordersTable} o
               INNER JOIN {deptsTable} d ON d.Id = o.DepartmentId
               WHERE o.FiscalYear = @FiscalYear AND {deptFilterExpr}
               ORDER BY CAST(o.EstimatedAmount AS REAL) DESC, o.CreatedAtUtc DESC
               LIMIT 6;
               """;

        var recentOrderRows = (await connection.QueryAsync<OrderSummaryRow>(
            new CommandDefinition(recentOrdersSql, new { FiscalYear = fiscalYear, DepartmentId = deptParam }, cancellationToken: cancellationToken))).ToList();

        var recentOrders = recentOrderRows.Select(r =>
        {
            var isOverdue = r.Status is "PendingApproval" or "Approved" or "InProgress" && r.ParsedDueDate < nowUtc;
            return new OperationalOrderSummaryDto(
                r.ParsedId,
                r.OrderNumber,
                r.Title,
                r.ParsedDepartmentId,
                r.DepartmentCode,
                r.DepartmentName,
                r.Category,
                r.Priority,
                r.Status,
                r.EstimatedAmount,
                r.ActualAmount,
                r.Currency,
                r.ParsedDueDate,
                isOverdue,
                r.ExternalProvider,
                r.ExternalTaskId,
                r.ParsedCreatedAt);
        }).ToList();

        var webhookSubTable = isSqlServer ? "integration.WebhookSubscriptions" : "WebhookSubscriptions";
        var webhookLogTable = isSqlServer ? "integration.WebhookDeliveryLogs" : "WebhookDeliveryLogs";

        var activeSubs = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition($"SELECT COUNT(*) FROM {webhookSubTable} WHERE IsActive = 1;", cancellationToken: cancellationToken));

        var webhookStats = await connection.QueryFirstOrDefaultAsync<WebhookStatsRow>(
            new CommandDefinition(
                $"""
                 SELECT
                     COUNT(*) AS TotalDeliveries,
                     COALESCE(SUM(CASE WHEN Status = 'Delivered' THEN 1 ELSE 0 END), 0) AS DeliveredCount,
                     COALESCE(SUM(CASE WHEN Status IN ('Failed', 'DeadLetter') THEN 1 ELSE 0 END), 0) AS FailedCount,
                     COALESCE(AVG(CAST(DurationMs AS {(isSqlServer ? "FLOAT" : "REAL")})), 0.0) AS AvgLatencyMs
                 FROM {webhookLogTable};
                 """,
                cancellationToken: cancellationToken)) ?? new WebhookStatsRow();

        var totalOrders = statusBreakdown.Sum(s => s.OrderCount);
        var pendingApproval = statusBreakdown.FirstOrDefault(s => s.Status == "PendingApproval")?.OrderCount ?? 0;
        var inProgress = statusBreakdown.FirstOrDefault(s => s.Status == "InProgress")?.OrderCount ?? 0;
        var completed = statusBreakdown.FirstOrDefault(s => s.Status == "Completed")?.OrderCount ?? 0;
        var activeTrackedOrders = pendingApproval + inProgress + (statusBreakdown.FirstOrDefault(s => s.Status == "Approved")?.OrderCount ?? 0) + completed;
        var slaCompliance = activeTrackedOrders <= 0
            ? 100m
            : Math.Round((activeTrackedOrders - overdueCount) / (decimal)activeTrackedOrders * 100m, 2);

        return new ExecutiveDashboardDto(
            fiscalYear,
            totalBudget,
            totalReserved,
            totalSpent,
            totalAvailable,
            portfolioUtil,
            totalOrders,
            pendingApproval,
            inProgress,
            completed,
            overdueCount,
            Math.Clamp(slaCompliance, 0m, 100m),
            departments,
            monthlyCashflow,
            statusBreakdown,
            priorityBreakdown,
            recentOrders,
            new WebhookHealthSummaryDto(
                activeSubs,
                webhookStats.TotalDeliveries,
                webhookStats.DeliveredCount,
                webhookStats.FailedCount,
                Math.Round(webhookStats.AvgLatencyMs, 1)));
    }

    private sealed class DepartmentRow
    {
        public object Id { get; init; } = default!;
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public decimal AnnualBudget { get; init; }
        public decimal ReservedAmount { get; init; }
        public decimal SpentAmount { get; init; }
        public Guid ParsedId => Id is Guid g ? g : Guid.Parse(Id.ToString()!);
    }

    private sealed class MonthlyCashflowRow
    {
        public int FiscalMonth { get; init; }
        public decimal AllocatedAmount { get; init; }
        public decimal CommittedAmount { get; init; }
        public decimal ExpenseAmount { get; init; }
    }

    private sealed class StatusRow
    {
        public string Status { get; init; } = string.Empty;
        public int OrderCount { get; init; }
        public decimal EstimatedVolume { get; init; }
        public decimal ActualVolume { get; init; }
    }

    private sealed class PriorityRow
    {
        public string Priority { get; init; } = string.Empty;
        public int OrderCount { get; init; }
        public decimal EstimatedVolume { get; init; }
    }

    private sealed class OrderSummaryRow
    {
        public object Id { get; init; } = default!;
        public string OrderNumber { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public object DepartmentId { get; init; } = default!;
        public string DepartmentCode { get; init; } = string.Empty;
        public string DepartmentName { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Priority { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public decimal EstimatedAmount { get; init; }
        public decimal? ActualAmount { get; init; }
        public string Currency { get; init; } = "USD";
        public object DueDateUtc { get; init; } = default!;
        public string? ExternalProvider { get; init; }
        public string? ExternalTaskId { get; init; }
        public object CreatedAtUtc { get; init; } = default!;

        public Guid ParsedId => Id is Guid g ? g : Guid.Parse(Id.ToString()!);
        public Guid ParsedDepartmentId => DepartmentId is Guid g ? g : Guid.Parse(DepartmentId.ToString()!);
        public DateTime ParsedDueDate => DueDateUtc is DateTime dt ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : DateTime.Parse(DueDateUtc.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        public DateTime ParsedCreatedAt => CreatedAtUtc is DateTime dt ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : DateTime.Parse(CreatedAtUtc.ToString()!, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
    }

    private sealed class WebhookStatsRow
    {
        public int TotalDeliveries { get; init; }
        public int DeliveredCount { get; init; }
        public int FailedCount { get; init; }
        public double AvgLatencyMs { get; init; }
    }
}
