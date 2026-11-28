using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed record DepartmentSummaryDto(
    Guid Id,
    string Code,
    string Name,
    string CostCenterCode,
    decimal AnnualBudget,
    decimal ReservedAmount,
    decimal SpentAmount,
    decimal AvailableBudget,
    decimal UtilizationPercentage,
    bool IsActive);

public sealed record AllocateBudgetRequest(
    Guid DepartmentId,
    decimal Amount,
    string ReferenceCode,
    string Description);

public sealed class LedgerFilterQuery
{
    public Guid? DepartmentId { get; set; }
    public LedgerEntryType? EntryType { get; set; }
    public int? FiscalYear { get; set; }
    public int? FiscalMonth { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record FinancialLedgerEntryDto(
    Guid Id,
    string EntryNumber,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    Guid? OperationalOrderId,
    string EntryType,
    decimal Amount,
    string Currency,
    string ReferenceCode,
    string Description,
    int FiscalYear,
    int FiscalMonth,
    string PostedBy,
    DateTime PostedAtUtc);

public sealed class DashboardFilterRequest
{
    public int? FiscalYear { get; set; }
    public Guid? DepartmentId { get; set; }
}

public sealed record DepartmentUtilizationDto(
    Guid DepartmentId,
    string Code,
    string Name,
    decimal AnnualBudget,
    decimal ReservedAmount,
    decimal SpentAmount,
    decimal AvailableBudget,
    decimal UtilizationPercentage);

public sealed record MonthlyCashflowPointDto(
    int FiscalMonth,
    string MonthLabel,
    decimal AllocatedAmount,
    decimal CommittedAmount,
    decimal ExpenseAmount);

public sealed record StatusBreakdownDto(
    string Status,
    int OrderCount,
    decimal EstimatedVolume,
    decimal ActualVolume);

public sealed record PriorityBreakdownDto(
    string Priority,
    int OrderCount,
    decimal EstimatedVolume);

public sealed record WebhookHealthSummaryDto(
    int ActiveSubscriptions,
    int TotalDeliveries,
    int DeliveredCount,
    int FailedOrDeadLetterCount,
    double AverageLatencyMs);

public sealed record ExecutiveDashboardDto(
    int FiscalYear,
    decimal TotalAnnualBudget,
    decimal TotalReservedAmount,
    decimal TotalSpentAmount,
    decimal TotalAvailableBudget,
    decimal PortfolioUtilizationPercentage,
    int TotalOrders,
    int PendingApprovalCount,
    int InProgressCount,
    int CompletedCount,
    int OverdueSlaCount,
    decimal SlaCompliancePercentage,
    IReadOnlyList<DepartmentUtilizationDto> DepartmentUtilization,
    IReadOnlyList<MonthlyCashflowPointDto> MonthlyCashflow,
    IReadOnlyList<StatusBreakdownDto> StatusBreakdown,
    IReadOnlyList<PriorityBreakdownDto> PriorityBreakdown,
    IReadOnlyList<OperationalOrderSummaryDto> RecentHighValueOrders,
    WebhookHealthSummaryDto WebhookHealth);
